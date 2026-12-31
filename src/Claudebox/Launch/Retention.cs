using System.Text;
using System.Text.Json;
using Claudebox.Registry;

namespace Claudebox.Launch;

/// <summary>When Claude will delete a session's conversation. No date means it's gone already.</summary>
internal sealed record Expiry(DateTimeOffset? At)
{
    /// <summary>For lists: "12d", "&lt;1d", "due" (it goes when Claude next tidies up) or "gone".</summary>
    public string Text(DateTimeOffset now) =>
        At is not { } at ? "gone"
        : at <= now ? "due"
        : (at - now).TotalDays < 1 ? "<1d"
        : $"{(int)(at - now).TotalDays}d";

    public string Sentence(DateTimeOffset now) =>
        At is not { } at ? "Claude has deleted this conversation, so it would start afresh"
        : at <= now ? "Claude will delete this conversation next time it tidies up, unless you use it"
        : $"Claude deletes this conversation in {Text(now) switch { "<1d" => "less than a day", "1d" => "1 day", var d => $"{d[..^1]} days" }} " +
          $"({at.LocalDateTime:d MMM yyyy}), unless you use it";
}

/// <summary>
/// Claude Code deletes conversations that haven't changed for a while (cleanupPeriodDays in its
/// settings) as it starts. Locking a session in cb doesn't stop that, so cb shows how long is left.
/// </summary>
internal static class Retention
{
    private const int DefaultDays = 30;

    /// <summary>Null if Claude won't delete it, or it hasn't had a message to delete.</summary>
    public static Expiry? For(SessionRecord record)
    {
        if (Transcripts.Find(record.SessionId, record.TranscriptPath) is not { } path)
            return record.Status == SessionStatus.New ? null : new Expiry(null);
        try
        {
            return For(path, Days(SettingsFiles(record.Cwd)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static Expiry? For(string transcript, int days) =>
        IsFromDesktop(transcript) ? null : new Expiry(new DateTimeOffset(File.GetLastWriteTimeUtc(transcript)).AddDays(days));

    /// <summary>The first of these settings files, most important first, that says; otherwise Claude's default.</summary>
    internal static int Days(IEnumerable<string> settingsFiles)
    {
        foreach (var file in settingsFiles)
        {
            try
            {
                if (!File.Exists(file))
                    continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(file),
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("cleanupPeriodDays", out var value)
                    && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var days) && days >= 1)
                    return Math.Min(days, 100_000); // so a huge one can't go past the last date there is
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                // Claude doesn't tidy up at all with settings it can't read, so this errs on the early side.
            }
        }
        return DefaultDays;
    }

    /// <summary>Managed, then the folder's own (local before shared), then yours, as Claude ranks them.</summary>
    private static IEnumerable<string> SettingsFiles(string cwd) =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ClaudeCode", "managed-settings.json"),
        Path.Combine(cwd, ".claude", "settings.local.json"),
        Path.Combine(cwd, ".claude", "settings.json"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json"),
    ];

    private static readonly Dictionary<string, (DateTime Written, bool Desktop)> Known = [];

    /// <summary>
    /// Claude keeps conversations started or last continued in its desktop app, however old. Each
    /// message says where it came from; only the start and end are read, as transcripts get large.
    /// </summary>
    private static bool IsFromDesktop(string transcript)
    {
        const int part = 256 * 1024;
        var written = File.GetLastWriteTimeUtc(transcript);
        if (Known.TryGetValue(transcript, out var known) && known.Written == written)
            return known.Desktop;

        using var file = new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var start = ReadPart(file, 0);
        var end = file.Length > part ? ReadPart(file, file.Length - part) : start;
        var desktop = At(start, start.IndexOf(Entrypoint, StringComparison.Ordinal)) || At(end, end.LastIndexOf(Entrypoint, StringComparison.Ordinal));
        Known[transcript] = (written, desktop);
        return desktop;

        static bool At(string text, int index) =>
            index >= 0 && text.AsSpan(index + Entrypoint.Length).StartsWith("claude-desktop");

        static string ReadPart(FileStream file, long from)
        {
            file.Seek(from, SeekOrigin.Begin);
            var bytes = new byte[part];
            return Encoding.UTF8.GetString(bytes, 0, file.ReadAtLeast(bytes, part, throwOnEndOfStream: false));
        }
    }

    private const string Entrypoint = "\"entrypoint\":\"";
}
