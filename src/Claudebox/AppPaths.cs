namespace Claudebox;

/// <summary>Locations of claudebox's own files. CLAUDEBOX_HOME overrides the root (used by tests).</summary>
internal static class AppPaths
{
    public static string Root =>
        Environment.GetEnvironmentVariable("CLAUDEBOX_HOME") is { Length: > 0 } home
            ? home
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "claudebox");

    public static string Sessions => Path.Combine(Root, "sessions.json");

    public static string Config => Path.Combine(Root, "config.json");

    /// <summary>The dashboard's column widths.</summary>
    public static string Dashboard => Path.Combine(Root, "dashboard.json");

    public static string Log => Path.Combine(Root, "cb.log");

    /// <summary>The newest version of cb there is, and when that was checked (see Updates).</summary>
    public static string Latest => Path.Combine(Root, "latest.json");

    /// <summary>What running sessions and the rest of cb leave for each other (see LiveFolder).</summary>
    public static string Live => Path.Combine(Root, "live");

    /// <summary>Private copies of cb that tabs and hooks run from (see AppCopy).</summary>
    public static string Bin => Path.Combine(Root, "bin");

    public static string ClaudeProjects =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");

    /// <summary>Claude Code's own list of running sessions, one &lt;pid&gt;.json each (see RunningClaude).</summary>
    public static string ClaudeSessions =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "sessions");
}
