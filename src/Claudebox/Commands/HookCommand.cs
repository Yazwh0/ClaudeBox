using System.Diagnostics;
using System.Text.Json;
using Claudebox.Launch;
using Claudebox.Live;
using Claudebox.Registry;
using Claudebox.Terminal;

namespace Claudebox.Commands;

/// <summary>What cb uses from a hook's payload.</summary>
internal sealed record HookInput(string Event)
{
    public string? SessionId { get; init; }
    public string? TranscriptPath { get; init; }
    public string? Source { get; init; }
    public string? Cwd { get; init; }
    public string? NotificationType { get; init; }
    public string? ToolName { get; init; }
    public string? Trigger { get; init; }
    public string? Reason { get; init; }
    public string? AgentId { get; init; }
    public string? AgentType { get; init; }
    /// <summary>What Claude says is running in the background, from the hooks that get told; null from others.</summary>
    public List<BackgroundTask>? Background { get; init; }
    /// <summary>The command this tool call has just left running.</summary>
    public BackgroundTask? Started { get; init; }
    /// <summary>When Claude ran the hook. Async hooks can finish out of order, so older ones mustn't win.</summary>
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
}

/// <summary>
/// `cb hook &lt;event&gt;`: called by Claude Code with the hook payload on stdin. It keeps the
/// record's session ID in step (it changes on /clear and /resume) and tracks what Claude is doing.
/// Runs inside Claude, so it must be quick and never fail.
/// </summary>
internal static class HookCommand
{
    /// <param name="hold">For PermissionRequest: wait, in case you answer it somewhere other than the tab.</param>
    public static int Handle(string eventName, bool hold)
    {
        try
        {
            if (Environment.GetEnvironmentVariable("CLAUDEBOX_ID") is not { Length: > 0 } id)
                return 0;

            using var payload = JsonDocument.Parse(Console.In.ReadToEnd());
            var root = payload.RootElement;
            var input = new HookInput(eventName)
            {
                SessionId = GetString(root, "session_id"),
                TranscriptPath = GetString(root, "transcript_path"),
                Source = GetString(root, "source"),
                Cwd = GetString(root, "cwd"),
                NotificationType = GetString(root, "notification_type"),
                ToolName = GetString(root, "tool_name"),
                Trigger = GetString(root, "trigger"),
                Reason = GetString(root, "reason"),
                AgentId = GetString(root, "agent_id"),
                AgentType = GetString(root, "agent_type"),
                Background = BackgroundTasks(root),
                Started = StartedTask(root),
                // Claude starts hooks in the order things happen, even when they finish out of order.
                At = new DateTimeOffset(Process.GetCurrentProcess().StartTime),
            };

            Ask? ask = null;
            if (eventName == "PermissionRequest" && hold && input.ToolName is { } tool && root.TryGetProperty("tool_input", out var toolInput))
                ask = new Ask(Guid.NewGuid().ToString("N")[..8], tool, toolInput, input.At, Environment.ProcessId, input.AgentId);
            else
                ForgetAsks(id, input, root);

            SessionRecord? record = null;
            string? title = null;
            SessionStore.Default.UpdateRecord(id, r =>
            {
                Apply(r, input);
                title = Title(r, input);
                record = r;
            });

            if (title is not null && int.TryParse(Environment.GetEnvironmentVariable("CLAUDEBOX_CONSOLE_PID"), out var consolePid))
                TerminalTitle.SetOnConsoleOf(consolePid, title);

            if (ask is not null && record is { Pid: { } pid, ProcessStartedAt: { } started } && LiveFolder.IsOpen(record)
                && Asks.Hold(id, ask, () => RunningClaude.StatusOf(pid, started), () => ProcessLiveness.IsAlive(record)) is { } answer)
                Console.Out.Write(answer);
        }
        catch (Exception e)
        {
            Log.Write($"hook {eventName} failed: {e}");
        }
        return 0;
    }

