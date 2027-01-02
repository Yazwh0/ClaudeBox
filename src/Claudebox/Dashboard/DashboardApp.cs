using System.Diagnostics;
using Claudebox.Commands;
using Claudebox.Launch;
using Claudebox.Live;
using Claudebox.Registry;
using Claudebox.Terminal;

namespace Claudebox.Dashboard;

/// <summary>`cb dash`: keeps the list up to date, and turns keys and clicks into cb commands.</summary>
internal sealed class DashboardApp
{
    private static readonly TimeSpan CheckAlive = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MessageTime = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan ErrorTime = TimeSpan.FromSeconds(12);
    /// <summary>The animation stops if you leave the dashboard in front and do something else.</summary>
    private static readonly TimeSpan AnimateFor = TimeSpan.FromMinutes(2);

    private const int FrameTime = 100, IdleTime = 500;

    private readonly SessionStore _store = SessionStore.Default;
    private readonly DashboardState _state;
    private readonly FolderWatcher _folders = new();
    private List<SessionRecord>? _sessions;
    private List<Hit> _hits = [];
    private bool _focused = true;
    private bool _quit;
    private bool _repaint = true;
    private DateTime _lastInput = DateTime.UtcNow;
    private DateTime _messageUntil;
    private DateTime _fileWritten;
    private DateTime _checked;
    private DateTime _transcriptWritten;
    private string? _detailsFor;
    /// <summary>The column being dragged, and where the mouse and its width were when that began.</summary>
    private (Column Column, int X, int Width)? _drag;
    private (Column Column, DateTime At) _lastEdge;

    private DashboardApp()
    {
        var settings = DashboardSettings.Load(AppPaths.Dashboard);
        _state = new() { Widths = settings.Widths, Clouds = settings.Clouds };
    }

    private void SaveSettings() => new DashboardSettings { Widths = _state.Widths, Clouds = _state.Clouds }.Save(AppPaths.Dashboard);

    public static int Run()
    {
        // The title is how an open dashboard is found, so it mustn't outlast this one.
        var before = OperatingSystem.IsWindows() ? Console.Title : "";
        TerminalTitle.Set(Title);
        try
        {
            using var screen = new TerminalScreen();
            new DashboardApp().Loop(screen);
        }
        finally
        {
            TerminalTitle.Set(before is Title or "" ? TerminalTitle.Ended(Title) : before);
        }
        return 0;
    }

    /// <summary>The dashboard's own tab title, which is also how cb dash finds one that's open.</summary>
    public const string Title = "Claude Dash";

    private void Loop(TerminalScreen screen)
    {
        _folders.Start();
        Canvas? shown = null;
        var nextFrame = DateTime.UtcNow;
        while (!_quit)
        {
            var now = DateTime.UtcNow;
            var animating = _state.Animating = _focused && now - _lastInput < AnimateFor;
            if (now >= nextFrame)
            {
                nextFrame = now.AddMilliseconds(animating ? FrameTime : IdleTime);
                if (animating)
                    _state.Frame++;
                if (animating && _state.Clouds)
                    _state.CloudFrame++;
                Refresh(now);
            }

            var canvas = new Canvas(Math.Max(1, Console.WindowWidth), Math.Max(1, Console.WindowHeight), Theme.Back);
            _state.Now = DateTimeOffset.Now;
            _hits = DashboardView.Draw(canvas, _state);
            if (_repaint)
                shown = null;
            _repaint = false;
            screen.Show(canvas.Changes(shown));
            shown = canvas;

            var wait = Math.Max(0, (int)(nextFrame - DateTime.UtcNow).TotalMilliseconds);
            for (var input = screen.Read(wait); input is not null && !_quit; input = screen.Read(0))
            {
                Handle(input);
                // A click is judged by what's on screen, so draw again before handling anything after one.
                if (input is not MouseInput { Action: MouseAction.Move or MouseAction.Drag })
                    break;
            }
        }
    }

