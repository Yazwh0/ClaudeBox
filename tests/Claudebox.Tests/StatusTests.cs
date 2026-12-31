using Claudebox.Commands;
using Claudebox.Launch;
using Claudebox.Registry;

namespace Claudebox.Tests;

/// <summary>Orders of events and statuses here are as Claude 2.1.358 was seen to do them.</summary>
public sealed class StatusTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    private static SessionRecord After(params HookInput[] inputs)
    {
        var record = new SessionRecord { Name = "a", Cwd = "C:\\", Open = true };
        for (var i = 0; i < inputs.Length; i++)
            HookCommand.Apply(record, inputs[i] with { At = Start.AddSeconds(i) });
        return record;
    }

    private static HookInput Hook(string name, string? tool = null, string? agent = null) => new(name) { ToolName = tool, AgentId = agent };

    private static HookInput Stop(params BackgroundTask[] running) => new("Stop") { Background = [.. running] };

    private static readonly BackgroundTask Agent = BackgroundTask.Create("a1", BackgroundTask.Subagent, "look into it");

    private static string Check(SessionRecord record, string claude, string? waitingFor = null, double after = 60) =>
        ProcessLiveness.Check(record, new ClaudeStatus(claude, waitingFor, Start.AddSeconds(after))).Status;

    [Theory]
    [InlineData("PreToolUse", "Bash")]
    [InlineData("PermissionRequest", "Bash")]
    public void Interrupt_IsWaiting(string name, string tool)
    {
        Assert.Equal(SessionStatus.Waiting, After(Hook("UserPromptSubmit"), Hook(name, tool), Hook("Interrupt")).Status);
    }

    [Fact]
    public void Subagent_StillWorkingAfterClaudeStops_IsWaiting()
    {
        var record = After(Hook("UserPromptSubmit"), Hook("PreToolUse", "Agent"), Stop(Agent), Hook("PreToolUse", "Bash", "a1"));
        Assert.Equal(SessionStatus.Waiting, record.Status);
        Assert.Equal(1, record.Subagents);
        HookCommand.Apply(record, Hook("PermissionRequest", "Bash", "a1") with { At = Start.AddSeconds(10) });
        Assert.Equal(SessionStatus.Attention, record.Status);
        HookCommand.Apply(record, Hook("PostToolUse", "Bash", "a1") with { At = Start.AddSeconds(11) });
        Assert.Equal(SessionStatus.Waiting, record.Status);
        // It's told when the subagent finishes, and carries on.
        HookCommand.Apply(record, Hook("UserPromptSubmit") with { At = Start.AddSeconds(12) });
        Assert.Equal(SessionStatus.Busy, record.Status);
    }

    [Fact]
    public void Subagent_ThatClaudeIsWaitingFor_ShowsWhatItsDoing()
    {
        Assert.Equal(SessionStatus.Command, After(Hook("UserPromptSubmit"), Hook("PreToolUse", "Agent"), Hook("PreToolUse", "Bash", "a1")).Status);
    }

    [Theory]
    [InlineData("auto", SessionStatus.Compacting, SessionStatus.Busy)]
    [InlineData("manual", SessionStatus.Compacting, SessionStatus.Waiting)]
    public void Compacting_StartingAgainIsntWaiting(string trigger, string during, string after)
    {
        var restart = new HookInput("SessionStart") { Source = "compact" };
        Assert.Equal(during, After(Hook("PreCompact"), restart).Status);
        Assert.Equal(after, After(Hook("PreCompact"), restart, new HookInput("PostCompact") { Trigger = trigger }).Status);
    }

    [Fact]
    public void Check_Interrupted_IsWaiting()
    {
        // From a session with an older cb's hooks, and while compacting, which has no hook for it.
        Assert.Equal(SessionStatus.Waiting, Check(After(Hook("PreToolUse", "Bash")), "idle"));
        Assert.Equal(SessionStatus.Waiting, Check(After(Hook("PreCompact")), "idle"));
        Assert.Equal(SessionStatus.Waiting, Check(After(Hook("PermissionRequest", "Bash")), "shell"));
    }

    [Fact]
    public void Check_OnceApproved_IsBusy()
    {
        var record = After(Hook("UserPromptSubmit"), Hook("PermissionRequest", "Bash"));
        Assert.Equal(SessionStatus.Attention, Check(record, "waiting", "permission prompt"));
        Assert.Equal(SessionStatus.Attention, Check(record, "busy", after: -1));
        Assert.Equal((SessionStatus.Busy, Start.AddSeconds(5)), ProcessLiveness.Check(record, new ClaudeStatus("busy", null, Start.AddSeconds(5))));
    }

    [Fact]
    public void Check_SubagentAskedJustBeforeClaudeStopped_NeedsYou()
    {
        var record = After(Hook("UserPromptSubmit"), Hook("PermissionRequest", "Bash", "a1"), Stop(Agent));
        Assert.Equal(SessionStatus.Attention, Check(record, "waiting", "permission prompt"));
        Assert.Equal(SessionStatus.Waiting, Check(record, "busy")); // approved, and Claude's still waiting for you
    }

    [Fact]
    public void Check_CommandYouRan_IsBusy()
    {
        var record = After(Hook("UserPromptSubmit"), Stop());
        Assert.Equal(SessionStatus.Waiting, Check(record, "busy", after: -1)); // until Stop's hooks finish
        Assert.Equal(SessionStatus.Busy, Check(record, "busy"));
        Assert.Equal(SessionStatus.Waiting, Check(record, "waiting", "dialog open"));
    }

    [Theory]
    [InlineData("idle", null, SessionStatus.Waiting)]
    [InlineData("busy", null, SessionStatus.Busy)]
    [InlineData("waiting", "permission prompt", SessionStatus.Attention)]
    [InlineData("waiting", "input needed", SessionStatus.Asking)]
    [InlineData("waiting", "dialog open", SessionStatus.Waiting)]
    [InlineData("something new", null, SessionStatus.Running)]
    public void Check_AdoptedWhileRunning_GoesByClaude(string claude, string? waitingFor, string expected)
    {
        Assert.Equal(expected, Check(new SessionRecord { Name = "a", Cwd = "C:\\", Status = SessionStatus.Exited, StatusAt = Start.AddDays(1) }, claude, waitingFor));
    }

    [Fact]
    public void Check_KeepsWhatHooksKnowBetter()
    {
        Assert.Equal(SessionStatus.Command, Check(After(Hook("PreToolUse", "Bash")), "busy"));
        Assert.Equal(SessionStatus.Failed, Check(After(Hook("StopFailure")), "idle"));
        Assert.Equal(SessionStatus.Idle, Check(After(Stop(), new HookInput("Notification") { NotificationType = "idle_prompt" }), "idle"));
        Assert.Equal(SessionStatus.Command, ProcessLiveness.Check(After(Hook("PreToolUse", "Bash")), null).Status);
    }

    [Theory]
    [InlineData("2.1.358.0", true)]
    [InlineData("2.1.335.0", true)]
    [InlineData("2.1.334.0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void InterruptHook_OnlyForClaudesThatHaveIt(string? version, bool expected)
    {
        Assert.Equal(expected, HooksFile.HasInterrupt(version));
        Assert.Equal(expected, HooksFile.Build(["cb.exe"], HooksFile.HasInterrupt(version)).Contains("\"Interrupt\""));
    }

    [Fact]
    public void ParseStatus_OnlyFromTheSameProcess()
    {
        const string json = """{"pid":1,"sessionId":"x","procStart":"134373210211466180","status":"waiting","waitingFor":"input needed","statusUpdatedAt":1798713433818}""";
        var started = DateTimeOffset.FromFileTime(134373210211466180);
        Assert.Equal(new ClaudeStatus("waiting", "input needed", DateTimeOffset.FromUnixTimeMilliseconds(1798713433818)), RunningClaude.ParseStatus(json, started));
        Assert.Null(RunningClaude.ParseStatus(json, started.AddMinutes(1)));
        Assert.Null(RunningClaude.ParseStatus("""{"pid":1,"sessionId":"x"}""", started));
        Assert.Null(RunningClaude.ParseStatus("{", started));
    }
}
