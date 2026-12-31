using System.Text.Json;
using Claudebox.Commands;
using Claudebox.Registry;

namespace Claudebox.Tests;

public sealed class BackgroundTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    private static SessionRecord Record() => new() { Name = "a", Cwd = "C:\\", Status = SessionStatus.Busy };

    private static HookInput At(int seconds, string name, string? agent = null, params BackgroundTask[]? tasks) =>
        new(name) { At = Start.AddSeconds(seconds), AgentId = agent, AgentType = agent is null ? null : "Explore", Background = tasks?.ToList() };

    private static HookInput Began(int seconds, string agent) => At(seconds, "SubagentStart", agent, null);

    private static BackgroundTask Shell(string id) => BackgroundTask.Create(id, "shell", "Run the tests");

    private static BackgroundTask Agent(string id) => BackgroundTask.Create(id, "subagent", "Check the docs");

    private static void Apply(SessionRecord record, params HookInput[] inputs)
    {
        foreach (var input in inputs)
            HookCommand.Apply(record, input);
    }

    [Fact]
    public void Stop_ListsWhatsRunning()
    {
        var record = Record();
        Apply(record, At(1, "Stop", null, Shell("s1"), Agent("a1"), Agent("a2")));
        Assert.Equal("2 agents, 1 command", BackgroundTask.Summary(record));
        Assert.Equal(2, record.Subagents);

        Apply(record, At(2, "Stop", null, []));
        Assert.Equal("", BackgroundTask.Summary(record));
        Assert.Equal(0, record.Subagents);
    }

    [Fact]
    public void SubagentStop_LeavesOutTheOneStopping()
    {
        var record = Record();
        Apply(record, Began(1, "a1"), Began(2, "a2"));
        Assert.Equal("2 agents", BackgroundTask.Summary(record));
        Apply(record, At(3, "SubagentStop", "a1", Agent("a1"), Agent("a2"), Shell("s1")));
        Assert.Equal("1 agent, 1 command", BackgroundTask.Summary(record));
    }

    [Fact]
    public void Hooks_FinishingLateDontBringThingsBack()
    {
        var record = Record();
        Apply(record, At(5, "Stop", null, []), Began(2, "a1"), At(3, "SubagentStop", "a2", Agent("a1"), Agent("a2")));
        Assert.Empty(record.Background);
        Assert.Equal(0, record.Subagents);
    }

    [Fact]
    public void Started_ShowsStraightAway()
    {
        var record = Record();
        var input = new HookInput("PostToolUse") { At = Start, Started = Shell("s1") };
        Apply(record, input, input);
        Assert.Equal("1 command", BackgroundTask.Summary(record));
        Apply(record, new HookInput("PostToolUse") { At = Start.AddSeconds(1) });
        Assert.Single(record.Background);
    }

    [Theory]
    [InlineData("SessionStart", "resume", 0)]
    [InlineData("SessionStart", "compact", 1)]
    [InlineData("SessionEnd", null, 0)]
    public void Starting_ClearsExceptAfterCompacting(string name, string? source, int expected)
    {
        var record = Record();
        Apply(record, At(1, "Stop", null, Agent("a1")), new HookInput(name) { At = Start.AddSeconds(2), Source = source });
        Assert.Equal(expected, record.Background.Count);
        Assert.Equal(expected, record.Subagents);
    }

    /// <summary>As Claude 2.1.358 sends them.</summary>
    [Fact]
    public void Payloads_AreRead()
    {
        using var stop = JsonDocument.Parse("""
            {"hook_event_name":"Stop","background_tasks":[
              {"id":"b1","type":"shell","status":"running","description":"Test sleeper","command":"sleep 15"},
              {"id":"a1","type":"subagent","status":"running","description":"","agent_type":"Explore"}]}
            """);
        Assert.Equal(["Test sleeper (command)", "agent"], HookCommand.BackgroundTasks(stop.RootElement)!.Select(t => t.ToString()));
        Assert.Null(HookCommand.StartedTask(stop.RootElement));

        using var tool = JsonDocument.Parse("""
            {"tool_input":{"command":"sleep 15","run_in_background":true},"tool_response":{"stdout":"","backgroundTaskId":"b2"}}
            """);
        Assert.Null(HookCommand.BackgroundTasks(tool.RootElement));
        Assert.Equal(("b2", "sleep 15 (command)"), HookCommand.StartedTask(tool.RootElement) is { } t ? (t.Id, t.ToString()) : default);

        using var text = JsonDocument.Parse("""{"tool_response":"just text"}""");
        Assert.Null(HookCommand.StartedTask(text.RootElement));
    }
}
