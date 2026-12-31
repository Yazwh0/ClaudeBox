using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claudebox.Live;

/// <summary>Something Claude has stopped to ask you: to use a tool, a question, or whether a plan will do.</summary>
/// <param name="Id">Names this prompt, so an answer can't be taken for another one.</param>
/// <param name="Pid">The hook that's holding it.</param>
/// <param name="AgentId">The subagent that's asking, if it's one of those.</param>
internal sealed record Ask(string Id, string Tool, JsonElement Input, DateTimeOffset At, int Pid, string? AgentId)
{
    internal sealed record Option(string Label, string? Description);

    internal sealed record Question(string Text, string? Header, bool Multiple, IReadOnlyList<Option> Options);

    public bool IsQuestion => Tool == "AskUserQuestion" && Questions.Count > 0;

    public bool IsPlan => Tool == "ExitPlanMode";

    /// <summary>The questions, if that's what it is.</summary>
    public IReadOnlyList<Question> Questions => Tool != "AskUserQuestion" ? [] :
        [.. Items(Input, "questions").Select(q => new Question(Text(q, "question") ?? "", Text(q, "header"),
            q.TryGetProperty("multiSelect", out var many) && many.ValueKind == JsonValueKind.True,
            [.. Items(q, "options").Select(o => new Option(Text(o, "label") ?? "", Text(o, "description")))]))];

    /// <summary>One line, for lists and notifications.</summary>
    public string Summary => IsQuestion ? Questions[0].Text : IsPlan ? "Is this plan all right?" : $"{Tool}: {Lines()[0]}";

    /// <summary>All of it, as nobody should approve something they can't see.</summary>
    public IReadOnlyList<string> Lines()
    {
        List<string> lines = Tool switch
        {
            "Bash" or "PowerShell" when Text(Input, "command") is { } command => [command, .. Labelled("", "description")],
            "Edit" when Text(Input, "file_path") is { } file => [file, .. Marked("- ", "old_string"), .. Marked("+ ", "new_string")],
            "Write" when Text(Input, "file_path") is { } file => [file, .. Marked("+ ", "content")],
            "ExitPlanMode" when Text(Input, "plan") is { } plan => [plan],
            "AskUserQuestion" when Questions.Count > 0 => [.. Questions.Select(q => q.Text)],
            _ => Input.ValueKind == JsonValueKind.Object
                ? [.. Input.EnumerateObject().Select(p => $"{p.Name}: {(p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.GetRawText())}")]
                : [Input.GetRawText()],
        };
        lines = [.. lines.SelectMany(l => l.ReplaceLineEndings("\n").Split('\n'))];
        return lines.Count > 0 ? lines : ["(nothing more)"];

        IEnumerable<string> Labelled(string label, string name) => Text(Input, name) is { Length: > 0 } text ? ["", label + text] : [];

        IEnumerable<string> Marked(string mark, string name) =>
            (Text(Input, name) ?? "").ReplaceLineEndings("\n").Split('\n').Select(l => mark + l);
    }

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object) : [];

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    // What the hook prints for Claude to act on.

    public string Allow()
    {
        var decision = new JsonObject { ["behavior"] = "allow" };
        // These two need what they asked for sent back.
        if (IsPlan || Tool == "AskUserQuestion")
            decision["updatedInput"] = JsonNode.Parse(Input.GetRawText());
        return Decide(decision);
    }

    /// <summary>With something to say, Claude carries on knowing that. Without, it stops, like pressing Esc.</summary>
    public string Deny(string? message)
    {
        var decision = new JsonObject { ["behavior"] = "deny", ["message"] = message is { Length: > 0 } ? message : "The user said no." };
        if (message is not { Length: > 0 })
            decision["interrupt"] = true;
        return Decide(decision);
    }

    /// <param name="answers">An answer for each question, in order: an option's label, several with commas between, or anything else.</param>
    public string Reply(IReadOnlyList<string> answers)
    {
        var input = JsonNode.Parse(Input.GetRawText())!.AsObject();
        var given = new JsonObject();
        foreach (var (question, answer) in Questions.Zip(answers))
            given[question.Text] = answer;
        input["answers"] = given;
        return Decide(new JsonObject { ["behavior"] = "allow", ["updatedInput"] = input });
    }

    private static string Decide(JsonObject decision) => new JsonObject
    {
        ["hookSpecificOutput"] = new JsonObject { ["hookEventName"] = "PermissionRequest", ["decision"] = decision },
    }.ToJsonString();

    /// <summary>What you typed in answer to a question, with option numbers turned into what they stand for. Null if it doesn't make sense.</summary>
    public static string? Choose(Question question, string typed)
    {
        typed = typed.Trim();
        if (typed.Length == 0)
            return null;
        var parts = typed.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (!parts.All(p => int.TryParse(p, out _)))
            return question.Options.FirstOrDefault(o => o.Label.Equals(typed, StringComparison.OrdinalIgnoreCase))?.Label ?? typed;
        var chosen = parts.Select(int.Parse).Distinct().ToList();
        return chosen.All(n => n >= 1 && n <= question.Options.Count) && (question.Multiple || chosen.Count == 1)
            ? string.Join(", ", chosen.Select(n => question.Options[n - 1].Label)) : null;
    }
}
