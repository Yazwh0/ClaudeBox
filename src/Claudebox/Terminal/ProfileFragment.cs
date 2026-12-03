using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claudebox.Terminal;

/// <summary>
/// cb's own Windows Terminal profile, added as a fragment: the way apps add profiles without
/// touching your settings.json. Windows Terminal reads fragments when it starts, then lists the
/// profile in settings.json, where cb sees it (see WindowsTerminal.ProfileFor). You can change it
/// in Windows Terminal's settings like any other.
/// </summary>
internal static class ProfileFragment
{
    public const string Name = Config.DefaultProfile;

    private static string Folder => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Windows Terminal", "Fragments", "ClaudeBox");

    public static string Path => System.IO.Path.Combine(Folder, "ClaudeBox.json");

    public static bool Exists => File.Exists(Path);

    /// <summary>
    /// Adds the profile if cb's tabs are meant to use it (the profile setting hasn't been changed)
    /// and Windows Terminal doesn't have a ClaudeBox profile of its own; brings cb's up to date if
    /// it's already there, e.g. one an older cb wrote. Returns true if it was added.
    /// </summary>
    public static bool Ensure(Config config, IReadOnlySet<string>? profiles)
    {
        var exists = Exists;
        if (!ShouldWrite(config, profiles, exists))
            return false;
        try
        {
            Directory.CreateDirectory(Folder);
            var json = Build(CopyIcon(PackagedIcon()));
            if (exists && File.ReadAllText(Path) == json)
                return false;
            File.WriteAllText(Path, json);
            return !exists;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Couldn't add the ClaudeBox Windows Terminal profile: {e.Message}");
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

    /// <summary>
    /// The Claude icon cb ships. It's Anthropic's, and this profile is the only thing cb uses it
    /// for (see NOTICE.md).
    /// </summary>
    private static string? PackagedIcon()
    {
        var icon = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "claude.ico");
        return File.Exists(icon) ? icon : null;
    }

    /// <summary>
    /// A copy of the icon next to the fragment, since the tool's own folder moves with each update;
    /// a box if it's missing.
    /// </summary>
    private static string CopyIcon(string? source)
    {
        var copy = System.IO.Path.Combine(Folder, "claude.ico");
        if (source is null)
        {
            File.Delete(copy);
            return "📦";
        }
        if (!File.Exists(copy) || !File.ReadAllBytes(copy).AsSpan().SequenceEqual(File.ReadAllBytes(source)))
            File.Copy(source, copy, overwrite: true);
        return copy;
    }

    /// <summary>Hidden, since cb gives its tabs their own command: on its own it's just cmd.</summary>
    internal static string Build(string icon) => new JsonObject
    {
        ["profiles"] = new JsonArray(new JsonObject
        {
            ["name"] = Name,
            ["commandline"] = @"%SystemRoot%\System32\cmd.exe",
            ["icon"] = icon,
            ["hidden"] = true,
        }),
    }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
}