    /// <summary>
    /// Reads the sessions again if they've changed, rather than every time: the hooks need the
    /// file's lock too. A process can end without the file changing, so that's checked now and then.
    /// </summary>
    private void Refresh(DateTime now)
    {
        if (_state.Message is not null && now > _messageUntil)
            _state.Message = null;

        var written = File.GetLastWriteTimeUtc(AppPaths.Sessions);
        if (written != _fileWritten || now - _checked > CheckAlive)
        {
            try
            {
                if (written != _fileWritten || _sessions is null)
                    _sessions = _store.ReadAll();
                _fileWritten = written;
                _checked = now;
                _state.SetRows(SessionListing.Rows(_sessions, _state.ShowAll, DateTimeOffset.Now));
                _state.Usage = _state.Rows.Where(r => r.Alive).Select(r => (r.Session.Id, Usage: Usage.Of(r.Session.Id)))
                    .Where(u => u.Usage is not null).ToDictionary(u => u.Id, u => u.Usage!);
                ReadFolders();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SessionStoreException)
            {
                Say(e.Message, error: true);
            }
        }
        if (now - _asksRead > CheckAsks)
        {
            _asksRead = now;
            _state.Asks = _state.Rows.Where(r => r.Alive).Select(r => (r.Session.Id, Pending: Asks.Pending(r.Session.Id)))
                .Where(a => a.Pending.Count > 0).ToDictionary(a => a.Id, a => a.Pending);
            if (_state.Popup is AnswerPopup answering && _state.Asks.GetValueOrDefault(answering.SessionId)?.Exists(a => a.Id == answering.Ask.Id) != true)
            {
                _state.Popup = null;
                Say($"'{answering.Name}' has been answered.", error: false);
            }
        }
        (_state.Popup as ReaderPopup)?.Refresh();
        ReadDetails();
    }

    private void ReadFolders()
    {
        _state.NewVersion = _folders.NewVersion;
        var roots = _state.Rows.Select(r => r.Session.Folder).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(f => f, Git.Root, StringComparer.OrdinalIgnoreCase);
        var running = _state.Rows.Where(r => r.Alive && roots[r.Session.Folder] is not null)
            .ToLookup(r => roots[r.Session.Folder]!, r => r.Session.Name, StringComparer.OrdinalIgnoreCase);
        _folders.Watch([.. _state.Rows.Where(r => (r.Alive || r.Session.Id == _state.SelectedId) && roots[r.Session.Folder] is not null)
            .Select(r => r.Session.Folder).Distinct(StringComparer.OrdinalIgnoreCase)]);
        _state.Folders = roots.ToDictionary(r => r.Key, r => new FolderFacts(r.Value is null ? null : SessionDetails.Branch(r.Key),
            _folders.Git(r.Key), _folders.PullRequest(r.Key), r.Value is null ? [] : [.. running[r.Value]]), StringComparer.OrdinalIgnoreCase);
    }

    private static readonly TimeSpan CheckAsks = TimeSpan.FromMilliseconds(500);
    private DateTime _asksRead;

    private void ReadDetails()
    {
        var session = _state.Selected?.Session;
        var transcript = session is null ? null : session.TranscriptPath;
        var written = transcript is null ? default : File.GetLastWriteTimeUtc(transcript);
        if (session?.SessionId == _detailsFor && written == _transcriptWritten)
            return;
        (_state.LastPrompt, _state.LastReply) = SessionDetails.LastSaid(transcript);
        (_detailsFor, _transcriptWritten) = (session?.SessionId, written);
    }

    private void Handle(InputEvent input)
    {
        if (input is FocusInput focus)
        {
            _focused = focus.Focused;
            _state.Hover = default;
            _lastInput = DateTime.UtcNow;
            return;
        }

        _lastInput = DateTime.UtcNow;
        switch (input)
        {
            case MouseInput mouse when _drag is { } drag:
                if (mouse.Action == MouseAction.Drag)
                {
                    _state.Widths[drag.Column] = Math.Clamp(drag.Width + mouse.X - drag.X, Grid.MinWidth, Grid.MaxWidth);
                    return;
                }
                // Let go, or it was let go outside the window and the mouse has come back.
                _drag = null;
                SaveSettings();
                break;
            case MouseInput mouse:
                var target = _hits.LastOrDefault(h => h.Contains(mouse.X, mouse.Y)).Target;
                _state.Hover = target;
                if (mouse.Action is MouseAction.WheelUp or MouseAction.WheelDown)
                {
                    if (_state.Popup is { } scrolled)
                        scrolled.Wheel(mouse.Action == MouseAction.WheelUp ? -1 : 1);
                    else if (_state.Form is null)
                        _state.Move(mouse.Action == MouseAction.WheelUp ? -1 : 1);
                    return;
                }
                if (target is { Act: Act.Open or Act.OpenIssue, Id: { } id } && _state.Removing is null)
                    _state.Select(id);
                if (mouse.Action == MouseAction.Press && target.Act == Act.Resize)
                    Grab((Column)target.Index, mouse.X);
                else if (mouse.Action == MouseAction.Press)
                    Do(target);
                break;
            case KeyInput { Key: Key.CtrlC }:
                _quit = true;
                break;
            case KeyInput key when _state.Popup is { } popup:
                popup.Handle(key);
                ClosePopup(popup);
                break;
            case KeyInput key when _state.Form is { } form:
                if (key.Key == Key.Enter)
                    Do(new Target(Act.FormStart));
                else if (key.Key == Key.Escape)
                    Do(new Target(Act.FormCancel));
                else
                    form.Handle(key);
                break;
            case KeyInput key when _state.Removing is not null:
                Do(new Target(char.ToLowerInvariant(key.Char) == 'y' ? Act.Yes : Act.No));
                break;
            case KeyInput { Pasted: false } key:
                HandleKey(key);
                break;
        }
    }

