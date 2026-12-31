using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claudebox.Launch;

/// <summary>
/// Claude only tells a status line how full its context is and how much of your limits is used, and a
/// session can only have one. So cb puts itself in front of yours, taking a copy of what it's told (see
/// UsageCommand). Without one of your own there's nothing, as even an empty one takes up a row.
/// </summary>
internal static class StatusLine
{
    public const string Argument = "statusline";

    /// <summary>Your status line with cb in front, or null to leave it alone.</summary>
    public static JsonObject? Wrap(string cwd, string cb) => HasBash() ? Wrap(ClaudeSettings.Managed, ClaudeSettings.Files(cwd), cb) : null;

    internal static JsonObject? Wrap(string managed, IEnumerable<string> files, string cb)
    {
        // An organisation's goes ahead of anything cb can pass.
        if (Read(managed) is not null || files.Where(f => f != managed).Select(Read).FirstOrDefault(s => s is not null) is not { } yours
            || yours["command"] is not JsonValue value || !value.TryGetValue<string>(out var command) || command.Contains('\n'))
            return null;
        yours["command"] = $"{cb} {Argument} | ( {command} )";
        return yours;
    }

    private static JsonObject? Read(string file)
    {
        try
        {
            return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file), documentOptions: ClaudeSettings.Lenient) is JsonObject settings
                && settings["statusLine"] is JsonObject line ? line.DeepClone().AsObject() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Claude runs it with Git Bash, or PowerShell if that isn't installed, which would need it written another way.</summary>
    private static bool HasBash() =>
        !OperatingSystem.IsWindows()
        || File.Exists(Environment.GetEnvironmentVariable("CLAUDE_CODE_GIT_BASH_PATH"))
        || File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe"))
        || Programs.Find("git") is { } git && File.Exists(Path.Combine(Path.GetDirectoryName(git)!, "..", "bin", "bash.exe"));
}

/// <summary>Claude's own settings files.</summary>
internal static class ClaudeSettings
{
    public static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static string Managed =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ClaudeCode", "managed-settings.json");

    /// <summary>Managed, then the folder's own (local before shared), then yours, as Claude ranks them.</summary>
    public static IEnumerable<string> Files(string cwd) =>
    [
        Managed,
        Path.Combine(cwd, ".claude", "settings.local.json"),
        Path.Combine(cwd, ".claude", "settings.json"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json"),
    ];
}
