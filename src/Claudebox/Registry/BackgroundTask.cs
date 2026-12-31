namespace Claudebox.Registry;

/// <summary>Something Claude has left running: a command, a subagent, a monitor and so on.</summary>
internal sealed class BackgroundTask
{
    public const string Subagent = "subagent", Shell = "shell";

    public required string Id { get; set; }
    /// <summary>Claude's name for the kind of task.</summary>
    public required string Type { get; set; }
    public string? Description { get; set; }

    public static BackgroundTask Create(string id, string type, string? description)
    {
        description = description?.ReplaceLineEndings(" ").Trim();
        return new() { Id = id, Type = type, Description = description is { Length: > 100 } ? description[..99] + "…" : description };
    }

    /// <summary>For lists: "2 agents, 1 command", or empty if there's nothing.</summary>
    public static string Summary(SessionRecord record)
    {
        // A session opened with an older cb only has the number of subagents.
        if (record.Background.Count == 0)
            return record.Subagents > 0 ? Count(Subagent, record.Subagents) : "";
        return string.Join(", ", record.Background.GroupBy(t => t.Type).OrderBy(g => g.Key != Subagent).Select(g => Count(g.Key, g.Count())));
    }

    /// <summary>What each one is: "Run the tests (command)".</summary>
    public override string ToString() => string.IsNullOrEmpty(Description) ? Noun(Type) : $"{Description} ({Noun(Type)})";

    private static string Count(string type, int count) => $"{count} {Noun(type)}{(count == 1 ? "" : "s")}";

    private static string Noun(string type) => type switch
    {
        Subagent => "agent",
        Shell => "command",
        _ => type,
    };
}
