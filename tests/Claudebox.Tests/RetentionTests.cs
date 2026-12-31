using Claudebox.Launch;

namespace Claudebox.Tests;

public sealed class RetentionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "claudebox-tests", Guid.NewGuid().ToString("N"))).FullName;

    private string Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    private string Transcript(params string[] entrypoints)
    {
        var path = Write("t.jsonl", string.Join('\n', entrypoints.Select(e => $$"""{"type":"user","entrypoint":"{{e}}"}""")));
        File.SetLastWriteTimeUtc(path, Now.AddDays(-20).UtcDateTime);
        return path;
    }

    [Theory]
    [InlineData(12.5, "12d")]
    [InlineData(0.5, "<1d")]
    [InlineData(-3.0, "due")]
    [InlineData(null, "gone")]
    public void Text_CountsDown(double? days, string expected)
    {
        Assert.Equal(expected, new Expiry(days is { } d ? Now.AddDays(d) : null).Text(Now));
    }

    [Fact]
    public void For_CountsFromTheLastChange()
    {
        Assert.Equal("10d", Retention.For(Transcript("cli"), 30)!.Text(Now));
        Assert.Equal("due", Retention.For(Transcript("cli"), 7)!.Text(Now));
    }

    [Fact]
    public void For_DesktopConversationsAreKept()
    {
        Assert.Null(Retention.For(Transcript("claude-desktop", "cli"), 30));
        File.Delete(Path.Combine(_dir, "t.jsonl"));
        var last = Write("last.jsonl", "{\"entrypoint\":\"cli\"}\n" + new string(' ', 600_000) + "\n{\"entrypoint\":\"claude-desktop\"}");
        Assert.Null(Retention.For(last, 30));
    }

    [Fact]
    public void Days_TakesTheFirstFileThatSays()
    {
        var bad = Write("bad.json", "{ nope");
        var none = Write("none.json", """{"model":"opus"}""");
        var zero = Write("zero.json", """{"cleanupPeriodDays":0}""");
        var first = Write("first.json", """{"cleanupPeriodDays":90, /* longer */ }""");
        var second = Write("second.json", """{"cleanupPeriodDays":5}""");
        Assert.Equal(90, Retention.Days([Path.Combine(_dir, "missing.json"), bad, none, zero, first, second]));
        Assert.Equal(30, Retention.Days([none]));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}
