using System.Text.Json;
using Claudebox.Dashboard;
using Claudebox.Launch;
using Claudebox.Live;
using Claudebox.Registry;

namespace Claudebox.Tests;

public sealed class PopupTests
{
    private static Ask Make(string tool, string input) => new("id", tool, JsonDocument.Parse(input).RootElement, DateTimeOffset.Now, 1, null);

    private static Ask Bash(string command) => Make("Bash", JsonSerializer.Serialize(new { command }));

    private static readonly Ask Question = Make("AskUserQuestion", """
        {"questions":[{"question":"Tea or coffee?","options":[{"label":"Tea","description":"Leaves in hot water"},{"label":"Coffee"}]},
                      {"question":"Extras?","multiSelect":true,"options":[{"label":"Milk"},{"label":"Sugar"},{"label":"Biscuit"}]}]}
        """);

    internal static IEnumerable<Popup> Every() =>
    [
        Popup(Bash(string.Join('\n', Enumerable.Repeat(new string('x', 200), 30))), _ => { }), Popup(Question, _ => { }),
        new SendPopup("a", true, ["one", "two"], (_, _) => { }), new ReaderPopup("a", "missing.jsonl"), new EditPopup(Session(), _ => null), Searched([], []),
    ];

    private static SessionRecord Session() => new() { Name = "a", Cwd = "C:\\", About = "old", Issue = "https://example.com/1" };

    [Fact]
    public void Edit_SavesOnlyWhatChanged()
    {
        SessionChanges? saved = null;
        var popup = new EditPopup(Session(), c => { saved = c; return null; });
        Press(popup, Key.Tab, "er", Key.Enter);
        Assert.True(popup.Closed);
        Assert.Equal(new SessionChanges(About: "older"), saved);

        saved = null;
        popup = new EditPopup(Session(), c => { saved = c; return null; });
        Press(popup, Key.Enter);
        Assert.True(popup.Closed);
        Assert.Null(saved);
    }

    [Fact]
    public void Edit_StaysOpenIfItCantBeSaved()
    {
        var popup = new EditPopup(Session(), _ => "That name's taken");
        Press(popup, "b", Key.Enter);
        Assert.False(popup.Closed);
        Press(popup, Key.Escape);
        Assert.True(popup.Closed);
    }

    private static readonly List<Found> Results = [.. Enumerable.Range(1, 30).Select(n => new Found($"id{n}", "p", DateTime.Now, $"title {n}", "C:\\src", n % 2 == 0, "said"))];

    private static SearchPopup Searched(List<string> searches, List<string> opened)
    {
        var popup = new SearchPopup((text, _) => { searches.Add(text); return Results; }, f => f.Title!, f => opened.Add(f.SessionId));
        Press(popup, "word", Key.Enter);
        // It's done in the background, and picked up when it's next drawn.
        SpinWait.SpinUntil(() =>
        {
            List<Hit> hits = [];
            popup.Draw(new Canvas(100, 30, Theme.Back), new DashboardState(), hits);
            return hits.Count > 3;
        }, 5000);
        return popup;
    }

    [Fact]
    public void Search_EnterSearchesThenOpens()
    {
        List<string> searches = [], opened = [];
        var popup = Searched(searches, opened);
        Press(popup, Key.Down, Key.Down, Key.Enter);
        Assert.True(popup.Closed);
        Assert.Equal("word", Assert.Single(searches));
        Assert.Equal("id3", Assert.Single(opened));

        popup = Searched(searches, opened);
        Press(popup, "s", Key.Enter);
        Assert.False(popup.Closed);
        SpinWait.SpinUntil(() => searches.Count == 3, 5000);
        Assert.Equal("words", searches[^1]);
        Assert.Single(opened);
    }

    private static AnswerPopup Popup(Ask ask, Action<string> answered) => new("s", ask, answered) { Name = "a" };

    private static void Press(Popup popup, params object[] keys)
    {
        foreach (var key in keys)
        {
            popup.Draw(new Canvas(100, 20, Theme.Back), new DashboardState(), []);
            if (key is string text)
                foreach (var c in text)
                    popup.Handle(new KeyInput(Key.None, c));
            else
                popup.Handle(new KeyInput((Key)key));
        }
    }

    private static JsonElement Decision(string? answer) => JsonDocument.Parse(answer!).RootElement.GetProperty("hookSpecificOutput").GetProperty("decision");

    [Fact]
    public void Approve_NeedsEnterAndAllOfItShown()
    {
        string? answer = null;
        var short_ = Popup(Bash("ls"), a => answer = a);
        Press(short_, "y"); // what opened it, held down too long
        Assert.Null(answer);
        Press(short_, Key.Enter);
        Assert.Equal("allow", Decision(answer).GetProperty("behavior").GetString());
        Assert.True(short_.Closed);

        answer = null;
        var long_ = Popup(Bash(string.Join('\n', Enumerable.Range(1, 40).Select(n => $"step {n}"))), a => answer = a);
        Press(long_, Key.Enter);
        Assert.Null(answer);
        Press(long_, Key.PageDown, Key.PageDown, Key.Enter);
        Assert.NotNull(answer);
    }

