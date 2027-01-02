using Claudebox.Launch;
using Claudebox.Registry;
using Claudebox.Terminal;

namespace Claudebox.Live;

/// <summary>
/// Runs in a session's own cb for as long as Claude does. It follows what Claude is doing, to keep the
/// tab's title right between hooks, to tell you when the session needs you, and to take on a new name
/// you give it with /rename.
/// </summary>
internal sealed class Watcher : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(500);

    private readonly SessionStore _store;
    private readonly string _id;
    private readonly Alerts _alerts;
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _thread;
    private readonly Lazy<Notifier> _notifier = new(() => new Notifier());
    private SessionRecord? _record;
    private DateTime _recordWritten;
    private string? _alertedFor;
    private readonly Renames _renames = new();

    public Watcher(SessionStore store, string id, Config config)
    {
        (_store, _id) = (store, id);
        _alerts = new Alerts(TimeSpan.FromSeconds(config.Notify.LongJob));
        _thread = new Thread(Loop) { IsBackground = true, Name = "watcher" };
        _thread.Start();
    }

    /// <summary>Stops it, waiting so it can't change the title after Claude has ended.</summary>
    public void Dispose()
    {
        _stop.Set();
        _thread.Join(TimeSpan.FromSeconds(2));
        if (_notifier.IsValueCreated)
            _notifier.Value.Dispose();
    }

    private void Loop()
    {
        string? lastError = null;
        while (!_stop.Wait(Every))
        {
            try
            {
                Look();
                lastError = null;
            }
            catch (Exception e)
            {
                // Whatever it was, Claude is still running and there's always the next time. Once in the log will do.
                if (e.Message != lastError)
                    Log.Write($"watcher: {e}");
                lastError = e.Message;
            }
        }
    }

    private void Look()
    {
        var written = File.GetLastWriteTimeUtc(AppPaths.Sessions);
        if (written != _recordWritten || _record is null)
        {
            _record = _store.ReadAll().Find(s => s.Id == _id);
            _recordWritten = written;
        }
        if (_record is not { Open: true, Pid: { } pid, ProcessStartedAt: { } started } record)
            return;

        var claude = RunningClaude.StatusOf(pid, started);
        if (_renames.Next(claude) is { } renamed)
        {
            _store.Update(file => Renames.Apply(file, _id, renamed));
            return; // and use it next time
        }
        var (status, _) = ProcessLiveness.Check(record, claude);

        // Hooks set it too, but not everything has one, and they can only go by what they've been told.
        var title = TerminalTitle.WithStatus(record.Name, status, record.Subagents);
        if (OperatingSystem.IsWindows() && !Console.IsOutputRedirected && Console.Title != title && !_stop.IsSet)
            TerminalTitle.Set(title);

        if (status is SessionStatus.Waiting or SessionStatus.Idle || SessionStatus.IsWorking(status))
            SendNext(record, claude);

        if (_alertedFor is not null && _alertedFor != status && status != SessionStatus.Idle)
        {
            _notifier.Value.Clear();
            _alertedFor = null;
        }
        if (_alerts.Next(status, record.Background.Count > 0, DateTimeOffset.Now) is { } alert
            && Config.Load().Notify.Wants(alert) && !IsInFront(record.Name))
        {
            var (heading, text) = Describe(alert, record);
            _notifier.Value.Show(heading, text, () => GoTo(record.Name));
            _alertedFor = status;
        }
    }

    private DateTime _sentAt;

    /// <summary>Types the next prompt that's waiting, if Claude is ready for one and you aren't writing something.</summary>
    private void SendNext(SessionRecord record, ClaudeStatus? claude)
    {
        // Claude says it's waiting while a prompt of its own is up, when typing would answer that.
        if (claude is null or { Status: "waiting" } || DateTimeOffset.Now - claude.At < Settle || DateTime.UtcNow - _sentAt < BetweenPrompts)
            return;
        var isFree = claude.Status is "idle" or "shell";
        if (Prompts.List(_id).Find(p => p.Now || isFree) is not { } next || Asks.Pending(_id).Count > 0
            || PromptBox.Read() is not { IsFree: true })
            return;

        LiveFolder.Delete(next.Path);
        _sentAt = DateTime.UtcNow;
        if (PromptBox.Send(next.Text))
            return;
        Log.Write($"'{record.Name}' didn't take a prompt as expected, so it was left in the box");
        _notifier.Value.Show($"{record.Name} has a prompt to check", "cb typed it but couldn't be sure it went in properly, so it hasn't been sent.", () => GoTo(record.Name));
    }

    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(1), BetweenPrompts = TimeSpan.FromSeconds(3);

    private (string Heading, string Text) Describe(AlertKind alert, SessionRecord record)
    {
        if (alert is AlertKind.Approval or AlertKind.Question && Asks.Pending(_id) is [var ask, ..])
            return (alert == AlertKind.Approval ? $"{record.Name} needs your approval" : $"{record.Name} has a question", ask.Summary);
        var reply = SessionDetails.LastSaid(record.TranscriptPath).Reply ?? "";
        return alert switch
        {
            AlertKind.Approval => ($"{record.Name} needs your approval", reply),
            AlertKind.Question => ($"{record.Name} has a question", reply),
            AlertKind.Failed => ($"{record.Name} stopped on an error", reply),
            _ => ($"{record.Name} has finished", reply),
        };
    }

    private static bool IsInFront(string name)
    {
        var tabs = TerminalTabs.All();
        return TerminalTabs.Find(tabs, name) is { Selected: true } tab && tab.Window == TerminalTabs.Foreground;
    }

    private static void GoTo(string name)
    {
        if (TerminalTabs.Find(TerminalTabs.All(), name) is { } tab)
            TerminalTabs.Switch(tab);
    }
}
