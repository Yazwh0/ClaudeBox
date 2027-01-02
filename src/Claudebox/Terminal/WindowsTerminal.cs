using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    /// The profile for the window cb startup opens when you log in: the config's if Windows Terminal
    /// has it, otherwise the current tab's. Windows Terminal starts afresh
    /// then, so it'll have read cb's profile fragment even if the running one hasn't yet.
    /// </summary>
    internal static string? StartupProfile(Config config)
    {
        var profiles = AllProfiles();
        if (ProfileFragment.Ensure(config, profiles))
            Console.WriteLine($"Added a {ProfileFragment.Name} profile to Windows Terminal for cb's tabs.");
        return StartupProfile(config, profiles, ProfileFragment.Exists, CurrentProfileIn(profiles));
    }

    /// <summary>For cb doctor: which profile cb's tabs get.</summary>
    internal static string DescribeProfile(Config config)
    {
        var profiles = AllProfiles();
        if (Configured(config.Profile) is not { } profile)
            return "Tabs copy the profile of the tab you run cb from (profile is none)";
        if (KnownProfile(profile, profiles) is not null)
            return $"Tabs open in the {profile} Windows Terminal profile";
        if (string.Equals(profile, ProfileFragment.Name, StringComparison.OrdinalIgnoreCase) && ProfileFragment.Exists)
            return $"The {profile} profile is added but Windows Terminal hasn't read it yet: restart it ({ProfileFragment.Path})";
        return $"Windows Terminal has no {profile} profile, so tabs copy the profile of the tab you run cb from";
    }

    internal static string? StartupProfile(Config config, IReadOnlySet<string>? profiles, bool fragmentExists, string? current) =>
        fragmentExists && string.Equals(config.Profile, ProfileFragment.Name, StringComparison.OrdinalIgnoreCase)
            ? ProfileFragment.Name
            : KnownProfile(Configured(config.Profile), profiles) ?? current;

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

    /// <summary>A profile's settings, by its GUID or name, or null if it isn't in the file.</summary>
    internal static JsonObject? ParseProfile(string json, string id)
    {
        try
        {
            var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var profiles = (root as JsonObject)?["profiles"];
            return ((profiles as JsonObject)?["list"] ?? profiles) is not JsonArray list ? null
                : list.OfType<JsonObject>().FirstOrDefault(p => Is(p["guid"]) || Is(p["name"]));
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            // ArgumentException is for the same setting twice.
            return null;
        }

        bool Is(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var text) && text.Equals(id, StringComparison.OrdinalIgnoreCase);
    }

    private static JsonObject? ReadProfile(string id)
    {
        foreach (var path in SettingsFiles())
        {
            try
            {
                if (File.Exists(path) && ParseProfile(File.ReadAllText(path), id) is { } profile)
                    return profile;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The same as not finding it there.
            }
        }
        return null;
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
        if (ProfileFragment.Ensure(config, profiles))
            Console.WriteLine($"Added a {ProfileFragment.Name} profile to Windows Terminal for cb's tabs. They'll use it once Windows Terminal restarts.");
        var current = CurrentProfileIn(profiles);
        foreach (var arg in BuildArguments(records, AppCopy.Command(), newWindow, r => ProfileFor(config, r, current, profiles)))
            info.ArgumentList.Add(arg);

        using var process = Process.Start(info)
            ?? throw new InvalidOperationException("Failed to start Windows Terminal (wt.exe).");
    }

    /// <summary>Opens cb dash in a tab of its own, in the folder cb was run from.</summary>
    public static void OpenDashboard(string title, Config config, bool newWindow)
    {
        var info = new ProcessStartInfo("wt.exe") { UseShellExecute = false };
        var profiles = AllProfiles();
        if (ProfileFragment.EnsureDashboard(config, profiles, Configured(config.Profile) is { } sessions ? ReadProfile(sessions) : null))
            Console.WriteLine($"Added a {ProfileFragment.DashboardName} profile to Windows Terminal for the dashboard. It'll use it once Windows Terminal restarts.");
        var profile = DashboardProfile(config, profiles, CurrentProfileIn(profiles));
        foreach (var arg in BuildDashboardArguments(title, Environment.CurrentDirectory, AppCopy.Command(), newWindow, profile))
            info.ArgumentList.Add(arg);

        using var process = Process.Start(info)
            ?? throw new InvalidOperationException("Failed to start Windows Terminal (wt.exe).");
    }

    /// <summary>The dashboard's own profile once Windows Terminal has read it, and until then the one sessions get.</summary>
    internal static string? DashboardProfile(Config config, IReadOnlySet<string>? profiles, string? current) =>
        Configured(config.Profile) is not { } sessions ? current
        : profiles?.Contains(ProfileFragment.DashboardName) == true ? ProfileFragment.DashboardName
        : KnownProfile(sessions, profiles) ?? current;

    internal static List<string> BuildDashboardArguments(string title, string folder, IReadOnlyList<string> cbCommand, bool newWindow, string? profile)
    {
        List<string> args = ["-w", newWindow ? "new" : "0", "new-tab", "--title", Escape(title)];
        if (profile is not null)
            args.AddRange(["--profile", profile]);
        // --here, or it would open another tab.
        args.AddRange(["-d", Escape(folder), .. cbCommand.Select(Escape), "dash", "--here"]);
        return args;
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
