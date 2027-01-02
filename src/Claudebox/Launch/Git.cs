using System.Text.Json;

namespace Claudebox.Launch;

/// <summary>How a folder's checkout stands: files changed and not committed, and commits not pushed or not pulled.</summary>
internal sealed record GitState(string? Branch, int Changes, int Ahead, int Behind)
{
    /// <summary>For lists: "main *3 ↑1".</summary>
    public string Marks => (Changes > 0 ? $" *{Changes}" : "") + (Ahead > 0 ? $" ↑{Ahead}" : "") + (Behind > 0 ? $" ↓{Behind}" : "");

    public string Sentence => string.Join(", ", new[]
    {
        Branch ?? "no branch",
        Changes == 0 ? "nothing uncommitted" : $"{Changes} uncommitted",
        Ahead == 0 ? "" : $"{Ahead} to push",
        Behind == 0 ? "" : $"{Behind} to pull",
    }.Where(p => p.Length > 0));
}

internal enum Checks { None, Running, Passed, Failed }

internal sealed record PullRequest(int Number, string Title, string Url, string State, Checks Checks)
{
    public bool IsOpen => State == "OPEN";

    /// <summary>For lists: "#12 passed".</summary>
    public string Short => $"#{Number}" + (IsOpen ? Checks switch
    {
        Checks.Running => " running",
        Checks.Passed => " passed",
        Checks.Failed => " failed",
        _ => "",
    } : $" {State.ToLowerInvariant()}");

    public string Sentence => $"#{Number} {Title} ({(IsOpen ? Checks switch
    {
        Checks.Running => "checks running",
        Checks.Passed => "checks passed",
        Checks.Failed => "checks failed",
        _ => "open",
    } : State.ToLowerInvariant())})";
}

internal static class Git
{
    /// <summary>The top of the working tree a folder is in, or null if it isn't in one.</summary>
    public static string? Root(string folder)
    {
        try
        {
            for (var dir = new DirectoryInfo(folder); dir is not null; dir = dir.Parent)
                if (Path.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // As good as not being in one.
        }
        return null;
    }

    /// <summary>Whether a folder, which might still be being typed, is in one of these working trees.</summary>
    public static bool IsIn(string folder, IReadOnlySet<string> roots) =>
        Path.IsPathFullyQualified(folder) && Root(folder) is { } root && roots.Contains(Path.TrimEndingDirectorySeparator(root));

    public static GitState? State(string folder) =>
        // Without taking the index's lock, which could make something Claude is doing fail.
        Programs.Read("git", folder, TimeSpan.FromSeconds(20), "--no-optional-locks", "status", "--porcelain=v2", "--branch") is { } output ? Parse(output) : null;

    internal static GitState Parse(string status)
    {
        string? branch = null;
        var (changes, ahead, behind) = (0, 0, 0);
        foreach (var line in status.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("# branch.head "))
                branch = line["# branch.head ".Length..] is var name && name != "(detached)" ? name : null;
            else if (line.StartsWith("# branch.ab ") && line.Split(' ') is [_, _, var a, var b])
                (ahead, behind) = (int.TryParse(a, out var x) ? x : 0, int.TryParse(b, out var y) ? -y : 0);
            else if (line[0] != '#')
                changes++;
        }
        return new GitState(branch, changes, ahead, behind);
    }

    /// <summary>The branch's pull request, from GitHub's own gh, if that's installed and signed in.</summary>
    public static PullRequest? PullRequest(string folder) =>
        Programs.Read("gh", folder, TimeSpan.FromSeconds(20), "pr", "view", "--json", "number,title,url,state,statusCheckRollup") is { } json ? ParsePullRequest(json) : null;

    internal static PullRequest? ParsePullRequest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var checks = root.TryGetProperty("statusCheckRollup", out var rollup) && rollup.ValueKind == JsonValueKind.Array
                ? rollup.EnumerateArray().Select(Check).ToList() : [];
            return new PullRequest(root.GetProperty("number").GetInt32(), Text(root, "title"), Text(root, "url"), Text(root, "state"),
                checks.Contains(Checks.Failed) ? Checks.Failed : checks.Contains(Checks.Running) ? Checks.Running
                : checks.Contains(Checks.Passed) ? Checks.Passed : Checks.None);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }

        // Actions have a status and then a conclusion; other services have only a state.
        static Checks Check(JsonElement check) => (Text(check, "conclusion") is { Length: > 0 } c ? c : Text(check, "state") is { Length: > 0 } s ? s : Text(check, "status")) switch
        {
            "SUCCESS" => Checks.Passed,
            "FAILURE" or "ERROR" or "TIMED_OUT" or "CANCELLED" or "ACTION_REQUIRED" or "STARTUP_FAILURE" => Checks.Failed,
            "NEUTRAL" or "SKIPPED" or "STALE" => Checks.None,
            _ => Checks.Running,
        };

        static string Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
    }
}