    private void ClosePopup(Popup popup)
    {
        if (popup.Closed && _state.Popup == popup)
            _state.Popup = null;
    }

    /// <summary>Starts dragging a column's edge, or with a second click puts it back to fitting what's in it.</summary>
    private void Grab(Column column, int x)
    {
        var now = DateTime.UtcNow;
        if (_lastEdge.Column == column && now - _lastEdge.At < DoubleClick)
        {
            _lastEdge = default;
            if (_state.Widths.Remove(column))
                SaveSettings();
            return;
        }
        _lastEdge = (column, now);
        _drag = (column, x, _state.Slots.Find(s => s.Column == column).Width);
    }

    private static readonly TimeSpan DoubleClick = TimeSpan.FromMilliseconds(500);

    private void HandleKey(KeyInput key)
    {
        switch (key.Key)
        {
            case Key.Up: _state.Move(-1); break;
            case Key.Down: _state.Move(1); break;
            case Key.PageUp: _state.Move(-10); break;
            case Key.PageDown: _state.Move(10); break;
            case Key.Home: _state.Move(-_state.Rows.Count); break;
            case Key.End: _state.Move(_state.Rows.Count); break;
            case Key.Enter: Do(new Target(Act.Open, _state.SelectedId)); break;
            case Key.Delete: Do(new Target(Act.Remove)); break;
            case Key.Escape: _quit = true; break;
            case Key.None when char.IsAsciiDigit(key.Char):
                // The number from cb ls.
                if (_state.Rows.Find(r => r.Number == key.Char - '0') is { } row)
                    _state.Select(row.Session.Id);
                break;
            case Key.None:
                Do(new Target(char.ToLowerInvariant(key.Char) switch
                {
                    'k' => Move(-1),
                    'j' => Move(1),
                    'n' => Act.New,
                    'r' => Act.Restore,
                    'd' => Act.Remove,
                    'l' => Act.Lock,
                    'e' => Act.Edit,
                    'o' => Act.OpenIssue,
                    'a' => Act.ToggleAll,
                    'q' => Act.Quit,
                    'c' => Act.ToggleClouds,
                    'y' => Act.Answer,
                    'g' => Act.Next,
                    's' => Act.Send,
                    'v' => Act.Read,
                    '/' => Act.Search,
                    _ => Act.None,
                }));
                break;
        }

        Act Move(int by)
        {
            _state.Move(by);
            return Act.None;
        }
    }

