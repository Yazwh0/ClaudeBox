using System.Text.Json;
using Claudebox.Launch;
using Claudebox.Registry;
using Claudebox.Terminal;

namespace Claudebox.Tests;

public class LaunchArgumentTests
{
    private static SessionRecord Record(string name = "Login hotfix") => new()
    {
        Id = "abc123def456",
        Name = name,
        Cwd = @"C:\src\app",
        SessionId = "8c2e0000-0000-0000-0000-000000000000",
        ClaudeArgs = ["--model", "opus"],
    };

    [Fact]
    public void ClaudeArguments_FirstLaunch_UsesSessionId()
    {
        Assert.Equal(
            ["--session-id", "8c2e0000-0000-0000-0000-000000000000", "--name", "Login hotfix",
             "--settings", "hooks.json", "--model", "opus"],
            ClaudeLauncher.BuildArguments(Record(), transcriptExists: false, "hooks.json"));
    }

    [Fact]
    public void ClaudeArguments_WithTranscript_Resumes()
    {
        Assert.Equal(
            ["--resume", "8c2e0000-0000-0000-0000-000000000000", "--name", "Login hotfix",
             "--settings", "hooks.json", "--model", "opus"],
            ClaudeLauncher.BuildArguments(Record(), transcriptExists: true, "hooks.json"));
    }

    [Fact]
    public void ClaudeArguments_ConfigArgsComeBeforeTheSessionsOwn()
    {
        Assert.Equal(
            ["--session-id", "8c2e0000-0000-0000-0000-000000000000", "--name", "Login hotfix",
             "--settings", "hooks.json", "--remote-control", "--model", "opus"],
            ClaudeLauncher.BuildArguments(Record(), transcriptExists: false, "hooks.json", ["--remote-control"]));
    }

    [Fact]
    public void ConfigArgs_GlobalThenWorkType()
    {
        var config = new Config { ClaudeArgs = ["--remote-control"] };
        config.SetWork("research", null, null, "--permission-mode plan");
        var record = Record();

        record.Work = "Research";
        Assert.Equal(["--remote-control", "--permission-mode", "plan"], ClaudeLauncher.ConfigArgs(config, record));

        record.Work = "gone";
        Assert.Equal(["--remote-control"], ClaudeLauncher.ConfigArgs(config, record));
    }

    [Fact]
    public void TabArguments_IncludeTitleFolderAndRunCommand()
    {
        Assert.Equal(
            ["new-tab", "--title", "Login hotfix",
             "-d", @"C:\src\app", @"C:\tools\cb.exe", "run", "abc123def456"],
            WindowsTerminal.BuildTabArguments(Record(), [@"C:\tools\cb.exe"]));
    }

    [Theory]
    [InlineData(SessionStatus.Busy, "● Login hotfix")]
    [InlineData(SessionStatus.Waiting, "○ Login hotfix")]
    [InlineData(SessionStatus.Idle, "◌ Login hotfix")]
    [InlineData(SessionStatus.Command, "⚙ Login hotfix")]
    [InlineData(SessionStatus.Editing, "✎ Login hotfix")]
    [InlineData(SessionStatus.Compacting, "≈ Login hotfix")]
    [InlineData(SessionStatus.Attention, "? Login hotfix")]
    [InlineData(SessionStatus.Asking, "‽ Login hotfix")]
    [InlineData(SessionStatus.Failed, "⚠ Login hotfix")]
    [InlineData(SessionStatus.Running, "Login hotfix")]
    [InlineData(SessionStatus.Exited, "Login hotfix")]
    public void Title_ShowsStatusIcon(string status, string expected)
    {
        Assert.Equal(expected, TerminalTitle.WithStatus("Login hotfix", status));
    }

    [Fact]
    public void Title_ShowsSubagentCount()
    {
        Assert.Equal("● Login hotfix +2", TerminalTitle.WithStatus("Login hotfix", SessionStatus.Busy, subagents: 2));
    }

    [Fact]
    public void HooksFile_PerToolHooksRunInTheBackground()
    {
        using var doc = JsonDocument.Parse(HooksFile.Build(["cb.exe"], "2.1.334.0"));
        var hooks = doc.RootElement.GetProperty("hooks");
        bool IsAsync(string name) => hooks.GetProperty(name)[0].GetProperty("hooks")[0].GetProperty("async").GetBoolean();

        Assert.True(IsAsync("PreToolUse"));
        Assert.True(IsAsync("SubagentStop"));
        Assert.False(IsAsync("Stop"));
        Assert.False(IsAsync("SessionStart"));
    }

