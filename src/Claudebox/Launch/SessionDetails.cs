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

    /// <summary>Something you or Claude said.</summary>
    internal sealed record Message(bool IsYou, string Text);

    /// <summary>What was said, oldest first, from the last few megabytes: no tools, subagents, or anything Claude Code adds itself.</summary>
    public static List<Message> Conversation(string transcript)
    {
        const int tail = 4 * 1024 * 1024;
        List<Message> messages = [];
        try
        {
            if (!File.Exists(transcript))
                return messages;
            using var file = new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            file.Seek(-Math.Min(tail, file.Length), SeekOrigin.End);
            using var reader = new StreamReader(file, Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                if (!line.Contains("\"type\":\"user\"") && !line.Contains("\"type\":\"assistant\""))
                    continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    if (Said(doc.RootElement) is not { } said)
                        continue;
                    // Claude says things between using tools, which reads as one.
                    if (!said.IsYou && messages is [.., { IsYou: false } last])
                        messages[^1] = last with { Text = last.Text + "\n\n" + said.Text };
                    else
                        messages.Add(said);
                }
                catch (JsonException)
                {
                    // Cut off by where the read started, or still being written.
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // What there is will do.
        }
        return messages;
    }

    /// <summary>What a line of a transcript says, if it's something either of you said.</summary>
    public static Message? Said(JsonElement line) => Text(line, "type") switch
    {
        "user" when Typed(line) is { Length: > 0 } text => new Message(true, text),
        "assistant" when Reply(line) is { Length: > 0 } text => new Message(false, text),
        _ => null,
    };

    /// <summary>What you typed, if you did: tool results and notes from Claude Code are also from the user.</summary>
    private static string? Typed(JsonElement line)
    {
        if (IsTrue(line, "isSidechain") || IsTrue(line, "isMeta") || IsTrue(line, "isCompactSummary") || !line.TryGetProperty("message", out var message)
            || message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("content", out var content))
            return null;
        var text = content.ValueKind == JsonValueKind.String ? content.GetString()!
            : content.ValueKind == JsonValueKind.Array ? string.Join('\n', content.EnumerateArray()
                .Where(c => c.ValueKind == JsonValueKind.Object && Text(c, "type") == "text").Select(c => Text(c, "text")))
            : "";
        text = text.Trim();
        return text.StartsWith('<') ? null : text;
    }

    private static bool IsTrue(JsonElement line, string name) => line.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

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
