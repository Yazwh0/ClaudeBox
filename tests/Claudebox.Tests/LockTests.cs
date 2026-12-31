using Claudebox.Dashboard;
using Claudebox.Registry;

namespace Claudebox.Tests;

public sealed class LockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "claudebox-tests", Guid.NewGuid().ToString("N"));
    private string StorePath => Path.Combine(_dir, "sessions.json");

    private static SessionRecord Closed(string name, bool locked, int daysAgo) => new()
    {
        Name = name, Cwd = @"C:\src", Status = SessionStatus.Closed, Locked = locked, LastActiveAt = DateTimeOffset.Now.AddDays(-daysAgo),
    };

    [Fact]
    public void Lock_IsSaved()
    {
        new SessionStore(StorePath).Update(f => f.Sessions.Add(Closed("a", locked: true, 0)));
        Assert.True(Assert.Single(new SessionStore(StorePath).ReadAll()).Locked);
    }

    [Fact]
    public void Listing_AlwaysHasLockedSessions()
    {
        var sessions = new[] { Closed("old", false, 90), Closed("old locked", true, 90), Closed("recent", false, 1) };
        Assert.Equal(["old locked", "recent"], SessionListing.Rows(sessions, all: false, DateTimeOffset.Now).Select(r => r.Session.Name));
        Assert.Equal(3, SessionListing.Rows(sessions, all: true, DateTimeOffset.Now).Count);
    }

    /// <summary>An open session's hooks run the cb it was started with, which may be older than what wrote the file.</summary>
    [Fact]
    public void Store_KeepsSettingsItDoesntKnow()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(StorePath, """{"version":1,"sessions":[{"name":"a","cwd":"C:\\","fromTheFuture":{"x":1}}]}""");
        new SessionStore(StorePath).Update(f => f.Sessions[0].Name = "b");
        var saved = File.ReadAllText(StorePath);
        Assert.Contains("\"b\"", saved);
        Assert.Contains("fromTheFuture", saved);
    }

    [Fact]
    public void Dashboard_OffersToUnlockRatherThanForget()
    {
        var state = new DashboardState();
        state.SetRows([new SessionRow(1, Closed("a", locked: true, 1), SessionStatus.Closed, false)]);
        var canvas = new Canvas(120, 40, Theme.Back);
        var hits = DashboardView.Draw(canvas, state);
        Assert.Contains(hits, h => h.Target.Act == Act.Lock);
        Assert.DoesNotContain(hits, h => h.Target.Act == Act.Remove);
        var row = hits.Single(h => h.Target.Act == Act.Open && h.Target.Index == 0);
        Assert.Contains("a §", string.Concat(Enumerable.Range(0, 120).Select(x => canvas[x, row.Y].Char)));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }
}