    private void Do(Target target)
    {
        switch (target.Act)
        {
            case Act.Open when _state.Rows.Find(r => r.Session.Id == target.Id) is { } row:
                Open(row);
                break;
            case Act.New:
                ShowForm();
                break;
            case Act.Restore:
                PrepareWindow();
                Run(() => SessionCommands.Restore(all: false, work: null, newWindow: false, dryRun: false, MissingAction.Fresh));
                break;
            case Act.Remove when _state.Selected is { } selected:
                if (selected.Alive)
                    Say($"'{selected.Session.Name}' is running. Exit it first.", error: true);
                else if (selected.Session.Locked)
                    Say($"'{selected.Session.Name}' is locked. Press L to unlock it first.", error: true);
                else
                    _state.Removing = selected;
                break;
            case Act.Lock when _state.Selected is { } selected:
                Run(() => SessionCommands.Lock(selected.Session.Id, !selected.Session.Locked));
                break;
            case Act.Edit when _state.Selected is { } selected:
                _state.Popup = new EditPopup(selected.Session, changes => Run(() => SessionCommands.Set(selected.Session.Id, changes, retitle: false)));
                break;
            case Act.OpenIssue when _state.Selected is { } selected:
                // It's checked when it's set too, but sessions.json can be edited by hand.
                if (selected.Session.Issue is { } issue && IssueLink.IsLink(issue))
                    Run(() =>
                    {
                        using var browser = Process.Start(new ProcessStartInfo(issue) { UseShellExecute = true });
                        return 0;
                    });
                else
                    Say($"'{selected.Session.Name}' has no issue. Press E to give it one.", error: true);
                break;
            case Act.Yes when _state.Removing is { } removing:
                _state.Removing = null;
                Run(() => SessionCommands.Remove(removing.Session.Id, false, false, null, yes: true, forgetTranscript: false));
                break;
            case Act.No:
                _state.Removing = null;
                break;
            case Act.ToggleAll:
                _state.ShowAll = !_state.ShowAll;
                _checked = default;
                break;
            case Act.Popup when _state.Popup is { } popup:
                popup.Click(target.Index);
                ClosePopup(popup);
                break;
            case Act.Answer when _state.Selected is { } selected:
                if (_state.Asking is { } ask)
                    _state.Popup = new AnswerPopup(selected.Session.Id, ask, reply => Answer(selected.Session, ask, reply)) { Name = selected.Session.Name };
                else
                    Say(selected.Alive && selected.Status is SessionStatus.Attention or SessionStatus.Asking
                        ? "Only its tab can answer that. Sessions opened with an older cb need reopening first."
                        : $"'{selected.Session.Name}' isn't asking anything.", error: true);
                break;
            case Act.Send when _state.Selected is { } selected:
                if (TalkCommands.Check(selected.Session) is { } problem)
                    Say(problem, error: true);
                else
                    _state.Popup = new SendPopup(selected.Session.Name, SessionStatus.IsWorking(selected.Status) || SessionStatus.NeedsYou(selected.Status) || selected.Session.Background.Count > 0,
                        [.. Prompts.List(selected.Session.Id).Select(p => p.Text)], (text, sendNow) => Send(selected.Session, text, sendNow));
                break;
            case Act.Read when _state.Selected?.Session is { TranscriptPath: { } transcript } reading:
                var reader = new ReaderPopup(reading.Name, transcript);
                reader.Refresh();
                _state.Popup = reader;
                break;
            case Act.Search:
                var sessions = _sessions ?? [];
                _state.Popup = new SearchPopup(ConversationSearch.Find, f => SessionCommands.ConversationName(f, sessions), Open);
                break;
            case Act.FormWorktree when _state.Form is { } form:
                (form.Field, form.Worktree) = (NewSessionForm.WorktreeField, !form.Worktree);
                break;
            case Act.Next:
                if (SessionListing.Next(_state.Rows) is { } next)
                    Open(next);
                else
                    Say("Nothing needs you.", error: false);
                break;
            case Act.ToggleClouds:
                _state.Clouds = !_state.Clouds;
                SaveSettings();
                break;
            case Act.Quit:
                _quit = true;
                break;
            case Act.FormField when _state.Form is { } form:
                form.Field = target.Index;
                break;
            case Act.FormWork when _state.Form is { } form:
                (form.Field, form.WorkIndex) = (NewSessionForm.WorkField, target.Index);
                break;
            case Act.FormFolder when _state.Form is { } form:
                form.Field = NewSessionForm.FolderField;
                form.Folder.Set(form.Folders[target.Index]);
                break;
            case Act.FormStart when _state.Form is { } form:
                Start(form);
                break;
            case Act.FormCancel:
                _state.Form = null;
                break;
        }
    }

    private void Answer(SessionRecord session, Ask ask, string reply)
    {
        var answered = Asks.Answer(session.Id, ask, reply);
        _asksRead = default;
        Say(answered ? $"Answered '{session.Name}'." : $"'{session.Name}' had already been answered.", error: !answered);
    }

