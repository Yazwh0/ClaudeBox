using System.Text;
using System.Text.Json;

namespace Claudebox.Launch;

/// <summary>Things about a session that cb doesn't keep, read from its folder and transcript.</summary>
internal static class SessionDetails
{
    /// <summary>The git branch checked out in a folder (or a short commit hash), without running git. Null outside a repo.</summary>
    public static string? Branch(string folder)
    {
        try
        {
            for (var dir = new DirectoryInfo(folder); dir is not null; dir = dir.Parent)
            {
                var git = Path.Combine(dir.FullName, ".git");
                // In a worktree or submodule, .git is a file saying where the real one is.
                if (File.Exists(git) && File.ReadAllText(git).Trim() is var link && link.StartsWith("gitdir: "))
                    git = Path.GetFullPath(link["gitdir: ".Length..], dir.FullName);
                var head = Path.Combine(git, "HEAD");
                if (!File.Exists(head))
                    continue;

                const string branch = "ref: refs/heads/";
                var text = File.ReadAllText(head).Trim();
                return text.StartsWith(branch) ? text[branch.Length..] : text.Length >= 7 ? text[..7] : null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Only decoration, so do without.
        }
        return null;
    }

    /// <summary>
    /// What you last typed, which Claude notes in the transcript every so often, and the last thing
    /// it said. Only the end is read, as transcripts get large.
    /// </summary>
    public static (string? Prompt, string? Reply) LastSaid(string? transcript)
    {
        const int tail = 512 * 1024;
        try
        {
            if (transcript is null || !File.Exists(transcript))
                return default;

            using var file = new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            file.Seek(-Math.Min(tail, file.Length), SeekOrigin.End);
            using var reader = new StreamReader(file, Encoding.UTF8);
            List<string> prompts = [], replies = [];
            while (reader.ReadLine() is { } line)
            {
                if (line.Contains("\"type\":\"last-prompt\""))
                    prompts.Add(line);
                else if (line.Contains("\"type\":\"assistant\"") && line.Contains("\"type\":\"text\""))
                    replies.Add(line);
            }
            // Latest first, so usually only one of each has to be parsed.
            return (Latest(prompts, Prompt), Latest(replies, Reply));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return default;
        }
    }

    private static string? Latest(List<string> lines, Func<JsonElement, string?> read)
    {
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            try
            {
                using var doc = JsonDocument.Parse(lines[i]);
                if (doc.RootElement.ValueKind == JsonValueKind.Object && read(doc.RootElement) is { Length: > 0 } text)
                    return text;
            }
            catch (JsonException)
            {
                // Cut off by where the read started, or still being written.
            }
        }
        return null;
    }

    private static string? Prompt(JsonElement line) => Text(line, "lastPrompt");

    /// <summary>What Claude said to you, leaving out subagents and messages that only use tools.</summary>
    private static string? Reply(JsonElement line)
    {
        if (Text(line, "type") != "assistant" || line.TryGetProperty("isSidechain", out var side) && side.ValueKind == JsonValueKind.True
            || !line.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            return null;
        return string.Join('\n', content.EnumerateArray()
            .Where(c => c.ValueKind == JsonValueKind.Object && Text(c, "type") == "text")
            .Select(c => Text(c, "text"))).Trim();
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
