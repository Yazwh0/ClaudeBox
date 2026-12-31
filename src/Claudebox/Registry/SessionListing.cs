using Claudebox.Launch;

namespace Claudebox.Registry;

/// <summary>A session as it's listed: its place in the registry (what cb resume 3 means) and the status to show.</summary>
internal sealed record SessionRow(int Number, SessionRecord Session, string Status, bool Alive)
{
    /// <summary>When the status last changed, if it's known.</summary>
    public DateTimeOffset? StatusAt { get; init; } = Session.StatusAt;
    /// <summary>When Claude will delete the conversation, for a session that isn't running; null if it won't.</summary>
    public Expiry? Expiry { get; init; }
}

/// <summary>What cb ls and the dashboard show.</summary>
internal static class SessionListing
{
    /// <summary>Every session, leaving out ones exited or closed over two weeks ago unless they're locked, or all.</summary>
    public static List<SessionRow> Rows(IReadOnlyList<SessionRecord> sessions, bool all, DateTimeOffset now)
    {
        var closedTogether = RestorePlanner.ClosedTogether(sessions);
        return sessions
            .Select((s, i) =>
            {
                var (status, at) = ProcessLiveness.Current(s, closedTogether.Contains(s.Id));
                return new SessionRow(i + 1, s, status, ProcessLiveness.IsAlive(s)) { StatusAt = at };
            })
            .Where(r => all || r.Session.Locked || !(r.Status is SessionStatus.Exited or SessionStatus.Closed && r.Session.LastActiveAt < now.AddDays(-14)))
            .Select(r => r.Alive ? r : r with { Expiry = Retention.For(r.Session) })
            .ToList();
    }
}