    [Fact]
    public void TabArguments_DotnetCommand_RunsTheDll()
    {
        var args = WindowsTerminal.BuildTabArguments(Record(), ["dotnet", @"C:\copy\cb.dll"]);
        Assert.Equal(["dotnet", @"C:\copy\cb.dll", "run", "abc123def456"], args[^4..]);
    }

    [Fact]
    public void TabArguments_IncludeColourSchemeAndEscapeSemicolons()
    {
        var record = Record("a;b");
        record.Colour = "crimson";
        record.Scheme = "Red Alert";

        var args = WindowsTerminal.BuildTabArguments(record, ["cb.exe"]);

        Assert.Equal("a\\;b", args[args.IndexOf("--title") + 1]);
        Assert.Equal("#DC143C", args[args.IndexOf("--tabColor") + 1]);
        Assert.Equal("Red Alert", args[args.IndexOf("--colorScheme") + 1]);
    }

    [Fact]
    public void Arguments_WithProfile_PassItToEachTab()
    {
        var args = WindowsTerminal.BuildArguments([Record("one"), Record("two")], ["cb.exe"], newWindow: false,
            r => r.Name == "one" ? "{abc}" : "Claude");
        Assert.Equal(2, args.Count(a => a == "--profile"));
        Assert.Equal("{abc}", args[args.IndexOf("--profile") + 1]);
        Assert.Equal("Claude", args[args.LastIndexOf("--profile") + 1]);
    }

    private static SessionRecord OfWork(string? work) => new() { Name = "a", Cwd = "c", Work = work };

