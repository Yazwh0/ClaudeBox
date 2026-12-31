using System.Diagnostics;
using System.Text.Json;
using Claudebox.Launch;
using Claudebox.Registry;

namespace Claudebox.Live;

/// <summary>
/// The prompts sessions have up. The hook Claude runs for one leaves it here and waits; an answer left
/// beside it goes back to Claude. You can answer in the tab as usual, in which case the hook gives up.
/// </summary>
internal static class Asks
{
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(200);

    private static string AskPath(string sessionId, string id) => Path.Combine(LiveFolder.For(sessionId), $"ask-{id}.json");

    private static string AnswerPath(string sessionId, string id) => Path.Combine(LiveFolder.For(sessionId), $"answer-{id}.json");

    /// <summary>What a session is asking, oldest first.</summary>
    public static List<Ask> Pending(string sessionId) =>
        [.. LiveFolder.Files(LiveFolder.For(sessionId), "ask-*.json").Select(Parse).OfType<Ask>().Where(a => IsRunning(a.Pid)).OrderBy(a => a.At)];

    private static Ask? Parse(string path)
    {
        try
        {
            return LiveFolder.Read(path) is { } json ? JsonSerializer.Deserialize<Ask>(json, Config.JsonOptions) : null;
        }
        catch (JsonException e)
        {
            Log.Write($"Couldn't read {path}: {e.Message}");
            return null;
        }
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// For the hook: waits for an answer and returns it, or null if you've answered in the tab, or
    /// Claude has gone.
    /// </summary>
    public static string? Hold(string sessionId, Ask ask, Func<ClaudeStatus?> claude, Func<bool> isAlive)
    {
        var (path, answerPath) = (AskPath(sessionId, ask.Id), AnswerPath(sessionId, ask.Id));
        LiveFolder.Write(path, JsonSerializer.Serialize(ask, Config.JsonOptions));
        try
        {
            var (wasWaiting, gone) = (false, 0);
            for (var i = 1; ; i++)
            {
                Thread.Sleep(Every);
                if (LiveFolder.Read(answerPath) is { } answer)
                    return answer;
                if (!File.Exists(path))
                    return null; // another hook knew it had been answered
                if (i % 3 != 0)
                    continue;

                // Claude takes a moment to say it's waiting, and with a subagent's prompt that can be until it stops itself.
                var status = claude();
                wasWaiting |= status is { Status: "waiting" };
                gone = status is { Status: not "waiting" } && (wasWaiting || ask.AgentId is null && i > 25) ? gone + 1 : 0;
                if (gone >= 2 || !isAlive())
                    return null;
            }
        }
        finally
        {
            LiveFolder.Delete(path);
            LiveFolder.Delete(answerPath);
        }
    }

    /// <summary>Answers a prompt. False if it had already been answered, or has gone.</summary>
    public static bool Answer(string sessionId, Ask ask, string answer)
    {
        var (path, answerPath) = (AskPath(sessionId, ask.Id), AnswerPath(sessionId, ask.Id));
        if (!File.Exists(path))
            return false;
        LiveFolder.Write(answerPath, answer);
        for (var i = 0; i < 40; i++)
        {
            Thread.Sleep(50);
            if (!File.Exists(answerPath))
                return true;
        }
        LiveFolder.Delete(answerPath);
        return false;
    }

    /// <summary>Forgets the prompts a hook shows have been dealt with: a tool that has now run, or everything Claude itself asked.</summary>
    public static void Forget(string sessionId, Func<Ask, bool> done)
    {
        foreach (var path in LiveFolder.Files(LiveFolder.For(sessionId), "ask-*.json"))
            if (Parse(path) is { } ask && done(ask))
                LiveFolder.Delete(path);
    }
}