    /// <summary>Prompts that this event shows have been answered in the tab.</summary>
    private static void ForgetAsks(string id, HookInput input, JsonElement root)
    {
        if (input.Event is "PostToolUse" or "PostToolUseFailure" && root.TryGetProperty("tool_input", out var ran))
            Asks.Forget(id, a => a.Tool == input.ToolName && JsonElement.DeepEquals(a.Input, ran));
        else if (input.Event is "Interrupt" or "SessionEnd")
            Asks.Forget(id, a => a.AgentId is null || input.Event == "SessionEnd");
    }

    /// <summary>The tab's title after this hook, or null to leave it alone.</summary>
    internal static string? Title(SessionRecord record, HookInput input) => input.Event switch
    {
        // /clear and /resume end one conversation and start another straight away.
        "SessionEnd" when input.Reason is "clear" or "resume" => null,
        "SessionEnd" => TerminalTitle.Ended(record.Name),
        _ => TerminalTitle.WithStatus(record.Name, record.Status, record.Subagents),
    };

    internal static void Apply(SessionRecord record, HookInput input)
    {
        if (!string.IsNullOrEmpty(input.SessionId))
        {
            // /clear starts a new conversation; remember the old one so cb rm --forget-transcript deletes it too.
            // Not on /resume, which can switch to a conversation that isn't this session's.
            if (input.Source == "clear" && !input.SessionId.Equals(record.SessionId, StringComparison.OrdinalIgnoreCase)
                && !record.PreviousSessionIds.Contains(record.SessionId, StringComparer.OrdinalIgnoreCase))
                record.PreviousSessionIds.Add(record.SessionId);
            record.SessionId = input.SessionId;
        }
        if (!string.IsNullOrEmpty(input.TranscriptPath))
            record.TranscriptPath = input.TranscriptPath;
        if (input.Event == "SessionStart" && record.Worktree is not null && !string.IsNullOrEmpty(input.Cwd))
            record.WorktreePath = input.Cwd;
        record.LastActiveAt = DateTimeOffset.Now;

        ApplyBackground(record, input);

        if (record.StatusAt is { } statusAt && input.At < statusAt)
            return;
        var status = NewStatus(record, input);
        record.Stopped = input switch
        {
            { Event: "Stop" or "StopFailure" or "Interrupt" } or { Event: "PostCompact", Trigger: "manual" } => true,
            { Event: "SessionStart" } when input.Source != "compact" => true,
            { Event: "UserPromptSubmit" } or { Event: "PreToolUse" or "PostToolUse" or "PostToolUseFailure", AgentId: null } => false,
            _ => record.Stopped,
        };
        if (status != record.Status)
        {
            record.Status = status;
            record.StatusAt = input.At;
        }
    }

    /// <summary>
    /// Claude lists what's running each time it or a subagent stops, and wakes up when something
    /// finishes, so that list is what counts. In between, things are added as they start.
    /// </summary>
    private static void ApplyBackground(SessionRecord record, HookInput input)
    {
        // Compacting starts the conversation again, but leaves everything running.
        if (input.Event == "SessionEnd" || input.Event == "SessionStart" && input.Source != "compact")
        {
            record.ClearBackground();
            return;
        }

        if (input.Background is null && input.AgentId is null && input.Started is null)
        {
            // Older versions of Claude only say that a subagent started or stopped.
            record.Subagents = input.Event switch
            {
                "SubagentStart" => record.Subagents + 1,
                "SubagentStop" => Math.Max(0, record.Subagents - 1),
                _ => record.Subagents,
            };
            return;
        }

        // These hooks can finish out of order. A newer list has this in already.
        if (record.BackgroundAt is { } listedAt && input.At < listedAt)
            return;

        if (input.Background is { } tasks)
        {
            // A subagent that's stopping is still in its own list.
            record.Background = tasks.Where(t => input.Event != "SubagentStop" || t.Id != input.AgentId).ToList();
            record.BackgroundAt = input.At;
        }
        else if (input.Event == "SubagentStop")
            record.Background.RemoveAll(t => t.Id == input.AgentId);
        else if ((input.Event == "SubagentStart" ? BackgroundTask.Create(input.AgentId!, BackgroundTask.Subagent, input.AgentType) : input.Started) is { } started
                 && !record.Background.Exists(t => t.Id == started.Id))
            record.Background.Add(started);
        else
            return;
        record.Subagents = record.Background.Count(t => t.Type == BackgroundTask.Subagent);
    }

