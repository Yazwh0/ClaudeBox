using System.Diagnostics;
using System.Text.Json;
using Claudebox.Launch;
using Claudebox.Registry;

namespace Claudebox.Terminal;

internal static class WindowsTerminal
{
    /// <summary>Windows Terminal sets WT_SESSION in every shell it hosts.</summary>
    public static bool IsHosting => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WT_SESSION"));

    /// <summary>
    /// The profile of the tab cb runs in, so new tabs look the same rather than using the default profile.
    /// A tab started from a command (wt.exe cb restore, as at login) gets a made-up profile instead, and
    /// passing that on makes every tab lose your profile's icon and settings, so only real ones count.
    /// </summary>
    internal static string? CurrentProfile => CurrentProfileIn(AllProfiles());

    private static string? CurrentProfileIn(IReadOnlySet<string>? profiles) =>
        KnownProfile(Environment.GetEnvironmentVariable("WT_PROFILE_ID"), profiles);

    /// <summary>
    /// The profile for tabs that aren't for one session (the startup window): the config's if
    /// Windows Terminal has it, otherwise the current tab's.
    /// </summary>
    internal static string? ConfiguredProfile(Config config)
    {
        var profiles = AllProfiles();
        return KnownProfile(Configured(config.Profile), profiles) ?? CurrentProfileIn(profiles);
    }

    /// <summary>Every installed build's profile GUIDs and names together, or null if no settings file could be read.</summary>
    private static HashSet<string>? AllProfiles()
    {
        var found = SettingsFiles().Select(ReadProfiles).OfType<HashSet<string>>().ToList();
        return found.Count == 0 ? null : found.SelectMany(g => g).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The ID or name if it's one of the profiles; kept as it is when the profiles couldn't be read.</summary>
    internal static string? KnownProfile(string? id, IReadOnlySet<string>? profiles) =>
        string.IsNullOrEmpty(id) ? null
        : profiles is null || profiles.Contains(id) ? id
        : null;

    /// <summary>"none" in the config means no profile of cb's own: copy the current tab's.</summary>
    private static string? Configured(string? profile) => profile is null || Config.IsNone(profile) ? null : profile;

    /// <summary>The profile GUIDs and names in a Windows Terminal settings file, which allows comments and trailing commas.</summary>
    internal static HashSet<string>? ParseProfiles(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            if (!doc.RootElement.TryGetProperty("profiles", out var profiles))
                return null;
            // Either { "defaults": ..., "list": [...] } or the older plain array.
            var list = profiles.ValueKind == JsonValueKind.Object && profiles.TryGetProperty("list", out var l) ? l : profiles;
            if (list.ValueKind != JsonValueKind.Array)
                return null;
            // wt -p takes a GUID or a name.
            return list.EnumerateArray()
                .Where(p => p.ValueKind == JsonValueKind.Object)
                .SelectMany(p => new[] { "guid", "name" }
                    .Select(key => p.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null))
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static HashSet<string>? ReadProfiles(string path)
    {
        try
        {
            return File.Exists(path) ? ParseProfiles(File.ReadAllText(path)) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Where the Store, Preview and unpackaged builds keep their settings.</summary>
    private static IEnumerable<string> SettingsFiles()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Path.Combine(local, "Packages", "Microsoft.WindowsTerminal_8wekyb3d8bbwe", "LocalState", "settings.json");
        yield return Path.Combine(local, "Packages", "Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe", "LocalState", "settings.json");
        yield return Path.Combine(local, "Microsoft", "Windows Terminal", "settings.json");
    }

    /// <summary>Opens one tab per session, each running `cb run &lt;id&gt;`, in a single wt call.</summary>
    public static void OpenTabs(IReadOnlyList<SessionRecord> records, Config config, bool newWindow = false)
    {
        var info = new ProcessStartInfo("wt.exe") { UseShellExecute = false };
        var profiles = AllProfiles();
        var current = CurrentProfileIn(profiles);
        foreach (var arg in BuildArguments(records, AppCopy.Command(), newWindow, r => ProfileFor(config, r, current, profiles)))
            info.ArgumentList.Add(arg);

        using var process = Process.Start(info)
            ?? throw new InvalidOperationException("Failed to start Windows Terminal (wt.exe).");
    }

    /// <summary>
    /// The session's work type's profile, then the config's (ClaudeBox unless changed), then the
    /// current tab's. One Windows Terminal doesn't have is skipped, so the default does nothing until
    /// you make a ClaudeBox profile. Read at each launch like claudeArgs, so a change applies to
    /// existing sessions the next time they open.
    /// </summary>
    internal static string? ProfileFor(Config config, SessionRecord record, string? current, IReadOnlySet<string>? profiles)
    {
        var workProfile = record.Work is { } work ? config.FindWork(work)?.Profile : null;
        return KnownProfile(Configured(workProfile), profiles) ?? KnownProfile(Configured(config.Profile), profiles) ?? current;
    }

    internal static List<string> BuildArguments(IReadOnlyList<SessionRecord> records, IReadOnlyList<string> cbCommand, bool newWindow,
        Func<SessionRecord, string?>? profileFor = null)
    {
        List<string> args = ["-w", newWindow ? "new" : "0"];
        for (var i = 0; i < records.Count; i++)
        {
            if (i > 0)
                args.Add(";");
            args.AddRange(BuildTabArguments(records[i], cbCommand, profileFor?.Invoke(records[i])));
        }
        return args;
    }

    internal static List<string> BuildTabArguments(SessionRecord record, IReadOnlyList<string> cbCommand, string? profile = null)
    {
        // Not --suppressApplicationTitle: that would block cb's hooks from showing the status in the
        // title too. Claude is told not to set the title instead (see ClaudeLauncher).
        List<string> args = ["new-tab", "--title", Escape(record.Name)];
        if (profile is not null)
            args.AddRange(["--profile", profile]);
        if (record.Colour is { } colour)
            args.AddRange(["--tabColor", Colours.ToHex(colour)]);
        if (record.Scheme is { } scheme)
            args.AddRange(["--colorScheme", Escape(scheme)]);
        args.AddRange(["-d", Escape(record.Cwd)]);
        args.AddRange(cbCommand.Select(Escape));
        args.AddRange(["run", record.Id]);
        return args;
    }

    /// <summary>wt treats a bare ';' as a separator between its subcommands.</summary>
    internal static string Escape(string value) => value.Replace(";", "\\;");
}
