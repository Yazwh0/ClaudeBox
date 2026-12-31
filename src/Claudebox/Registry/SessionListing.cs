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
    /// <summary>The running session that has needed you longest, or null if none do.</summary>
    public static SessionRow? Next(IEnumerable<SessionRow> rows) =>
        rows.Where(r => r.Alive && SessionStatus.NeedsYou(r.Status)).MinBy(r => r.StatusAt ?? r.Session.LastActiveAt);

    /// <summary>The other running sessions working on the same files: ones in the same git working tree.</summary>
    public static List<string> Sharing(IEnumerable<SessionRow> rows, SessionRecord session) =>
        Git.Root(session.Folder) is not { } root ? []
        : [.. rows.Where(r => r.Alive && r.Session.Id != session.Id && root.Equals(Git.Root(r.Session.Folder), StringComparison.OrdinalIgnoreCase)).Select(r => r.Session.Name)];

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