    private static HashSet<string> Profiles(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void ProfileFor_WorkTypeThenConfigThenCurrentTab()
    {
        var config = new Config { Profile = "Mine" };
        config.Work["hotfix"].Profile = "Mine hotfix";
        var profiles = Profiles("Mine", "Mine hotfix", "{cmd}");

        Assert.Equal("Mine hotfix", WindowsTerminal.ProfileFor(config, OfWork("hotfix"), "{cmd}", profiles));
        Assert.Equal("Mine", WindowsTerminal.ProfileFor(config, OfWork("feature"), "{cmd}", profiles));
        Assert.Equal("{cmd}", WindowsTerminal.ProfileFor(new Config { Profile = "none" }, OfWork("feature"), "{cmd}", profiles));
        Assert.Null(WindowsTerminal.ProfileFor(new Config { Profile = "none" }, OfWork(null), null, profiles));
    }

    [Fact]
    public void ProfileFor_DefaultIsClaudeBoxWhenItExists()
    {
        Assert.Equal("ClaudeBox", WindowsTerminal.ProfileFor(new Config(), OfWork(null), "{cmd}", Profiles("ClaudeBox", "{cmd}")));
        Assert.Equal("{cmd}", WindowsTerminal.ProfileFor(new Config(), OfWork(null), "{cmd}", Profiles("{cmd}")));
    }

    [Fact]
    public void Fragment_WrittenForTheDefaultUnlessYouMadeYourOwn()
    {
        Assert.True(ProfileFragment.ShouldWrite(new Config(), Profiles("cmd"), exists: false));
        Assert.True(ProfileFragment.ShouldWrite(new Config(), null, exists: false));
        // Ours, which Windows Terminal has read: kept up to date.
        Assert.True(ProfileFragment.ShouldWrite(new Config(), Profiles("ClaudeBox"), exists: true));
        // One you made yourself.
        Assert.False(ProfileFragment.ShouldWrite(new Config(), Profiles("ClaudeBox"), exists: false));
        Assert.False(ProfileFragment.ShouldWrite(new Config { Profile = "none" }, Profiles("cmd"), exists: false));
        Assert.False(ProfileFragment.ShouldWrite(new Config { Profile = "Mine" }, Profiles("cmd"), exists: true));
    }

    [Fact]
    public void Fragment_IsAHiddenClaudeBoxProfile()
    {
        using var doc = JsonDocument.Parse(ProfileFragment.Build("ClaudeBox", @"C:\icons\box.ico"));
        var profile = doc.RootElement.GetProperty("profiles")[0];

        Assert.Equal("ClaudeBox", profile.GetProperty("name").GetString());
        Assert.Equal(@"C:\icons\box.ico", profile.GetProperty("icon").GetString());
        Assert.True(profile.GetProperty("hidden").GetBoolean());
    }

    [Fact]
    public void DashboardFragment_IsLikeTheSessionsProfileButForItsNameAndIcon()
    {
        var sessions = WindowsTerminal.ParseProfile("""
            {
                // a comment
                "profiles": { "list": [
                    { "guid": "{a}", "name": "cmd" },
                    { "guid": "{b}", "name": "ClaudeBox", "source": "ClaudeBox", "icon": "old.ico", "hidden": false, "commandline": "x", "font": { "face": "Meslo" }, },
                ] },
            }
            """, "claudebox");
        using var doc = JsonDocument.Parse(ProfileFragment.Build("ClaudeBox Dash", "new.ico", sessions));
        var profile = doc.RootElement.GetProperty("profiles")[0];

        Assert.Equal("ClaudeBox Dash", profile.GetProperty("name").GetString());
        Assert.Equal("new.ico", profile.GetProperty("icon").GetString());
        Assert.True(profile.GetProperty("hidden").GetBoolean());
        Assert.Equal("Meslo", profile.GetProperty("font").GetProperty("face").GetString());
        Assert.False(profile.TryGetProperty("guid", out _));
        Assert.False(profile.TryGetProperty("source", out _));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "profiles": { "list": [ { "name": 1 }, 2 ] } }""")]
    public void ParseProfile_NotThere_IsNull(string json)
    {
        Assert.Null(WindowsTerminal.ParseProfile(json, "ClaudeBox"));
    }

    [Fact]
    public void DashboardFragment_WrittenUnlessYouMadeYourOwnOrWantNone()
    {
        // Even if you made the sessions' one yourself.
        Assert.True(ProfileFragment.ShouldWriteDashboard(new Config(), Profiles("ClaudeBox"), exists: false));
        Assert.True(ProfileFragment.ShouldWriteDashboard(new Config(), Profiles("ClaudeBox Dash"), exists: true));
        Assert.False(ProfileFragment.ShouldWriteDashboard(new Config(), Profiles("ClaudeBox Dash"), exists: false));
        Assert.False(ProfileFragment.ShouldWriteDashboard(new Config { Profile = "none" }, Profiles("cmd"), exists: false));
    }

    [Fact]
    public void DashboardProfile_IsItsOwnOnceWindowsTerminalHasIt()
    {
        Assert.Equal("ClaudeBox Dash", WindowsTerminal.DashboardProfile(new Config(), Profiles("ClaudeBox", "ClaudeBox Dash"), "{cmd}"));
        Assert.Equal("ClaudeBox", WindowsTerminal.DashboardProfile(new Config(), Profiles("ClaudeBox"), "{cmd}"));
        Assert.Equal("{cmd}", WindowsTerminal.DashboardProfile(new Config(), Profiles("{cmd}"), "{cmd}"));
        Assert.Equal("{cmd}", WindowsTerminal.DashboardProfile(new Config { Profile = "none" }, Profiles("ClaudeBox Dash"), "{cmd}"));
    }

    [Theory]
    [InlineData(false, "0")]
    [InlineData(true, "new")]
    public void Dashboard_OpensInANewTabThatRunsIt(bool newWindow, string window)
    {
        Assert.Equal(["-w", window, "new-tab", "--title", "Claude Dash", "--profile", "Mine", "-d", @"C:\a\;b", "cb.exe", "dash", "--here"],
            WindowsTerminal.BuildDashboardArguments("Claude Dash", @"C:\a;b", ["cb.exe"], newWindow, "Mine"));
    }

    [Fact]
    public void StartupProfile_UsesTheFragmentBeforeWindowsTerminalHasReadIt()
    {
        Assert.Equal("ClaudeBox", WindowsTerminal.StartupProfile(new Config(), Profiles("{cmd}"), fragmentExists: true, "{cmd}"));
        Assert.Equal("{cmd}", WindowsTerminal.StartupProfile(new Config(), Profiles("{cmd}"), fragmentExists: false, "{cmd}"));
        Assert.Equal("{cmd}", WindowsTerminal.StartupProfile(new Config { Profile = "none" }, Profiles("{cmd}"), fragmentExists: true, "{cmd}"));
    }

    [Fact]
    public void ProfileFor_MissingWorkProfile_FallsBackToConfigs()
    {
        var config = new Config();
        config.Work["hotfix"].Profile = "Gone";
        Assert.Equal("ClaudeBox", WindowsTerminal.ProfileFor(config, OfWork("hotfix"), "{cmd}", Profiles("ClaudeBox")));
    }

    [Fact]
    public void KnownProfile_MadeUpProfile_IsDropped()
    {
        var profiles = new HashSet<string>(["{0CAA0DAD-35BE-5F56-A8FF-AFCEEEAA6101}"], StringComparer.OrdinalIgnoreCase);

        Assert.Equal("{0caa0dad-35be-5f56-a8ff-afceeeaa6101}", WindowsTerminal.KnownProfile("{0caa0dad-35be-5f56-a8ff-afceeeaa6101}", profiles));
        Assert.Null(WindowsTerminal.KnownProfile("{3ad42e7b-e073-5f3e-ac57-1c259ffa86a8}", profiles));
        Assert.Null(WindowsTerminal.KnownProfile(null, profiles));
    }

    [Fact]
    public void KnownProfile_UnreadableSettings_KeepsTheId()
    {
        Assert.Equal("{abc}", WindowsTerminal.KnownProfile("{abc}", null));
    }

    [Fact]
    public void ParseProfiles_ReadsGuidsAndNamesWithCommentsAndTrailingCommas()
    {
        var guids = WindowsTerminal.ParseProfiles("""
            {
                // a comment
                "profiles": {
                    "defaults": {},
                    "list": [
                        { "guid": "{aaa}", "name": "cmd" },
                        { "name": "no guid" },
                        { "guid": "{bbb}", "source": "Windows.Terminal.Wsl", },
                    ],
                },
            }
            """);

        Assert.Equal(["cmd", "no guid", "{aaa}", "{bbb}"], guids!.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ParseProfiles_ReadsOlderPlainArray()
    {
        Assert.Equal(["{aaa}"], WindowsTerminal.ParseProfiles("""{ "profiles": [ { "guid": "{aaa}" } ] }""")!);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "theme": "dark" }""")]
    public void ParseProfiles_Unreadable_IsNull(string json)
    {
        Assert.Null(WindowsTerminal.ParseProfiles(json));
    }

    [Fact]
    public void Arguments_SeveralTabs_AreSeparatedBySemicolons()
    {
        var args = WindowsTerminal.BuildArguments([Record("one"), Record("two")], ["cb.exe"], newWindow: false);

        Assert.Equal(["-w", "0", "new-tab"], args[..3]);
        Assert.Single(args, a => a == ";");
        Assert.Equal(2, args.Count(a => a == "new-tab"));
    }

    [Fact]
    public void Arguments_NewWindow_TargetsNewWindow()
    {
        var args = WindowsTerminal.BuildArguments([Record()], ["cb.exe"], newWindow: true);
        Assert.Equal(["-w", "new"], args[..2]);
    }

    [Fact]
    public void HooksFile_CallsCbForEachEventWithForwardSlashes()
    {
        using var doc = JsonDocument.Parse(HooksFile.Build([@"C:\tools\cb.exe"], "2.1.358.0"));
        var hooks = doc.RootElement.GetProperty("hooks");

        foreach (var name in HooksFile.Events)
        {
            var command = hooks.GetProperty(name)[0].GetProperty("hooks")[0].GetProperty("command").GetString();
            Assert.Equal($"\"C:/tools/cb.exe\" hook {name}{(name == "PermissionRequest" ? " hold" : "")}", command);
        }
    }

    [Fact]
    public void HooksFile_DotnetCommand_QuotesEachPart()
    {
        using var doc = JsonDocument.Parse(HooksFile.Build(["dotnet", @"C:\copy dir\cb.dll"], null));
        var command = doc.RootElement.GetProperty("hooks").GetProperty("Stop")[0]
            .GetProperty("hooks")[0].GetProperty("command").GetString();
        Assert.Equal("\"dotnet\" \"C:/copy dir/cb.dll\" hook Stop", command);
    }

    [Theory]
    [InlineData(@"C:\a\bin\copy\", @"C:\a\bin\copy")]
    [InlineData(@"C:\a\bin\copy", @"c:\A\BIN\COPY\")]
    public void AppCopy_SamePath_IgnoresTrailingSeparatorAndCase(string a, string b)
    {
        Assert.True(AppCopy.SamePath(a, b));
    }

    [Fact]
    public void AppCopy_SamePath_DifferentFolders()
    {
        Assert.False(AppCopy.SamePath(@"C:\a\bin\copy1", @"C:\a\bin\copy2"));
    }

    [Fact]
    public void AppCopy_BuildKey_ChangesWithDllTimeAndIsPathSafe()
    {
        var time = new DateTime(2026, 10, 24, 12, 0, 0, DateTimeKind.Utc);
        var key = AppCopy.BuildKey("0.1.1-local.1+abc123", time);

        Assert.DoesNotContain('+', key);
        Assert.NotEqual(key, AppCopy.BuildKey("0.1.1-local.1+abc123", time.AddSeconds(1)));
    }
}
