using Claudebox.Registry;

namespace Claudebox.Live;

/// <summary>What a notification is about.</summary>
internal enum AlertKind { Approval, Question, Failed, Finished }

/// <summary>
/// Decides when a session is worth telling you about, from its status as it changes. Give it the
/// status regularly; it says what to alert you to, at most once for each time the status changes.
/// </summary>
internal sealed class Alerts(TimeSpan longJob)
{
    /// <summary>Long enough to deal with it yourself first, if you're there.</summary>
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(4);

    private string? _status;
    private DateTimeOffset _since;
    private DateTimeOffset? _workingSince;
    private AlertKind? _due;

    /// <param name="status">What it's doing now.</param>
    /// <param name="background">Whether it has left anything running that it'll carry on after.</param>
    /// <param name="now">The time.</param>
    public AlertKind? Next(string status, bool background, DateTimeOffset now)
    {
        if (status != _status)
        {
            var first = _status is null;
            var worked = _workingSince is { } started && now - started >= longJob;
            (_status, _since) = (status, now);
            _due = status switch
            {
                SessionStatus.Attention => AlertKind.Approval,
                SessionStatus.Asking => AlertKind.Question,
                SessionStatus.Failed => AlertKind.Failed,
                // Going from waiting to idle is just time passing, so keep what was due.
                SessionStatus.Idle when _due is not null => _due,
                SessionStatus.Waiting when worked => AlertKind.Finished,
                _ => null,
            };
            // Being asked something along the way is still the same job.
            if (SessionStatus.IsWorking(status))
                _workingSince ??= now;
            else if (status is not (SessionStatus.Attention or SessionStatus.Asking) && !background)
                _workingSince = null;
            if (first)
                _due = null; // it was like that when we got here
        }

        if (_due is not { } due || now - _since < Grace || due == AlertKind.Finished && background)
            return null;
        _due = null;
        return due;
    }
}
