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

    /// <summary>What you last typed, which Claude notes in the transcript every so often. Only the end is read, as they get large.</summary>
    public static string? LastPrompt(string? transcript)
    {
        const int tail = 512 * 1024;
        try
        {
            if (transcript is null || !File.Exists(transcript))
                return null;

            using var file = new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            file.Seek(-Math.Min(tail, file.Length), SeekOrigin.End);
            using var reader = new StreamReader(file, Encoding.UTF8);
            string? last = null;
            while (reader.ReadLine() is { } line)
                if (line.Contains("\"type\":\"last-prompt\"") && Prompt(line) is { } prompt)
                    last = prompt;
            return last;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? Prompt(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement.TryGetProperty("lastPrompt", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        }
        catch (JsonException)
        {
            // Cut off by where the read started, or still being written.
            return null;
        }
    }
}
