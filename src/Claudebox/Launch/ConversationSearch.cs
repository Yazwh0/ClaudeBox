using System.Text.Json;

namespace Claudebox.Launch;

/// <summary>A conversation with what you searched for in it, and the last place it was said.</summary>
internal sealed record Found(string SessionId, string Path, DateTime LastWritten, string? Title, string? Cwd, bool IsYou, string Excerpt);

/// <summary>Looks through everything you and Claude have said, in every folder, whether or not cb knows the session.</summary>
internal static class ConversationSearch
{
    /// <summary>The ones where one message, or the title, has all of the words. Latest first.</summary>
    public static List<Found> Find(string text, CancellationToken cancel = default) =>
        Directory.Exists(AppPaths.ClaudeProjects)
            ? Find(Directory.EnumerateDirectories(AppPaths.ClaudeProjects).SelectMany(d => Directory.EnumerateFiles(d, "*.jsonl")), text, cancel) : [];

    internal static List<Found> Find(IEnumerable<string> transcripts, string text, CancellationToken cancel = default)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (words.Count == 0)
            return [];
        // As they'd be written in the file, to rule out most lines without parsing them.
        var written = words.Select(w => w.Replace("\\", "\\\\").Replace("\"", "\\\"")).ToList();
        return
        [
            .. transcripts.AsParallel().WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount / 2, 1, 6)).WithCancellation(cancel)
                .Select(t => Look(t, words, written, cancel)).OfType<Found>().OrderByDescending(f => f.LastWritten),
        ];
    }

    private static Found? Look(string transcript, List<string> words, List<string> written, CancellationToken cancel)
    {
        string? title = null, cwd = null, titleLine = null;
        (bool IsYou, string Text)? found = null;
        try
        {
            using var file = new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            while (reader.ReadLine() is { } line)
            {
                cancel.ThrowIfCancellationRequested();
                if (cwd is null && line.Contains("\"cwd\":"))
                    cwd = Value(line, r => Text(r, "cwd"));
                if (line.Contains("-title\"") && line.Contains("Title\":"))
                    // One you gave it counts for more than Claude's own.
                    titleLine = titleLine is null || line.Contains("\"customTitle\"") || !titleLine.Contains("\"customTitle\"") ? line : titleLine;
                else if ((line.Contains("\"type\":\"user\"") || line.Contains("\"type\":\"assistant\"")) && Has(line, written)
                    && Value(line, SessionDetails.Said) is { } said && Has(said.Text, words))
                    found = (said.IsYou, said.Text);
            }
            if (titleLine is not null)
                title = Value(titleLine, r => Text(r, "customTitle") ?? Text(r, "aiTitle"));
            if (found is null && (title is null || !Has(title, words)))
                return null;
            return new Found(Path.GetFileNameWithoutExtension(transcript), transcript, File.GetLastWriteTime(transcript), title, cwd,
                found?.IsYou ?? false, found is { } f ? Excerpt(f.Text, words[0]) : "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool Has(string text, List<string> words) => words.TrueForAll(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static T? Value<T>(string line, Func<JsonElement, T?> read) where T : class
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? read(doc.RootElement) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement line, string name) =>
        line.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>One line with the word in it and some of what's around it.</summary>
    internal static string Excerpt(string text, string word)
    {
        const int before = 40, length = 200;
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var at = Math.Max(0, text.IndexOf(word, StringComparison.OrdinalIgnoreCase));
        var start = at <= before ? 0 : text.IndexOf(' ', at - before) is var space && space >= 0 && space < at ? space + 1 : at;
        return (start > 0 ? "…" : "") + (text.Length - start <= length ? text[start..] : text.Substring(start, length) + "…");
    }
}
