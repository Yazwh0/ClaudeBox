using Claudebox.Registry;

namespace Claudebox.Tests;

public class SessionChangesTests
{
    private static readonly Config Config = new()
    {
        Work = new(StringComparer.OrdinalIgnoreCase)
        {
            ["hotfix"] = new() { Colour = "red", Scheme = "Red Alert" },
            ["research"] = new() { Colour = "#1565C0" },
        },
    };

    private static SessionFile File() => new()
    {
        Sessions =
        [
            new() { Id = "a", Name = "API refactor", Cwd = "C:\\", Work = "research", Colour = "#1565C0" },
            new() { Id = "b", Name = "Login bug", Cwd = "C:\\" },
        ],
    };

    [Fact]
    public void Rename_ChangesName()
    {
        var file = File();
        Assert.Null(new SessionChanges(Name: "'API v2'").ApplyTo(file, "a", Config));
        Assert.Equal("API v2", file.Sessions[0].Name);
    }

    [Fact]
    public void Rename_ToTakenName_Fails()
    {
        var file = File();
        Assert.NotNull(new SessionChanges(Name: "login BUG").ApplyTo(file, "a", Config));
        Assert.Equal("API refactor", file.Sessions[0].Name);
    }

    [Fact]
    public void Rename_ToOwnNameInOtherCase_IsAllowed()
    {
        var file = File();
        Assert.Null(new SessionChanges(Name: "api refactor").ApplyTo(file, "a", Config));
        Assert.Equal("api refactor", file.Sessions[0].Name);
    }

    [Fact]
    public void Work_BringsItsColourAndScheme()
    {
        var file = File();
        Assert.Null(new SessionChanges(Work: "hotfix").ApplyTo(file, "a", Config));

        var record = file.Sessions[0];
        Assert.Equal("hotfix", record.Work);
        Assert.Equal("red", record.Colour);
        Assert.Equal("Red Alert", record.Scheme);
    }

    [Fact]
    public void ExplicitColour_BeatsWorkColour()
    {
        var file = File();
        Assert.Null(new SessionChanges(Work: "hotfix", Colour: "amber").ApplyTo(file, "a", Config));
        Assert.Equal("amber", file.Sessions[0].Colour);
    }

    [Fact]
    public void None_ClearsColourAndScheme()
    {
        var file = File();
        Assert.Null(new SessionChanges(Work: "hotfix", Colour: "none", Scheme: "None").ApplyTo(file, "a", Config));
        Assert.Null(file.Sessions[0].Colour);
        Assert.Null(file.Sessions[0].Scheme);
    }

    [Fact]
    public void AboutAndIssue_AreSetAndCleared()
    {
        var file = File();
        Assert.Null(new SessionChanges(About: " fix the\n token  refresh ", Issue: "https://example.com/1").ApplyTo(file, "a", Config));
        Assert.Equal(("fix the token refresh", "https://example.com/1"), (file.Sessions[0].About, file.Sessions[0].Issue));

        Assert.Null(new SessionChanges(Name: "x").ApplyTo(file, "a", Config));
        Assert.NotNull(file.Sessions[0].About);

        Assert.Null(new SessionChanges(About: "", Issue: "None").ApplyTo(file, "a", Config));
        Assert.Equal((null, null), (file.Sessions[0].About, file.Sessions[0].Issue));
    }

    [Theory]
    [InlineData("#12", "https://github.com/me/mine/issues/12")]
    [InlineData(" 12 ", "https://github.com/me/mine/issues/12")]
    [InlineData("Yazwh0/Claude.Box#7", "https://github.com/Yazwh0/Claude.Box/issues/7")]
    [InlineData("https://jira.example.com/browse/AB-1", "https://jira.example.com/browse/AB-1")]
    [InlineData("owner/repo", null)]
    [InlineData("a/b/c#1", null)]
    [InlineData("AB-1", null)]
    [InlineData("file:///C:/Windows/notepad.exe", null)]
    [InlineData(@"C:\Windows\notepad.exe", null)]
    [InlineData("calculator:", null)]
    [InlineData("javascript:alert(1)", null)]
    public void Issue_IsAlwaysAWebLink(string typed, string? expected)
    {
        Assert.Equal(expected, IssueLink.Parse(typed, () => "me/mine"));
    }

    [Fact]
    public void Issue_NumberNeedsAGitHubRepository()
    {
        Assert.Null(IssueLink.Parse("#12", () => null));
    }

    [Theory]
    [InlineData("https://github.com/Yazwh0/ClaudeBox.git\n", "Yazwh0/ClaudeBox")]
    [InlineData("https://github.com/a/b.c", "a/b.c")]
    [InlineData("git@github.com:a/b.git", "a/b")]
    [InlineData("ssh://git@github.com/a/b", "a/b")]
    [InlineData("https://gitlab.com/a/b.git", null)]
    [InlineData("https://notgithub.com/a/b.git", null)]
    public void Issue_FindsTheRepositoryFromItsRemote(string remote, string? expected)
    {
        Assert.Equal(expected, IssueLink.RepositoryOf(remote));
    }

    [Theory]
    [InlineData("https://github.com/a/b/issues/12", "a/b#12")]
    [InlineData("https://github.com/a/b/pull/12#issuecomment-1", "a/b#12")]
    [InlineData("https://jira.example.com/browse/AB-1", "jira.example.com/browse/AB-1")]
    public void Issue_IsShownShort(string link, string expected)
    {
        Assert.Equal(expected, IssueLink.Short(link));
    }

    [Fact]
    public void UnknownWork_Fails()
    {
        Assert.Contains("Unknown work type", new SessionChanges(Work: "nope").ApplyTo(File(), "a", Config));
    }

    [Fact]
    public void RemovedSession_Fails()
    {
        Assert.NotNull(new SessionChanges(Name: "x").ApplyTo(File(), "gone", Config));
    }
}