    [Fact]
    public void No_CanSayWhatToDoInstead()
    {
        string? answer = null;
        Press(Popup(Bash("grep x"), a => answer = a), "n", "use rg", Key.Enter);
        Assert.Equal("use rg", Decision(answer).GetProperty("message").GetString());
        Press(Popup(Bash("grep x"), a => answer = a), "n", Key.Enter);
        Assert.True(Decision(answer).GetProperty("interrupt").GetBoolean());

        answer = null;
        var popup = Popup(Bash("grep x"), a => answer = a);
        Press(popup, "n", "never mind", Key.Escape);
        Assert.False(popup.Closed);
        Press(popup, Key.Escape);
        Assert.True(popup.Closed);
        Assert.Null(answer);
    }

    [Fact]
    public void Questions_AreAnsweredInTurn()
    {
        string? answer = null;
        Press(Popup(Question, a => answer = a), Key.Down, Key.Enter, "1", "3", Key.Enter);
        var answers = Decision(answer).GetProperty("updatedInput").GetProperty("answers");
        Assert.Equal(("Coffee", "Milk, Biscuit"), (answers.GetProperty("Tea or coffee?").GetString(), answers.GetProperty("Extras?").GetString()));

        Press(Popup(Question, a => answer = a), Key.Down, Key.Down, Key.Enter, "Water", Key.Enter, Key.Enter);
        answers = Decision(answer).GetProperty("updatedInput").GetProperty("answers");
        Assert.Equal(("Water", "Milk"), (answers.GetProperty("Tea or coffee?").GetString(), answers.GetProperty("Extras?").GetString()));
    }

    [Fact]
    public void Send_KeepsLinesAndCanGoNow()
    {
        (string, bool)? sent = null;
        var popup = new SendPopup("a", true, [], (text, now) => sent = (text, now));
        Press(popup, Key.Enter);
        Assert.False(popup.Closed);
        foreach (var key in new InputParser().Parse("\e[200~one\r\ntwo\e[201~\t\r"))
            popup.Handle((KeyInput)key);
        Assert.Equal(("one\ntwo", true), sent);
    }

    [Fact]
    public void Paste_DoesntPressKeys()
    {
        var parser = new InputParser();
        Assert.All(parser.Parse("\e[200~dy\rq"), k => Assert.True(((KeyInput)k).Pasted));
        Assert.Equal([new KeyInput(Key.None, 'x', true)], parser.Parse("x\e[201~"));
        Assert.Equal([new KeyInput(Key.Enter)], parser.Parse("\r"));
    }

    [Fact]
    public void Conversation_IsWhatWasSaid()
    {
        var path = Path.Combine(AppPaths.Root, $"{Guid.NewGuid()}.jsonl");
        File.WriteAllLines(path,
        [
            """{"type":"user","message":{"role":"user","content":"fix it"}}""",
            """{"type":"assistant","message":{"content":[{"type":"text","text":"Looking."},{"type":"tool_use","name":"Bash","input":{}}]}}""",
            """{"type":"user","message":{"content":[{"type":"tool_result","content":"output"}]}}""",
            """{"type":"user","isMeta":true,"message":{"content":"added by Claude Code"}}""",
            """{"type":"user","message":{"content":"<task-notification>done</task-notification>"}}""",
            """{"type":"assistant","message":{"content":[{"type":"text","text":"Fixed."}]}}""",
            """{"type":"assistant","isSidechain":true,"message":{"content":[{"type":"text","text":"a subagent"}]}}""",
            """{"type":"user","message":{"content":[{"type":"text","text":"thanks"}]}}""",
            """{"type":"assist""",
        ]);
        Assert.Equal([new(true, "fix it"), new(false, "Looking.\n\nFixed."), new(true, "thanks")], SessionDetails.Conversation(path));
    }

    [Fact]
    public void WrapLine_KeepsIndents()
    {
        Assert.Equal(["    one two", "    three"], Canvas.WrapLine("    one two three", 12));
        Assert.Equal(["a  b"], Canvas.WrapLine("a  b", 12));
        Assert.Equal(["abcde", "fgh"], Canvas.WrapLine("abcdefgh", 5));
    }

    [Fact]
    public void Next_IsTheOneThatsWaitedLongest()
    {
        SessionRow Row(string name, string status, int minutes, bool alive = true) =>
            new(1, new SessionRecord { Name = name, Cwd = "C:\\", StatusAt = DateTimeOffset.Now.AddMinutes(-minutes) }, status, alive);
        Assert.Equal("b", SessionListing.Next([Row("a", "attention", 1), Row("b", "asking", 9), Row("c", "waiting", 99), Row("d", "failed", 99, alive: false)])!.Session.Name);
        Assert.Null(SessionListing.Next([Row("c", "waiting", 99)]));
    }
}
