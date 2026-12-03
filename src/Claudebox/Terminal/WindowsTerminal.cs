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
    internal static string? CurrentProfile => KnownProfile(Environment.GetEnvironmentVariable("WT_PROFILE_ID"), AllProfileGuids());

    /// <summary>Every installed build's profiles together, or null if no settings file could be read.</summary>
    private static HashSet<string>? AllProfileGuids()
    {
        var found = SettingsFiles().Select(ReadProfileGuids).OfType<HashSet<string>>().ToList();
        return found.Count == 0 ? null : found.SelectMany(g => g).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The ID if it's one of the profiles; kept as it is when the profiles couldn't be read.</summary>
    internal static string? KnownProfile(string? id, IReadOnlySet<string>? profiles) =>
        string.IsNullOrEmpty(id) ? null
        : profiles is null || profiles.Contains(id) ? id
        : null;

    /// <summary>The profile GUIDs in a Windows Terminal settings file, which allows comments and trailing commas.</summary>
    internal static HashSet<string>? ParseProfileGuids(string json)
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
            return list.EnumerateArray()
                .Where(p => p.ValueKind == JsonValueKind.Object && p.TryGetProperty("guid", out var g) && g.ValueKind == JsonValueKind.String)
                .Select(p => p.GetProperty("guid").GetString()!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static HashSet<string>? ReadProfileGuids(string path)
    {
        try
        {
            return File.Exists(path) ? ParseProfileGuids(File.ReadAllText(path)) : null;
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
    public static void OpenTabs(IReadOnlyList<SessionRecord> records, bool newWindow = false)
    {
        var info = new ProcessStartInfo("wt.exe") { UseShellExecute = false };
        foreach (var arg in BuildArguments(records, AppCopy.Command(), newWindow, CurrentProfile))
            info.ArgumentList.Add(arg);

        using var process = Process.Start(info)
            ?? throw new InvalidOperationException("Failed to start Windows Terminal (wt.exe).");
    }

    internal static List<string> BuildArguments(IReadOnlyList<SessionRecord> records, IReadOnlyList<string> cbCommand, bool newWindow, string? profile = null)
    {
        List<string> args = ["-w", newWindow ? "new" : "0"];
        for (var i = 0; i < records.Count; i++)
        {
            if (i > 0)
                args.Add(";");
            args.AddRange(BuildTabArguments(records[i], cbCommand, profile));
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