    private void Send(SessionRecord session, string text, bool now)
    {
        Prompts.Add(session.Id, text, now);
        Say($"'{session.Name}' gets that {(now ? "in a moment" : "as soon as it's free")}.", error: false);
    }

    private void Open(Found found)
    {
        PrepareWindow();
        Run(() => SessionCommands.OpenConversation(found.SessionId));
    }

    private void Open(SessionRow row)
    {
        if (row.Alive)
        {
            Run(() => SessionCommands.Switch(row.Session.Id));
            return;
        }
        PrepareWindow();
        Run(() => SessionCommands.Resume(row.Session.Id, here: false));
    }

    private void ShowForm()
    {
        try
        {
            var config = Config.Load();
            var name = SessionCommands.DefaultName(config, Environment.CurrentDirectory);
            var names = _store.ReadAll().Select(s => s.Name).ToList();
            if (names.Contains(name, StringComparer.OrdinalIgnoreCase))
                name = NameClash.NextFreeName(name, config.NameClash.RenamePattern, names);
            var folders = _state.Rows.OrderByDescending(r => r.Session.LastActiveAt).Select(r => r.Session.Cwd)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var running = _state.Rows.Where(r => r.Alive).Select(r => Git.Root(r.Session.Folder)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            _state.WorkColours = config.Work.ToDictionary(w => w.Key, w => w.Value.Colour, StringComparer.OrdinalIgnoreCase);
            _state.Form = new NewSessionForm(name, Environment.CurrentDirectory, [.. config.Work.Keys], config.DefaultWork, folders,
                f => Git.IsIn(CleanFolder(f), running));
        }
        catch (Exception e) when (e is ConfigException or IOException or SessionStoreException)
        {
            Say(e.Message, error: true);
        }
    }

    private static string CleanFolder(string typed) => Environment.ExpandEnvironmentVariables(typed.Trim().Trim('"'));

    private void Start(NewSessionForm form)
    {
        var name = form.ChosenName;
        var folder = CleanFolder(form.Folder.Text);
        if (_state.Rows.Any(r => r.Session.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            (form.Error, form.Field) = ("That name's taken", NewSessionForm.NameField);
        else if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
            (form.Error, form.Field) = ("No such folder", NewSessionForm.FolderField);
        else if (!SessionChanges.IsCleared(form.Issue.Text) && IssueLink.Parse(form.Issue.Text, folder) is null)
            (form.Error, form.Field) = ("Use a link or owner/repo#12", NewSessionForm.IssueField);
        else if (form.Worktree && Git.Root(folder) is null)
            (form.Error, form.Field) = ("That folder isn't in a git repository", NewSessionForm.WorktreeField);
        else
        {
            _state.Form = null;
            PrepareWindow();
            Run(() => SessionCommands.New(new NewOptions(name, new DirectoryInfo(folder), form.Work, null, false, [], ClashAction.Fail, null, form.Worktree,
                form.About.Text, form.Issue.Text)));
        }
    }

    /// <summary>
    /// New tabs open in the last used window, which is the dashboard's. If it has that window to
    /// itself, go to the one with the sessions in first so they open there.
    /// </summary>
    private void PrepareWindow()
    {
        try
        {
            var tabs = TerminalTabs.All();
            var here = TerminalTabs.Foreground;
            if (tabs.Count(t => t.Window == here) != 1)
                return;
            var other = _state.Rows.Where(r => r.Alive)
                .Select(r => TerminalTabs.Find(tabs, r.Session.Name))
                .Where(t => t is not null && t.Window != here)
                .GroupBy(t => t!.Window)
                .MaxBy(g => g.Count());
            if (other is not null && TerminalTabs.Activate(other.Key))
                Thread.Sleep(150); // for Windows Terminal to notice
        }
        catch (Exception e)
        {
            // It'll open in this window instead.
            Log.Write($"dashboard couldn't pick a window: {e}");
        }
    }

    /// <summary>Runs a cb command, showing the last thing it says on the message line. Returns that if it failed, or else null.</summary>
    private string? Run(Func<int> command)
    {
        var (output, error) = (Console.Out, Console.Error);
        using var text = new StringWriter();
        Console.SetOut(text);
        Console.SetError(text);
        var failed = true;
        try
        {
            failed = command() != 0;
        }
        catch (Exception e)
        {
            // Whatever it was, the dashboard should carry on.
            text.WriteLine(e.Message);
            Log.Write($"dashboard: {e}");
        }
        finally
        {
            Console.SetOut(output);
            Console.SetError(error);
        }

        _checked = default;
        _repaint = true;
        var last = text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        if (last is not null)
            Say(last, failed);
        return failed ? last ?? "That didn't work." : null;
    }

    private void Say(string message, bool error)
    {
        (_state.Message, _state.MessageIsError) = (message, error);
        _messageUntil = DateTime.UtcNow + (error ? ErrorTime : MessageTime);
    }
}
