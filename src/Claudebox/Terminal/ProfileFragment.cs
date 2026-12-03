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

    public static string Path => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Windows Terminal", "Fragments", "ClaudeBox", "ClaudeBox.json");

    public static bool Exists => File.Exists(Path);

    /// <summary>
    /// Adds the profile if cb's tabs are meant to use it (the profile setting hasn't been changed)
    /// and Windows Terminal doesn't have a ClaudeBox profile already. Returns true if it was added.
    /// </summary>
    public static bool Ensure(Config config, IReadOnlySet<string>? profiles)
    {
        if (!ShouldAdd(config, profiles, Exists))
            return false;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, Build(Icon()));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Couldn't add the ClaudeBox Windows Terminal profile: {e.Message}");
            return false;
        }
    }

    internal static bool ShouldAdd(Config config, IReadOnlySet<string>? profiles, bool exists) =>
        !exists
        && string.Equals(config.Profile, Name, StringComparison.OrdinalIgnoreCase)
        && profiles?.Contains(Name) != true;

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

    /// <summary>The Claude desktop app's icon if it's installed, otherwise a box.</summary>
    private static string Icon()
    {
        var claude = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnthropicClaude", "app.ico");
        return File.Exists(claude) ? claude : "📦";
    }
}
