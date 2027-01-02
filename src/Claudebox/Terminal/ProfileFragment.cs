using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claudebox.Terminal;

/// <summary>
/// cb's own Windows Terminal profiles, one for sessions and one for the dashboard, added as fragments:
/// the way apps add profiles without touching your settings.json. Windows Terminal reads fragments when
/// it starts, then lists the profiles in settings.json, where cb sees them (see
/// WindowsTerminal.ProfileFor). You can change them in Windows Terminal's settings like any other.
/// </summary>
internal static class ProfileFragment
{
    public const string Name = Config.DefaultProfile;
    public const string DashboardName = "ClaudeBox Dash";

    private const string Icon = "claude.ico", DashboardIcon = "claude-dash.ico";

    private static string Folder => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Windows Terminal", "Fragments", "ClaudeBox");

    public static string Path => System.IO.Path.Combine(Folder, "ClaudeBox.json");

    private static string DashboardPath => System.IO.Path.Combine(Folder, "ClaudeBoxDash.json");

    public static bool Exists => File.Exists(Path);

    /// <summary>
    /// Adds the profile if cb's tabs are meant to use it (the profile setting hasn't been changed)
    /// and Windows Terminal doesn't have a ClaudeBox profile of its own; brings cb's up to date if
    /// it's already there, e.g. one an older cb wrote. Returns true if it was added.
    /// </summary>
    public static bool Ensure(Config config, IReadOnlySet<string>? profiles)
    {
        var exists = Exists;
        return ShouldWrite(config, profiles, exists) && Write(Path, exists, () => Build(Name, CopyIcon(Icon)));
    }

    /// <summary>
    /// The same for the dashboard's profile, which gives its tab a brighter icon than the sessions'.
    /// The rest of it is copied from theirs, so it has the same font and so on.
    /// </summary>
    public static bool EnsureDashboard(Config config, IReadOnlySet<string>? profiles, JsonObject? sessions)
    {
        var exists = File.Exists(DashboardPath);
        return ShouldWriteDashboard(config, profiles, exists)
            && Write(DashboardPath, exists, () => Build(DashboardName, CopyIcon(DashboardIcon), sessions));
    }

    /// <summary>Returns true if it wasn't there before.</summary>
    private static bool Write(string path, bool exists, Func<string> build)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var json = build();
            if (exists && File.ReadAllText(path) == json)
                return false;
            File.WriteAllText(path, json);
            return !exists;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Couldn't add the Windows Terminal profile {path}: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Once the fragment's there, Windows Terminal lists ClaudeBox in settings.json too, so a
    /// ClaudeBox profile only means you made your own when cb hasn't written one.
    /// </summary>
    internal static bool ShouldWrite(Config config, IReadOnlySet<string>? profiles, bool exists) =>
        string.Equals(config.Profile, Name, StringComparison.OrdinalIgnoreCase)
        && (exists || profiles?.Contains(Name) != true);

    /// <summary>Unless the profile setting is none, when every tab copies the one cb was run from.</summary>
    internal static bool ShouldWriteDashboard(Config config, IReadOnlySet<string>? profiles, bool exists) =>
        config.Profile is { } profile && !Config.IsNone(profile)
        && (exists || profiles?.Contains(DashboardName) != true);

    /// <summary>
    /// A copy next to the fragment of an icon cb ships, since the tool's own folder moves with each
    /// update; a box if it's missing. They're Anthropic's Claude icon and a brighter version of it, and
    /// these profiles are the only thing cb uses them for (see NOTICE.md).
    /// </summary>
    private static string CopyIcon(string name)
    {
        var source = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", name);
        var copy = System.IO.Path.Combine(Folder, name);
        if (!File.Exists(source))
        {
            File.Delete(copy);
            return "📦";
        }
        if (!File.Exists(copy) || !File.ReadAllBytes(copy).AsSpan().SequenceEqual(File.ReadAllBytes(source)))
            File.Copy(source, copy, overwrite: true);
        return copy;
    }

    /// <summary>Hidden, since cb gives its tabs their own command: on its own it's just cmd.</summary>
    /// <param name="like">A profile to copy everything else from.</param>
    internal static string Build(string name, string icon, JsonObject? like = null)
    {
        var profile = new JsonObject
        {
            ["name"] = name,
            ["commandline"] = @"%SystemRoot%\System32\cmd.exe",
            ["icon"] = icon,
            ["hidden"] = true,
        };
        foreach (var (key, value) in like ?? [])
            if (key is not ("guid" or "source") && !profile.ContainsKey(key))
                profile[key] = value?.DeepClone();
        return new JsonObject { ["profiles"] = new JsonArray(profile) }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
