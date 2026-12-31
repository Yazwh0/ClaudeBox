using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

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

    /// <summary>
    /// The first Claude this has been tried with that shows a permission prompt while its hook is still
    /// running. An older one might not until the hook has finished, so there it doesn't wait.
    /// </summary>
    private static readonly Version HoldSince = new(2, 1, 358);

    /// <summary>As long as you might leave a prompt up, in seconds.</summary>
    private const int HoldTime = 24 * 60 * 60;

    internal static bool HasInterrupt(string? claudeVersion) => IsAtLeast(claudeVersion, InterruptSince);

    private static bool IsAtLeast(string? claudeVersion, Version needed) => Version.TryParse(claudeVersion, out var version) && version >= needed;

    public static readonly string[] Events =
    [
        "SessionStart", "UserPromptSubmit", "Stop", "StopFailure", Interrupt, "Notification", "PreCompact", "PostCompact", "SessionEnd",
        .. AsyncEvents,
    ];

    /// <summary>Tells cb hook to wait for an answer (see Asks).</summary>
    public const string HoldArgument = "hold";

    /// <summary>
    /// Kept beside the copy of cb it calls, so a session's hooks always point at the copy that
    /// session has pinned, whatever version of cb is installed later. Named after what's in it, as that
    /// depends on the version of Claude and your status line, and other sessions could be using another.
    /// </summary>
    public static string Write(IReadOnlyList<string> cbCommand, string claude, string cwd)
    {
        var json = Build(cbCommand, File.Exists(claude) ? FileVersionInfo.GetVersionInfo(claude).FileVersion : null, StatusLine.Wrap(cwd, ForShell(cbCommand)));
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..12];
        var path = Path.Combine(AppCopy.Folder(cbCommand), $"hooks-{hash}.json");
        if (File.Exists(path) && File.ReadAllText(path) == json)
            return path;

        // Several cb processes may write this at once; a unique temp file keeps each write atomic.
        var temp = $"{path}.{Environment.ProcessId}.tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);
        return path;
    }

    /// <summary>Forward slashes so the command works whether Claude runs hooks through bash or cmd.</summary>
    private static string ForShell(IReadOnlyList<string> cbCommand) =>
        string.Join(" ", cbCommand.Select(part => $"\"{part.Replace('\\', '/')}\""));

    internal static string Build(IReadOnlyList<string> cbCommand, string? claudeVersion, JsonObject? statusLine = null)
    {
        var command = ForShell(cbCommand) + " hook";
        var holds = IsAtLeast(claudeVersion, HoldSince);
        var hooks = Events.Where(e => e != Interrupt || HasInterrupt(claudeVersion)).ToDictionary(
            e => e,
            e => new[] { new { hooks = new[] { holds && e == "PermissionRequest"
                ? new { type = "command", command = $"{command} {e} {HoldArgument}", timeout = HoldTime, @async = false }
                : new { type = "command", command = $"{command} {e}", timeout = 10, @async = AsyncEvents.Contains(e) } } } });

        return statusLine is null ? JsonSerializer.Serialize(new { hooks }, Config.JsonOptions)
            : JsonSerializer.Serialize(new { hooks, statusLine }, Config.JsonOptions);
    }
}
