namespace Claudebox.Live;

/// <summary>Prompts waiting to be typed into a session, one to a file so nothing has to be locked.</summary>
internal static class Prompts
{
    internal sealed record Queued(string Path, string Text, bool Now);

    private const string NowEnding = ".now.txt";

    private static string Folder(string sessionId) => Path.Combine(LiveFolder.For(sessionId), "queue");

    /// <param name="now">Send it even while Claude is working, which it'll read when it can.</param>
    public static string Add(string sessionId, string text, bool now)
    {
        var path = Path.Combine(Folder(sessionId), $"{DateTime.UtcNow.Ticks:D19}-{Guid.NewGuid().ToString("N")[..6]}{(now ? NowEnding : ".txt")}");
        LiveFolder.Write(path, Clean(text));
        return path;
    }

    public static List<Queued> List(string sessionId) =>
        [.. LiveFolder.Files(Folder(sessionId), "*.txt")
            .Select(p => LiveFolder.Read(p) is { } text ? new Queued(p, text, p.EndsWith(NowEnding, StringComparison.Ordinal)) : null)
            .OfType<Queued>()];

    public static int Clear(string sessionId)
    {
        var queued = List(sessionId);
        foreach (var prompt in queued)
            LiveFolder.Delete(prompt.Path);
        return queued.Count;
    }

    /// <summary>Only text and new lines: it's going to a terminal, where other characters are keys.</summary>
    internal static string Clean(string text) =>
        string.Concat(text.ReplaceLineEndings("\n").Replace("\t", "    ").Where(c => c == '\n' || !char.IsControl(c))).Trim();
}
