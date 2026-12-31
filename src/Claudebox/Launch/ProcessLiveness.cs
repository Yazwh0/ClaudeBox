using System.Diagnostics;
using Claudebox.Registry;

namespace Claudebox.Launch;

internal static class ProcessLiveness
{
    /// <summary>
    /// True if the record's Claude process is still running. The start time is compared too,
    /// because Windows reuses process IDs (especially after a reboot).
    /// </summary>
    public static bool IsAlive(SessionRecord record)
    {
        if (record.Pid is not { } pid || record.ProcessStartedAt is not { } startedAt)
            return false;

        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited
                && Math.Abs((process.StartTime - startedAt.LocalDateTime).TotalSeconds) < 1;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException
                                     or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The status to show: a session marked open whose process has gone was interrupted. One
    /// that isn't marked open but is alive was adopted while running outside cb. One closed with its
    /// whole window (see RestorePlanner.ClosedTogether) shows as interrupted, since restore brings it back.
    /// </summary>
    public static string EffectiveStatus(SessionRecord record, bool closedWithOthers = false) => Current(record, closedWithOthers).Status;

    /// <summary>The status to show, and since when.</summary>
    public static (string Status, DateTimeOffset? At) Current(SessionRecord record, bool closedWithOthers = false) =>
        (record.Open, IsAlive(record)) switch
        {
            (true, false) => (SessionStatus.Interrupted, record.StatusAt),
            (false, false) when closedWithOthers && record.Status == SessionStatus.Closed => (SessionStatus.Interrupted, record.StatusAt),
            (false, false) => (record.Status, record.StatusAt),
            (_, true) => Check(record, RunningClaude.StatusOf(record.Pid!.Value, record.ProcessStartedAt!.Value)),
        };

    /// <summary>
    /// Corrects a running session's status with Claude's own. Hooks say more (which tool, or that it
    /// failed) but not everything has one: approving a tool, a ! command, or Esc while compacting.
    /// </summary>
    internal static (string Status, DateTimeOffset? At) Check(SessionRecord record, ClaudeStatus? claude)
    {
        // Without cb's hooks there's only Claude's to go on.
        var status = record.Open ? record.Status : SessionStatus.Running;
        if (claude is null)
            return (status, record.StatusAt);

        var isNewer = !record.Open || record.StatusAt is not { } at || claude.At > at;
        var corrected = claude.Status switch
        {
            // "shell" is when it has left a command running.
            "idle" or "shell" when SessionStatus.IsWorking(status) || status is SessionStatus.Attention or SessionStatus.Asking or SessionStatus.Running
                => SessionStatus.Waiting,
            "waiting" when claude.WaitingFor == "permission prompt" && status != SessionStatus.Asking => SessionStatus.Attention,
            "waiting" when claude.WaitingFor == "input needed" => SessionStatus.Asking,
            // Something you opened, like /model.
            "waiting" when status == SessionStatus.Running => SessionStatus.Waiting,
            // It stays busy until Stop's hooks have finished, so an older one means nothing.
            "busy" when isNewer && status is SessionStatus.Attention or SessionStatus.Asking => record.Stopped ? SessionStatus.Waiting : SessionStatus.Busy,
            // And while subagents are running, though it's waiting for you.
            "busy" when isNewer && record.Subagents == 0 && !SessionStatus.IsWorking(status) => SessionStatus.Busy,
            _ => status,
        };
        return corrected == status ? (status, record.StatusAt) : (corrected, claude.At);
    }
}
