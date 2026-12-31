using System.Diagnostics;
using System.Text.Json;

namespace Claudebox.Launch;

/// <summary>
/// Claude Code settings passed with --settings, so cb's hooks are added without touching the
/// user's own settings files. Each hook calls back into `cb hook &lt;event&gt;`.
/// </summary>
internal static class HooksFile
{
    /// <summary>
    /// These fire on every tool call or subagent, so they run in the background rather than hold
    /// Claude up. They can finish out of order; HookCommand keeps the newest status.
    /// Declared before Events, which needs it initialised first.
    /// </summary>
    public static readonly string[] AsyncEvents =
        ["PreToolUse", "PostToolUse", "PostToolUseFailure", "PermissionRequest", "SubagentStart", "SubagentStop"];

    private const string Interrupt = "Interrupt";

    /// <summary>
    /// The first Claude with an Interrupt hook. Claude stops to warn about hooks it doesn't know each
    /// time it starts, so older ones (or an unknown version) go without. cb ls and the dashboard still
    /// notice, from what Claude says it's doing (see ProcessLiveness.Check).
    /// </summary>
    private static readonly Version InterruptSince = new(2, 1, 335);

    internal static bool HasInterrupt(string? claudeVersion) => Version.TryParse(claudeVersion, out var version) && version >= InterruptSince;

    public static readonly string[] Events =
    [
        "SessionStart", "UserPromptSubmit", "Stop", "StopFailure", Interrupt, "Notification", "PreCompact", "PostCompact", "SessionEnd",
        .. AsyncEvents,
    ];

    /// <summary>
    /// Kept beside the copy of cb it calls, so a session's hooks always point at the copy that
    /// session has pinned, whatever version of cb is installed later.
    /// </summary>
    public static string Write(IReadOnlyList<string> cbCommand, string claude)
    {
        var path = Path.Combine(AppCopy.Folder(cbCommand), "hooks.json");
        var json = Build(cbCommand, File.Exists(claude) && HasInterrupt(FileVersionInfo.GetVersionInfo(claude).FileVersion));
        if (File.Exists(path) && File.ReadAllText(path) == json)
            return path;

        // Several cb processes may write this at once; a unique temp file keeps each write atomic.
        var temp = $"{path}.{Environment.ProcessId}.tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);
        return path;
    }

    /// <summary>Forward slashes so the command works whether Claude runs hooks through bash or cmd.</summary>
    internal static string Build(IReadOnlyList<string> cbCommand, bool interrupt = true)
    {
        var command = string.Join(" ", cbCommand.Select(part => $"\"{part.Replace('\\', '/')}\"")) + " hook";
        var hooks = Events.Where(e => interrupt || e != Interrupt).ToDictionary(
            e => e,
            e => new[] { new { hooks = new[] { new { type = "command", command = $"{command} {e}", timeout = 10, @async = AsyncEvents.Contains(e) } } } });

        return JsonSerializer.Serialize(new { hooks }, Config.JsonOptions);
    }
}
