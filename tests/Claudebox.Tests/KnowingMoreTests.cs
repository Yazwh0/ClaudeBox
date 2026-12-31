using System.Text.Json;
using Claudebox.Commands;
using Claudebox.Dashboard;
using Claudebox.Launch;
using Claudebox.Live;
using Claudebox.Registry;

namespace Claudebox.Tests;

public sealed class KnowingMoreTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_000_000);
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "claudebox-tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, params string[] lines)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, lines);
        return path;
    }

    [Fact]
    public void GitState_CountsWhatsChanged()
    {
        var state = Git.Parse("""
            # branch.oid ca5299c
            # branch.head feature/x
            # branch.upstream origin/feature/x
            # branch.ab +2 -1
            1 .M N... 100644 100644 100644 a b src/a.cs
            ? new.txt
            """);
        Assert.Equal(new GitState("feature/x", 2, 2, 1), state);
        Assert.Equal(" *2 ↑2 ↓1", state.Marks);
        Assert.Equal("feature/x, 2 uncommitted, 2 to push, 1 to pull", state.Sentence);
        Assert.Equal("no branch, nothing uncommitted", Git.Parse("# branch.head (detached)\n").Sentence);
    }

    [Theory]
    [InlineData("""{"status":"COMPLETED","conclusion":"SUCCESS"},{"status":"COMPLETED","conclusion":"SKIPPED"}""", "#7 passed")]
    [InlineData("""{"status":"COMPLETED","conclusion":"SUCCESS"},{"status":"IN_PROGRESS","conclusion":""}""", "#7 running")]
    [InlineData("""{"status":"IN_PROGRESS","conclusion":""},{"state":"FAILURE"}""", "#7 failed")]
    [InlineData("""{"state":"PENDING"}""", "#7 running")]
    [InlineData("", "#7")]
    public void PullRequest_SumsUpItsChecks(string checks, string expected)
    {
        Assert.Equal(expected, Git.ParsePullRequest($$"""{"number":7,"title":"T","url":"u","state":"OPEN","statusCheckRollup":[{{checks}}]}""")!.Short);
        Assert.Equal("#7 merged", Git.ParsePullRequest($$"""{"number":7,"title":"T","url":"u","state":"MERGED","statusCheckRollup":[{{checks}}]}""")!.Short);
    }

    [Fact]
    public void Usage_ReadsWhatAStatusLineIsTold()
    {
        var usage = Usage.Parse("""
            {"model":{"display_name":"Haiku 5.5"},"context_window":{"context_window_size":200000,"used_percentage":43},
             "rate_limits":{"five_hour":{"used_percentage":10,"resets_at":1003600},"seven_day":{"used_percentage":33.4,"resets_at":1600000}}}
            """);
        Assert.Equal(new Usage(43, 200_000, "Haiku 5.5", new Limit(10, Now.AddHours(1)), new Limit(33.4, Now.AddSeconds(600_000))), usage);
        Assert.Equal(new Usage(null, null, null, null, null), Usage.Parse("""{"context_window":{"used_percentage":null}}"""));
    }

    [Fact]
    public void Limits_AreTheLatestAnySessionHasHeard()
    {
        static Usage Of(double used, int resetsInHours) => new(1, 1, null, new Limit(used, Now.AddHours(resetsInHours)), null);
        Assert.Equal(20, Usage.Limits([Of(10, 2), null, Of(20, 2), Of(90, 1)], Now).FiveHour!.Used);
        Assert.Null(Usage.Limits([Of(90, -1)], Now).FiveHour);
        Assert.Null(Usage.Sentence(Usage.Limits([], Now)));
    }

    [Fact]
    public void StatusLine_GoesInFrontOfYours()
    {
        var mine = Write("mine.json", """{"statusLine":{"type":"command","command":"node a.js","padding":2}}""");
        var project = Write("project.json", """{ /* first */ "statusLine":{"type":"command","command":"b"},}""");
        var none = Path.Combine(_dir, "none.json");

        var wrapped = StatusLine.Wrap(none, [none, mine], "\"cb.exe\"")!;
        Assert.Equal("\"cb.exe\" statusline | ( node a.js )", wrapped["command"]!.GetValue<string>());
        Assert.Equal(2, wrapped["padding"]!.GetValue<int>());
        Assert.Equal("cb statusline | ( b )", StatusLine.Wrap(none, [none, project, mine], "cb")!["command"]!.GetValue<string>());
        Assert.Null(StatusLine.Wrap(none, [none], "cb"));
        Assert.Null(StatusLine.Wrap(project, [project, mine], "cb"));

        using var settings = JsonDocument.Parse(HooksFile.Build(["cb.exe"], "2.1.358.0", wrapped));
        Assert.Equal("command", settings.RootElement.GetProperty("statusLine").GetProperty("type").GetString());
        Assert.True(settings.RootElement.TryGetProperty("hooks", out _));
    }

    [Theory]
    [InlineData("0.5.0", "0.4.5", true)]
    [InlineData("0.10.0", "0.9.0", true)]
    [InlineData("0.4.5", "0.4.5", false)]
    [InlineData("0.4.5", "0.1.0-dev", false)]
    public void Updates_KnowsWhatsNewer(string latest, string current, bool newer)
    {
        Assert.Equal(newer, Updates.IsNewer(latest, current));
        Assert.Equal("0.10.0", Updates.Latest("""{"versions":["0.9.0","0.10.0","0.11.0-beta"]}"""));
    }

    // Quotes written as Claude does.
    private static readonly JsonSerializerOptions LikeClaude = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Said(string type, string text) =>
        JsonSerializer.Serialize(new { type, cwd = @"C:\src", message = new { content = new[] { new { type = "text", text } } } }, LikeClaude);

    [Fact]
    public void Search_FindsWhatEitherOfYouSaid()
    {
        var old = Write("p/old.jsonl", Said("user", "fix the \"login\" bug"), Said("assistant", "The token had expired."), """{"type":"ai-title","aiTitle":"Expired tokens"}""");
        var recent = Write("p/recent.jsonl", Said("user", "tokens please"), Said("assistant", "Every login token is fine now"));
        var tool = Write("p/tool.jsonl", """{"type":"user","message":{"content":[{"type":"tool_result","content":"login token"}]}}""");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-1));
        string[] all = [old, recent, tool];

        var found = Assert.Single(ConversationSearch.Find(all, "TOKEN login"));
        Assert.Equal(("recent", @"C:\src", false, "Every login token is fine now"), (found.SessionId, found.Cwd, found.IsYou, found.Excerpt));
        Assert.True(Assert.Single(ConversationSearch.Find(all, "\"login\"")).IsYou);
        Assert.Equal(["recent", "old"], ConversationSearch.Find(all, "token").Select(f => f.SessionId));
        Assert.Equal("Expired tokens", Assert.Single(ConversationSearch.Find(all, "expired tokens")).Title);
        Assert.Empty(ConversationSearch.Find(all, " "));
        Assert.Equal("…two three four five word six", ConversationSearch.Excerpt(new string('x', 80) + " two three four five word six", "word"));
    }

    [Fact]
    public void Worktree_IsNamedAfterTheSessionAndPassedToClaude()
    {
        Directory.CreateDirectory(Path.Combine(_dir, ".git"));
        Directory.CreateDirectory(Path.Combine(_dir, ".claude", "worktrees", "login-bug"));
        Assert.Equal("api-refactor", SessionCommands.FreeWorktree(_dir, "API: refactor!", []));
        Assert.Equal("login-bug-3", SessionCommands.FreeWorktree(_dir, "Login bug", [new SessionRecord { Name = "a", Cwd = _dir, Worktree = "login-bug-2" }]));
        Assert.Equal("session", SessionCommands.FreeWorktree(_dir, "…", []));

        var record = new SessionRecord { Name = "a", Cwd = _dir, Worktree = "login-bug" };
        Assert.Contains("--worktree login-bug --name a", string.Join(' ', ClaudeLauncher.BuildArguments(record, true, "s.json")));

        Assert.Equal(_dir, record.Folder);
        var path = Path.Combine(_dir, ".claude", "worktrees", "login-bug");
        HookCommand.Apply(record, new HookInput("SessionStart") { Cwd = path });
        Assert.Equal(path, record.Folder);
        record.WorktreePath = path + "-gone";
        Assert.Equal(_dir, record.Folder);
    }

    [Fact]
    public void Sharing_IsOtherRunningSessionsInTheSameCheckout()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "a", ".git"));
        Directory.CreateDirectory(Path.Combine(_dir, "a", "src"));
        Directory.CreateDirectory(Path.Combine(_dir, "b"));
        SessionRow Row(string name, string folder, bool alive = true) => new(1, new SessionRecord { Name = name, Cwd = Path.Combine(_dir, folder) }, "waiting", alive);
        SessionRow[] rows = [Row("one", "a"), Row("two", "a/src"), Row("three", "a", alive: false), Row("four", "b"), Row("five", "b")];
        Assert.Equal(["two"], SessionListing.Sharing(rows, rows[0].Session));
        Assert.Empty(SessionListing.Sharing(rows, rows[3].Session));
    }

    [Fact]
    public void Draw_ShowsWhatsKnown()
    {
        var state = new DashboardState { Now = Now, NewVersion = "9.9.9" };
        SessionRow Row(int n) => new(n, new SessionRecord { Name = $"s{n}", Cwd = @"C:\src" }, "waiting", true);
        var row = Row(1);
        state.SetRows([row, Row(2)]);
        state.Usage[row.Session.Id] = new Usage(43, 200_000, "Haiku", new Limit(10, Now.AddHours(1)), new Limit(33, Now.AddDays(1)));
        state.Folders[@"C:\src"] = new FolderFacts("topic", new GitState("topic", 3, 1, 0), new PullRequest(12, "Do it", "u", "OPEN", Checks.Failed), ["s1", "s2"]);
        var canvas = new Canvas(150, 40, Theme.Back);
        DashboardView.Draw(canvas, state);
        var screen = string.Join('\n', Enumerable.Range(0, 40).Select(y => string.Concat(Enumerable.Range(0, 150).Select(x => canvas[x, y].Char))));
        foreach (var expected in new[] { "43%", "topic *3 ↑1", "#12 failed", "5h 10%", "week 33%", "s2 is working on the same files", "#12 Do it (checks failed)", "topic, 3 uncommitted, 1 to push", "cb 9.9.9 is out" })
            Assert.Contains(expected, screen);
    }
}
