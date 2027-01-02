using Claudebox.Launch;
using Claudebox.Live;
using Claudebox.Registry;

namespace Claudebox.Tests;

public class RenamesTests
{
    private static ClaudeStatus Claude(string session, string? name) => new("idle", null, DateTimeOffset.Now) { SessionId = session, Name = name };

    [Fact]
    public void Next_OnlyWhenTheSameConversationGetsANewName()
    {
        var renames = new Renames();
        Assert.Null(renames.Next(null));
        Assert.Null(renames.Next(Claude("a", "Login")));
        Assert.Null(renames.Next(Claude("a", "Login")));
        Assert.Equal("Tokens", renames.Next(Claude("a", "Tokens")));
        Assert.Null(renames.Next(Claude("a", "Tokens")));
        Assert.Null(renames.Next(null));

        // /clear, then naming the new conversation.
        Assert.Null(renames.Next(Claude("b", null)));
        Assert.Equal("Braaains", renames.Next(Claude("b", "Braaains")));
        // /resume, to one that has a name.
        Assert.Null(renames.Next(Claude("c", "Something else")));
    }

    [Fact]
    public void ParseStatus_HasTheNameYouGaveIt()
    {
        var status = RunningClaude.ParseStatus("""{"pid":1,"sessionId":"x","name":"Login","nameSource":"user","status":"idle","statusUpdatedAt":1798745122860}""", default);
        Assert.Equal(("x", "Login"), (status!.SessionId, status.Name));
    }

    [Theory]
    [InlineData("Tokens", "Tokens")]
    [InlineData("LOGIN", "LOGIN")]   // its own, in another case
    [InlineData("api", "api 2")]
    [InlineData(" ", "Login")]
    public void Apply_KeepsNamesDifferent(string name, string expected)
    {
        var file = new SessionFile { Sessions = [new() { Id = "a", Name = "Login", Cwd = "C:\\" }, new() { Id = "b", Name = "API", Cwd = "C:\\" }] };
        Renames.Apply(file, "a", name);
        Assert.Equal((expected, "API"), (file.Sessions[0].Name, file.Sessions[1].Name));
        Renames.Apply(file, "gone", name);
    }
}
