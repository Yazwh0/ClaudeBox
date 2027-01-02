using Claudebox.Dashboard;
using Claudebox.Launch;
using Claudebox.Registry;
using Claudebox.Terminal;

namespace Claudebox.Tests;

public sealed class DashboardTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "claudebox-tests", Guid.NewGuid().ToString("N"));

    private static SessionRow Row(int number, string name, string status = SessionStatus.Waiting, bool alive = true) =>
        new(number, new SessionRecord { Name = name, Cwd = @"C:\src\app", Work = "hotfix", Colour = "red" }, status, alive);

    private static DashboardState State(params SessionRow[] rows)
    {
        var state = new DashboardState();
        state.SetRows(rows);
        return state;
    }

    private static string Line(Canvas canvas, int y) =>
        string.Concat(Enumerable.Range(0, canvas.Width).Select(x => canvas[x, y].Char));

    [Theory]
    [InlineData("\e[A", Key.Up)]
    [InlineData("\eOB", Key.Down)]
    [InlineData("\e[1;2C", Key.Right)]
    [InlineData("\e[3~", Key.Delete)]
    [InlineData("\e[Z", Key.BackTab)]
    [InlineData("\e", Key.Escape)]
    [InlineData("\r", Key.Enter)]
    [InlineData("\x7f", Key.Backspace)]
    [InlineData("\x03", Key.CtrlC)]
    public void Input_ReadsKeys(string text, object key)
    {
        Assert.Equal([new KeyInput((Key)key)], new InputParser().Parse(text));
    }

    [Theory]
    [InlineData("\e[<35;10;5M", MouseAction.Move)]
    [InlineData("\e[<0;10;5M", MouseAction.Press)]
    [InlineData("\e[<32;10;5M", MouseAction.Drag)]
    [InlineData("\e[<0;10;5m", MouseAction.Release)]
    [InlineData("\e[<64;10;5M", MouseAction.WheelUp)]
    [InlineData("\e[<65;10;5M", MouseAction.WheelDown)]
    public void Input_ReadsMouse(string text, object action)
    {
        Assert.Equal([new MouseInput((MouseAction)action, 9, 4)], new InputParser().Parse(text));
    }

    [Theory]
    [InlineData("\e[<2;10;5m")]
    [InlineData("\e[<2;10;5M")] // right button
    [InlineData("\e[<0;10M")]
    public void Input_IgnoresOtherMouseCodes(string text)
    {
        Assert.Empty(new InputParser().Parse(text));
    }

    [Fact]
    public void Input_JoinsACodeSplitBetweenReads()
    {
        var parser = new InputParser();
        Assert.Equal([new KeyInput(Key.None, 'a')], parser.Parse("a\e[<35;1"));
        Assert.Equal([new MouseInput(MouseAction.Move, 9, 4), new KeyInput(Key.None, 'b')], parser.Parse("0;5Mb"));
    }

    [Fact]
    public void Canvas_OnlySendsWhatChanged()
    {
        var before = new Canvas(10, 2, Theme.Back);
        var after = new Canvas(10, 2, Theme.Back);
        Assert.Equal("", after.Changes(before));

        after.Text(3, 1, "hi", Theme.Text);
        var changes = after.Changes(before);
        Assert.StartsWith("\e[2;4H", changes);
        Assert.EndsWith("hi", changes);
        Assert.Contains("\e[1;1H", after.Changes(new Canvas(11, 2, Theme.Back)));
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a\tb\nc", "a b c")]
    [InlineData("ok 👍 日本", "ok · ··")]
    [InlineData("cafe\u0301", "cafe")]
    public void Clean_KeepsOneCharacterToACell(string text, string expected)
    {
        Assert.Equal(expected, Canvas.Clean(text));
    }

    [Fact]
    public void Wrap_SplitsBetweenWords()
    {
        Assert.Equal(["one two", "three"], Canvas.Wrap("one  two three", 8, 3));
        Assert.Equal(["one two", "three f…"], Canvas.Wrap("one two three four five", 8, 2));
        Assert.Equal(["abcde", "fgh"], Canvas.Wrap("abcdefgh", 5, 2));
        Assert.Empty(Canvas.Wrap(" ", 5, 2));
    }

    [Fact]
    public void Rows_RunningFirst_KeepTheirNumbersAndSelection()
    {
        var (a, b, c) = (Row(1, "a", SessionStatus.Exited, alive: false), Row(2, "b"), Row(3, "c"));
        var state = State(a, b, c);
        Assert.Equal([2, 3, 1], state.Rows.Select(r => r.Number));
        Assert.Equal("b", state.Selected!.Session.Name);

        state.Select(c.Session.Id);
        state.SetRows([a, b, c]);
        Assert.Equal("c", state.Selected!.Session.Name);

        state.SetRows([a, b]);
        Assert.Equal("a", state.Selected!.Session.Name); // now in the row c was on
        state.Move(5);
        Assert.Equal("a", state.Selected!.Session.Name);
        state.Move(-5);
        Assert.Equal("b", state.Selected!.Session.Name);
    }

    [Fact]
    public void Draw_EachRowOpensItsSession()
    {
        var rows = new[] { Row(1, "Login bug"), Row(2, "Spike", SessionStatus.Exited, alive: false), Row(3, "API") };
        var canvas = new Canvas(120, 40, Theme.Back);
        var hits = DashboardView.Draw(canvas, State(rows));

        foreach (var row in rows)
        {
            var hit = Assert.Single(hits, h => h.Target == new Target(Act.Open, row.Session.Id));
            Assert.Contains(row.Session.Name, Line(canvas, hit.Y));
            Assert.Contains(row.Status, Line(canvas, hit.Y));
        }
    }

    [Fact]
    public void Draw_ScrollsToTheSelection()
    {
        var rows = Enumerable.Range(1, 50).Select(n => Row(n, $"session {n}")).ToArray();
        var state = State(rows);
        state.Move(49);
        var hits = DashboardView.Draw(new Canvas(100, 20, Theme.Back), state);
        Assert.Contains(hits, h => h.Target.Id == rows[49].Session.Id && h.Target.Index == 0);
        Assert.DoesNotContain(hits, h => h.Target.Id == rows[0].Session.Id);
    }

    [Fact]
    public void Draw_NewSessionBox_CoversTheRest()
    {
        var state = State(Row(1, "a"));
        state.Form = new NewSessionForm("Claude 2", @"C:\src", ["general", "hotfix"], "HOTFIX", [@"C:\src\app"]);
        Assert.Equal("hotfix", state.Form.Work);
        var hits = DashboardView.Draw(new Canvas(120, 40, Theme.Back), state);
        Assert.DoesNotContain(hits, h => h.Target.Act is Act.Open or Act.Quit);
        Assert.Contains(hits, h => h.Target.Act == Act.FormStart);
        Assert.Equal(2, hits.Count(h => h.Target.Act == Act.FormWork));
    }

    /// <summary>Whatever the size, nothing throws and nothing off the screen can be clicked.</summary>
    [Fact]
    public void Draw_FitsAnySize()
    {
        for (var width = 1; width < 160; width += 7)
        {
            for (var height = 1; height < 50; height += 3)
            {
                foreach (var state in new[] { State(), State([.. Enumerable.Range(1, 9).Select(n => Row(n, new string('x', n * 6), alive: n < 5))]) })
                {
                    state.LastPrompt = new string('p', 500);
                    state.LastReply = string.Join(' ', Enumerable.Repeat("word", 300));
                    foreach (var form in new[] { null, new NewSessionForm(new string('n', 90), @"C:\", ["one", "two"], null, [@"C:\"]) })
                    {
                        state.Form = form;
                        var hits = DashboardView.Draw(new Canvas(width, height, Theme.Back), state);
                        Assert.All(hits, h => Assert.True(h.X >= 0 && h.X + h.Width <= width));
                    }
                    foreach (var popup in PopupTests.Every())
                    {
                        state.Popup = popup;
                        var hits = DashboardView.Draw(new Canvas(width, height, Theme.Back), state);
                        Assert.All(hits, h => Assert.True(h.X >= 0 && h.X + h.Width <= width && h.Y < height));
                    }
                    state.Popup = null;
                }
            }
        }
    }

    [Fact]
    public void Draw_DetailsHaveTheDescriptionAndIssue()
    {
        var row = Row(1, "Login");
        (row.Session.About, row.Session.Issue) = ("token refresh", "https://github.com/a/b/issues/12");
        var state = State(row);
        var canvas = new Canvas(120, 40, Theme.Back);
        var hits = DashboardView.Draw(canvas, state);

        var lines = Enumerable.Range(0, 40).Select(y => string.Concat(Enumerable.Range(0, 120).Select(x => canvas[x, y].Char))).ToList();
        Assert.Contains(lines, l => l.Contains(" Login: token refresh "));
        var link = hits.Single(h => h.Target.Act == Act.OpenIssue && h.Target.Id is not null);
        Assert.Equal("a/b#12", lines[link.Y].Substring(link.X, link.Width));
        Assert.Contains("token refresh", lines[link.Y]);
        var inDetails = hits.Single(h => h.Target is { Act: Act.OpenIssue, Id: null, Index: not DashboardView.ButtonIndex });
        Assert.Equal("a/b#12", lines[inDetails.Y].Substring(inDetails.X, inDetails.Width));
        Assert.Contains(hits, h => h.Target.Act == Act.Edit);
    }

    [Fact]
    public void Form_NameStartsEmptyAndFallsBackToTheDefault()
    {
        var form = new NewSessionForm("Claude 2", @"C:\src", ["general"], null, []);
        Assert.Equal(("", "Claude 2"), (form.Name.Text, form.ChosenName));

        form.Handle(new KeyInput(Key.None, ' '));
        Assert.Equal("Claude 2", form.ChosenName);
        form.Handle(new KeyInput(Key.None, 'x'));
        Assert.Equal("x", form.ChosenName);
    }

    [Fact]
    public void Form_GetsItsOwnCopyOfARepositoryInUseUntilYouChoose()
    {
        var form = new NewSessionForm("a", "used", [], null, [], f => f == "used");
        Assert.True(form.Worktree);
        form.Folder.Set("free");
        Assert.False(form.Worktree);

        form.Folder.Set("used");
        form.Worktree = false;
        Assert.False(form.Worktree);
        form.Worktree = true;
        form.Folder.Set("free");
        Assert.True(form.Worktree);
    }

    [Fact]
    public void Git_IsIn_OnlyTheSameWorkingTree()
    {
        var repo = Path.Combine(_dir, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        Directory.CreateDirectory(Path.Combine(repo, "sub", "other", ".git"));
        HashSet<string> roots = new([repo], StringComparer.OrdinalIgnoreCase);

        Assert.True(Git.IsIn(repo + Path.DirectorySeparatorChar, roots));
        Assert.True(Git.IsIn(Path.Combine(repo, "sub"), roots));
        Assert.False(Git.IsIn(Path.Combine(repo, "sub", "other"), roots));
        Assert.False(Git.IsIn(_dir, roots));
        Assert.False(Git.IsIn("", roots));
        Assert.False(Git.IsIn("repo", roots));
    }

    [Fact]
    public void Form_TypesIntoTheChosenField()
    {
        var form = new NewSessionForm("Claude", @"C:\", ["one", "two", "three"], "one", []);
        foreach (var c in "ab")
            form.Handle(new KeyInput(Key.None, c));
        form.Handle(new KeyInput(Key.Left));
        form.Handle(new KeyInput(Key.None, 'x'));
        form.Handle(new KeyInput(Key.Delete));
        Assert.Equal("ax", form.Name.Text);

        form.Handle(new KeyInput(Key.BackTab));
        form.Handle(new KeyInput(Key.None, ' '));
        Assert.True(form.Worktree);
        form.Handle(new KeyInput(Key.BackTab));
        form.Handle(new KeyInput(Key.Left));
        Assert.Equal("three", form.Work);
        form.Handle(new KeyInput(Key.None, 'x'));
        Assert.Equal(("ax", @"C:\"), (form.Name.Text, form.Folder.Text));
    }

    [Theory]
    [InlineData("Login", true)]
    [InlineData("○ Login", true)]
    [InlineData("● Login +2", true)]
    [InlineData("✕ Login", true)]
    [InlineData("● Login bug", false)]
    [InlineData("x Login", false)]
    [InlineData("Login +more", false)]
    public void Title_MatchesItsSession(string title, bool expected)
    {
        Assert.Equal(expected, TerminalTitle.IsFor(title, "Login"));
    }

    [Fact]
    public void Tabs_PreferTheOneStillRunning()
    {
        TerminalTabs.Tab ended = new(1, 0, "✕ Login", true), open = new(1, 1, "○ Login", false);
        Assert.Equal(open, TerminalTabs.Find([ended, open], "Login"));
        Assert.Equal(ended, TerminalTabs.Find([ended], "Login"));
        Assert.Null(TerminalTabs.Find([ended, open], "Log"));
    }

    [Fact]
    public void Branch_ReadsTheRepoAboveAndWorktrees()
    {
        var repo = Directory.CreateDirectory(Path.Combine(_dir, "repo", "src")).Parent!.FullName;
        Directory.CreateDirectory(Path.Combine(repo, ".git", "worktrees", "wt"));
        File.WriteAllText(Path.Combine(repo, ".git", "HEAD"), "ref: refs/heads/feature/dash\n");
        Assert.Equal("feature/dash", SessionDetails.Branch(Path.Combine(repo, "src")));

        var worktree = Directory.CreateDirectory(Path.Combine(_dir, "wt")).FullName;
        File.WriteAllText(Path.Combine(worktree, ".git"), $"gitdir: {Path.Combine(repo, ".git", "worktrees", "wt")}\n");
        File.WriteAllText(Path.Combine(repo, ".git", "worktrees", "wt", "HEAD"), "0123456789abcdef\n");
        Assert.Equal("0123456", SessionDetails.Branch(worktree));
    }

    [Fact]
    public void LastSaid_IsTheLatestFromEach()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "t.jsonl");
        File.WriteAllLines(path,
        [
            """{"type":"last-prompt","lastPrompt":"first"}""",
            """{"type":"user"}""",
            """{"type":"last-prompt","lastPrompt":"second"}""",
            """{"type":"assistant","isSidechain":false,"message":{"content":[{"type":"text","text":"older"}]}}""",
            """{"type":"assistant","isSidechain":false,"message":{"content":[{"type":"thinking","thinking":"hm"},{"type":"text","text":"All done."}]}}""",
            """{"type":"assistant","isSidechain":true,"message":{"content":[{"type":"text","text":"from a subagent"}]}}""",
            """{"type":"assistant","isSidechain":false,"message":{"content":[{"type":"tool_use","input":{"type":"text"}}]}}""",
            """{"type":"last-prompt","lastPro""",
        ]);
        Assert.Equal(("second", "All done."), SessionDetails.LastSaid(path));
        Assert.Equal((null, null), SessionDetails.LastSaid(Path.Combine(_dir, "missing.jsonl")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }
}
