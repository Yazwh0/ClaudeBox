using System.Text.RegularExpressions;
using Claudebox.Launch;

namespace Claudebox.Registry;

/// <summary>The issue a session is about: always kept as a web link, but it can be given as GitHub's shorthand.</summary>
internal static partial class IssueLink
{
    public const string Help = "An issue can be a link, owner/repo#12, or #12 in a folder that's from GitHub.";

    /// <summary>The link for what was typed, or null if it doesn't make sense.</summary>
    /// <param name="folder">Whose GitHub repository a number on its own is in.</param>
    public static string? Parse(string text, string folder) => Parse(text, () => Repository(folder));

    internal static string? Parse(string text, Func<string?> repository)
    {
        text = text.Trim();
        if (Shorthand().Match(text) is { Success: true } match)
            return (match.Groups["repo"] is { Success: true } repo ? repo.Value : repository()) is { } name
                ? $"https://github.com/{name}/issues/{match.Groups["number"].Value}" : null;
        return IsLink(text) ? new Uri(text).AbsoluteUri : null;
    }

    /// <summary>Only web links, as they're opened with whatever Windows has for them.</summary>
    public static bool IsLink(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri.Host.Length > 0;

    /// <summary>For showing: owner/repo#12 if it's on GitHub, or else the link without its https://.</summary>
    public static string Short(string link) =>
        OnGitHub().Match(link) is { Success: true } match ? $"{match.Groups["repo"].Value}#{match.Groups["number"].Value}"
        : link.IndexOf("://", StringComparison.Ordinal) is var at and >= 0 ? link[(at + 3)..].TrimEnd('/') : link;

    private static string? Repository(string folder) =>
        Programs.Read("git", folder, TimeSpan.FromSeconds(5), "remote", "get-url", "origin") is { } remote ? RepositoryOf(remote) : null;

    /// <summary>owner/repo from a remote such as git@github.com:owner/repo.git, or null if it isn't on GitHub.</summary>
    internal static string? RepositoryOf(string remote) =>
        Remote().Match(remote.Trim()) is { Success: true } match ? match.Groups["repo"].Value : null;

    [GeneratedRegex(@"^(?:(?<repo>[\w.-]+/[\w.-]+)#|#?)(?<number>[0-9]+)$")]
    private static partial Regex Shorthand();

    [GeneratedRegex(@"^https?://github\.com/(?<repo>[\w.-]+/[\w.-]+)/(?:issues|pull)/(?<number>[0-9]+)(?:[/?#].*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex OnGitHub();

    [GeneratedRegex(@"^(?:https?://|ssh://)?(?:[^@/]+@)?github\.com[:/](?<repo>[\w.-]+/[\w.-]+?)(?:\.git)?/?$", RegexOptions.IgnoreCase)]
    private static partial Regex Remote();
}
