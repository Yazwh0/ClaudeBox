using Claudebox.Launch;
using Claudebox.Live;
using Claudebox.Registry;

namespace Claudebox.Commands;

/// <summary>`cb answer` and `cb send`: dealing with a session without going to its tab.</summary>
internal static class TalkCommands
{
    /// <summary>
    /// Shows what a session is asking and answers it. Approving needs you to have seen what for: either
    /// here, or by giving the id of the one you mean.
    /// </summary>
    public static int Answer(string query, string? reply, string? id)
    {
        if (IsClaude())
            return Fail("Only you can answer what a session asks, not Claude.");
        var record = SessionResolver.Resolve(SessionStore.Default.ReadAll(), query);
        var asks = ProcessLiveness.IsAlive(record) ? Asks.Pending(record.Id) : [];
        if (asks.Count == 0)
            return Fail(ProcessLiveness.IsAlive(record) && ProcessLiveness.EffectiveStatus(record) is SessionStatus.Attention or SessionStatus.Asking
                ? $"'{record.Name}' is asking something, but only its tab can answer. Sessions need reopening with this version of cb first."
                : $"'{record.Name}' isn't asking anything.");
        if ((id is null ? asks[0] : asks.Find(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) is not { } ask)
            return Fail($"'{record.Name}' isn't asking that any more.");

        var canAsk = !Console.IsInputRedirected && !Console.IsOutputRedirected;
        Console.WriteLine($"{record.Name}, {ask.Tool}{(ask.AgentId is null ? "" : " (from a subagent)")}:");
        if (!ask.IsQuestion)
            foreach (var line in ask.Lines())
                Console.WriteLine($"  {Safe(line)}");

        var answer = ask.IsQuestion ? Questions(ask, reply, canAsk) : Approval(ask, reply, id is not null, canAsk);
        if (answer is null)
            return 1;
        if (!Asks.Answer(record.Id, ask, answer))
            return Fail($"'{record.Name}' had already been answered.");
        Console.WriteLine($"Answered '{record.Name}'.");
        return 0;
    }

    private static string? Approval(Ask ask, string? reply, bool sawIt, bool canAsk)
    {
        if (reply is null || IsYes(reply) && !sawIt)
        {
            if (!canAsk)
            {
                Fail($"Say which one you're answering, as it could have changed since you looked: --id {ask.Id}");
                return null;
            }
            Console.Write("Approve? (y, n, or what to do instead) ");
            reply = Console.ReadLine()?.Trim();
        }
        if (string.IsNullOrEmpty(reply))
        {
            Fail("Left it as it is.");
            return null;
        }
        return IsYes(reply) ? ask.Allow() : reply.ToLowerInvariant() is "n" or "no" ? ask.Deny(null) : ask.Deny(reply);
    }

    private static string? Questions(Ask ask, string? reply, bool canAsk)
    {
        if (reply is not null && ask.Questions.Count > 1)
        {
            Fail("It's asking more than one thing, so leave the answer off and you'll be asked each in turn.");
            return null;
        }
        List<string> answers = [];
        foreach (var question in ask.Questions)
        {
            Console.WriteLine($"  {Safe(question.Text)}");
            for (var i = 0; i < question.Options.Count; i++)
                Console.WriteLine($"  {i + 1}. {Safe(question.Options[i].Label)}{(question.Options[i].Description is { Length: > 0 } d ? $": {Safe(d)}" : "")}");
            var typed = reply;
            if (typed is null)
            {
                if (!canAsk)
                {
                    Fail("Give the number of an option, or your own answer.");
                    return null;
                }
                Console.Write(question.Multiple ? "Numbers with commas between, or your own answer: " : "A number, or your own answer: ");
                typed = Console.ReadLine() ?? "";
            }
            if (Ask.Choose(question, typed) is not { } answer)
            {
                Fail("That isn't one of the options. Left it as it is.");
                return null;
            }
            answers.Add(answer);
        }
        return ask.Reply(answers);
    }

    private static bool IsYes(string reply) => reply.Trim().ToLowerInvariant() is "y" or "yes";

    public static int Send(string query, string[] words, bool now, bool list, bool clear)
    {
        var record = SessionResolver.Resolve(SessionStore.Default.ReadAll(), query);
        if (list)
        {
            var queued = Prompts.List(record.Id);
            Console.WriteLine(queued.Count == 0 ? $"Nothing is queued for '{record.Name}'." : $"Queued for '{record.Name}':");
            for (var i = 0; i < queued.Count; i++)
                Console.WriteLine($"{i + 1,3}. {Notifier.Cut(queued[i].Text, 200)}");
            return 0;
        }
        // It'd look to the other one as if you'd said it.
        if (IsClaude())
            return Fail("Only you can send a session prompts, not Claude.");
        if (clear)
        {
            var count = Prompts.Clear(record.Id);
            Console.WriteLine($"Removed {count} prompt{(count == 1 ? "" : "s")} queued for '{record.Name}'.");
            return 0;
        }

        var text = words.Length > 0 ? string.Join(' ', words) : Console.IsInputRedirected ? Console.In.ReadToEnd() : "";
        if (Prompts.Clean(text).Length == 0)
            return Fail("What should it say? E.g. cb send \"API refactor\" \"now run the tests\"");
        if (Check(record) is { } problem)
            return Fail(problem);

        var path = Prompts.Add(record.Id, text, now);
        for (var i = 0; i < 25 && File.Exists(path); i++)
            Thread.Sleep(200);
        var ahead = Prompts.List(record.Id).Count - 1;
        Console.WriteLine(!File.Exists(path) ? $"Sent to '{record.Name}'."
            : $"Queued for '{record.Name}' until it's free{(ahead > 0 ? $", after {ahead} other{(ahead == 1 ? "" : "s")}" : "")}.");
        return 0;
    }

    /// <summary>Why a session can't be sent anything, or null if it can.</summary>
    internal static string? Check(SessionRecord record) =>
        !ProcessLiveness.IsAlive(record) ? $"'{record.Name}' isn't running. Open it first with cb resume."
        : !LiveFolder.IsOpen(record) ? $"'{record.Name}' was opened with an older cb. Close it and resume it first."
        : null;

    /// <summary>
    /// Claude can run cb like anything else, and mustn't be able to approve its own requests or
    /// put words in your mouth.
    /// </summary>
    private static bool IsClaude() => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDECODE"));

    /// <summary>Without control characters, which could hide part of a command.</summary>
    private static string Safe(string text) => string.Concat(text.Select(c => char.IsControl(c) ? '·' : c));

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