    internal static List<BackgroundTask>? BackgroundTasks(JsonElement root) =>
        root.TryGetProperty("background_tasks", out var tasks) && tasks.ValueKind == JsonValueKind.Array
            ? tasks.EnumerateArray()
                .Where(t => t.ValueKind == JsonValueKind.Object && GetString(t, "id") is not null)
                .Select(t => BackgroundTask.Create(GetString(t, "id")!, GetString(t, "type") ?? "task",
                    GetString(t, "description") is { Length: > 0 } d ? d : GetString(t, "command") ?? GetString(t, "name")))
                .ToList()
            : null;

    internal static BackgroundTask? StartedTask(JsonElement root) =>
        root.TryGetProperty("tool_response", out var response) && response.ValueKind == JsonValueKind.Object
        && GetString(response, "backgroundTaskId") is { } id
            ? BackgroundTask.Create(id, BackgroundTask.Shell,
                root.TryGetProperty("tool_input", out var tool) && tool.ValueKind == JsonValueKind.Object
                    ? GetString(tool, "description") ?? GetString(tool, "command") : null)
            : null;

    private static string NewStatus(SessionRecord record, HookInput input)
    {
        var current = record.Status;
        return input.Event switch
        {
            // Claude starts the conversation again after compacting, whether or not it's carrying on.
            "SessionStart" when input.Source == "compact" => current,
            // Stop doesn't run if you interrupt it.
            "SessionStart" or "Stop" or "Interrupt" => SessionStatus.Waiting,
            // A subagent carrying on after Claude has stopped. It can still ask you something.
            "PreToolUse" or "PostToolUse" or "PostToolUseFailure" when record.Stopped && input.AgentId is not null && !IsQuestion(input.ToolName)
                => current is SessionStatus.Attention or SessionStatus.Asking ? SessionStatus.Waiting : current,
            "UserPromptSubmit" or "PostToolUse" or "PostToolUseFailure" => SessionStatus.Busy,
            "StopFailure" => SessionStatus.Failed,
            "PreToolUse" => ToolStatus(input.ToolName),
            "PermissionRequest" => IsQuestion(input.ToolName) ? SessionStatus.Asking : SessionStatus.Attention,
            "PreCompact" => SessionStatus.Compacting,
            // A /compact you typed goes back to waiting for you; one Claude needed carries on working.
            "PostCompact" => input.Trigger == "manual" ? SessionStatus.Waiting : SessionStatus.Busy,
            "Notification" => input.NotificationType switch
            {
                "idle_prompt" when current == SessionStatus.Waiting => SessionStatus.Idle,
                "elicitation_dialog" or "elicitation_url_dialog" => SessionStatus.Asking,
                // Older Claude versions don't send a type. Keep a question showing as one.
                "permission_prompt" or null when current != SessionStatus.Asking => SessionStatus.Attention,
                _ => current,
            },
            _ => current,
        };
    }

    private static string ToolStatus(string? toolName) => toolName switch
    {
        _ when IsQuestion(toolName) => SessionStatus.Asking,
        "Bash" or "PowerShell" => SessionStatus.Command,
        "Edit" or "Write" or "NotebookEdit" => SessionStatus.Editing,
        _ => SessionStatus.Busy,
    };

    /// <summary>Tools that stop to ask you something rather than for permission.</summary>
    private static bool IsQuestion(string? toolName) => toolName is "AskUserQuestion" or "ExitPlanMode";

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
