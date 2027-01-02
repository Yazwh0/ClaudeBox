using System.Text.Json;
using Claudebox.Launch;
using Claudebox.Live;

namespace Claudebox.Tests;

public sealed class TalkTests
{
    private const string Questions = """
        {"questions":[
          {"question":"Tea or coffee?","header":"Drink","multiSelect":false,"options":[{"label":"Tea","description":"Leaves"},{"label":"Coffee"}]},
          {"question":"Extras?","multiSelect":true,"options":[{"label":"Milk"},{"label":"Sugar"},{"label":"Biscuit"}]}]}
        """;

    private static Ask Make(string tool, string input, string? agent = null) =>
        new(Guid.NewGuid().ToString("N")[..8], tool, JsonDocument.Parse(input).RootElement, DateTimeOffset.Now, Environment.ProcessId, agent);

    private static JsonElement Decision(string answer) =>
        JsonDocument.Parse(answer).RootElement.GetProperty("hookSpecificOutput").GetProperty("decision");

    [Fact]
    public void Lines_ShowAllOfWhatsAsked()
    {
        Assert.Equal(["rm a", "rm b", "", "Tidy up"], Make("Bash", """{"command":"rm a\nrm b","description":"Tidy up"}""").Lines());
        Assert.Equal(["a.cs", "- old", "+ new", "+ line"], Make("Edit", """{"file_path":"a.cs","old_string":"old","new_string":"new\r\nline"}""").Lines());
        Assert.Equal(["url: http://x", "deep: {\"a\":1}"], Make("mcp__thing", """{"url":"http://x","deep":{"a":1}}""").Lines());
        Assert.Equal("Bash: rm a", Make("Bash", """{"command":"rm a\nrm b"}""").Summary);
        Assert.Equal("Tea or coffee?", Make("AskUserQuestion", Questions).Summary);
    }

    [Fact]
    public void Answers_AreAsClaudeTakesThem()
    {
        var bash = Make("Bash", """{"command":"ls"}""");
        Assert.Equal("""{"behavior":"allow"}""", Decision(bash.Allow()).GetRawText());
        Assert.True(Decision(bash.Deny(null)).GetProperty("interrupt").GetBoolean());
        var instead = Decision(bash.Deny("Use rg"));
        Assert.Equal("Use rg", instead.GetProperty("message").GetString());
        Assert.False(instead.TryGetProperty("interrupt", out _));

        var input = Decision(Make("AskUserQuestion", Questions).Reply(["Coffee", "Milk, Sugar"])).GetProperty("updatedInput");
        Assert.Equal(2, input.GetProperty("questions").GetArrayLength());
        Assert.Equal("Coffee", input.GetProperty("answers").GetProperty("Tea or coffee?").GetString());
        Assert.Equal("the plan", Decision(Make("ExitPlanMode", """{"plan":"the plan"}""").Allow()).GetProperty("updatedInput").GetProperty("plan").GetString());
    }

    [Theory]
    [InlineData(0, "2", "Coffee")]
    [InlineData(0, "tea", "Tea")]
    [InlineData(0, "Water, please", "Water, please")]
    [InlineData(0, "3", null)]
    [InlineData(0, "1,2", null)]
    [InlineData(0, " ", null)]
    [InlineData(1, "1, 3", "Milk, Biscuit")]
    public void Choose_TakesNumbersOrYourOwnWords(int question, string typed, string? expected)
    {
        Assert.Equal(expected, Ask.Choose(Make("AskUserQuestion", Questions).Questions[question], typed));
    }

    [Fact]
    public async Task Hold_GetsTheAnswerForThatPromptOnly()
    {
        var session = Guid.NewGuid().ToString("N");
        var (one, two) = (Make("Bash", """{"command":"one"}"""), Make("Bash", """{"command":"two"}"""));
        var waiting = new ClaudeStatus("waiting", "permission prompt", DateTimeOffset.Now);
        var first = Task.Run(() => Asks.Hold(session, one, () => waiting, () => true));
        var second = Task.Run(() => Asks.Hold(session, two, () => waiting, () => true));
        while (Asks.Pending(session).Count < 2)
            await Task.Delay(20);

        Assert.True(await Task.Run(() => Asks.Answer(session, two, "yes to two")));
        Assert.Equal("yes to two", await second);
        Assert.False(first.IsCompleted);
        Assert.Equal(one.Id, Assert.Single(Asks.Pending(session)).Id);
        Assert.False(Asks.Answer(session, two, "again"));

        // As when a hook sees that the tool has been run.
        Asks.Forget(session, a => JsonElement.DeepEquals(a.Input, one.Input));
        Assert.Null(await first);
    }

    [Fact]
    public async Task Hold_GivesUpOnceYouveAnsweredInTheTabOrClaudeHasGone()
    {
        var session = Guid.NewGuid().ToString("N");
        var status = "waiting";
        // It has to have seen Claude waiting first, and can be slow to start with other tests running.
        var seen = new TaskCompletionSource();
        var held = Task.Run(() => Asks.Hold(session, Make("Bash", "{}"), () =>
        {
            var now = new ClaudeStatus(status, null, DateTimeOffset.Now);
            seen.TrySetResult();
            return now;
        }, () => true));
        await seen.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.False(held.IsCompleted);
        status = "busy";
        Assert.Null(await held.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Empty(Asks.Pending(session));
        Assert.Null(await Task.Run(() => Asks.Hold(session, Make("Bash", "{}"), () => null, () => false)).WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Prompts_KeepTheirOrderAndOnlyText()
    {
        var session = Guid.NewGuid().ToString("N");
        Prompts.Add(session, "first\r\nline two\e[201~\x03", now: false);
        Prompts.Add(session, "second", now: true);
        Assert.Equal([("first\nline two[201~", false), ("second", true)], Prompts.List(session).Select(p => (p.Text, p.Now)));
        Assert.Equal(2, Prompts.Clear(session));
        Assert.Empty(Prompts.List(session));
    }

    private static readonly string Line = new('─', 40);

    [Fact]
    public void Box_KnowsADraftFromASuggestion()
    {
        string[] Screen(params string[] box) => ["❯ something sent before", "● a reply", Line, .. box, Line, "  status line"];
        Assert.True(PromptBox.Parse(Screen("❯\u00a0"), 2, 3)!.Value.IsFree);
        Assert.True(PromptBox.Parse(Screen("❯\u00a0Try \"fix the tests\""), 2, 3)!.Value.IsFree);
        Assert.False(PromptBox.Parse(Screen("❯\u00a0half a thought"), 16, 3)!.Value.IsFree);
        Assert.False(PromptBox.Parse(Screen("❯\u00a0half a", "  thought"), 9, 4)!.Value.IsFree);
        Assert.Null(PromptBox.Parse(["❯ sent", Line, " Bash command", " ❯ 1. Yes", "   2. No"], 0, 0));
        Assert.Null(PromptBox.Parse([Line, "❯ cut off"], 2, 1));
    }

    [Theory]
    [InlineData("run the\n  tests", "run the\ntests", true)]
    [InlineData("tests", "run the\ntests", true)] // scrolled
    [InlineData("[Pasted text #1 +20 lines]", "anything", true)]
    [InlineData("run the tests half a thought", "run the tests", false)]
    [InlineData("[Pasted text #1 +20 lines] and more", "anything", false)]
    [InlineData("", "run the tests", false)]
    public void Box_IsOnlySentWithJustThePromptInIt(string box, string prompt, bool expected)
    {
        Assert.Equal(expected, PromptBox.Has(new PromptBox.Contents(box, false), prompt));
    }
}
