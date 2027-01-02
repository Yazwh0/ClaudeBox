using Claudebox.Launch;
using Claudebox.Live;
using Claudebox.Registry;

namespace Claudebox.Dashboard;

/// <summary>What a click does.</summary>
internal enum Act { None, Open, New, Restore, Remove, Lock, ToggleAll, Quit, Yes, No, FormField, FormWork, FormFolder, FormStart, FormCancel, Resize, ToggleClouds, Answer, Send, Read, Next, Search, FormWorktree, Popup, Edit, OpenIssue }

/// <summary>Something under the mouse: what it does, and which session, field or choice it's for.</summary>
internal readonly record struct Target(Act Act, string? Id = null, int Index = 0);

internal readonly record struct Hit(int X, int Y, int Width, int Height, Target Target)
{
    public bool Contains(int x, int y) => x >= X && x < X + Width && y >= Y && y < Y + Height;
}

/// <summary>What's known about a folder. The branch is there straight away, and the rest once git and GitHub have been asked.</summary>
/// <param name="Sessions">The running sessions working on the files in it, if there's more than one.</param>
internal sealed record FolderFacts(string? Branch, GitState? Git, PullRequest? PullRequest, IReadOnlyList<string> Sessions);

/// <summary>Everything the dashboard draws from.</summary>
internal sealed class DashboardState
{
    /// <summary>Running sessions first, then the rest, each in cb ls order so rows don't move about under the mouse.</summary>
    public List<SessionRow> Rows { get; private set; } = [];
    public string? SelectedId { get; private set; }
    public int Scroll { get; set; }
    public bool ShowAll { get; set; }
    public Target Hover { get; set; }
    public DateTimeOffset Now { get; set; } = DateTimeOffset.Now;
    /// <summary>Goes up as the animation plays.</summary>
    public int Frame { get; set; }
    /// <summary>Whether the clouds behind the banner move. They cover a lot of the screen, which is slow over Remote Desktop.</summary>
    public bool Clouds { get; set; }
    /// <summary>Goes up as the clouds move, so they stay where they are when stopped.</summary>
    public int CloudFrame { get; set; }
    /// <summary>Widths you've dragged columns to; the rest fit what's in them.</summary>
    public Dictionary<Column, int> Widths { get; init; } = [];
    /// <summary>The columns as last drawn.</summary>
    public List<Slot> Slots { get; set; } = [];
    public bool Animating { get; set; }
    public string? Message { get; set; }
    public bool MessageIsError { get; set; }
    /// <summary>The session you've been asked about removing.</summary>
    public SessionRow? Removing { get; set; }
    public NewSessionForm? Form { get; set; }
    public Popup? Popup { get; set; }
    /// <summary>What sessions are asking, by session, for the ones that can be answered from here.</summary>
    public Dictionary<string, List<Ask>> Asks { get; set; } = [];
    public Dictionary<string, FolderFacts> Folders { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>What running sessions' status lines were last told, by session.</summary>
    public Dictionary<string, Usage> Usage { get; set; } = [];
    /// <summary>A newer cb, if there is one.</summary>
    public string? NewVersion { get; set; }
    public Dictionary<string, string?> WorkColours { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The selected session's last prompt.</summary>
    public string? LastPrompt { get; set; }
    /// <summary>The last thing Claude said in it.</summary>
    public string? LastReply { get; set; }

    public Ask? Asking => SelectedId is { } id && Asks.GetValueOrDefault(id) is [var ask, ..] ? ask : null;

    public SessionRow? Selected => Rows.Find(r => r.Session.Id == SelectedId);

    /// <summary>Takes a fresh list, keeping the selection, or the row it was on if that session has gone.</summary>
    public void SetRows(IEnumerable<SessionRow> rows)
    {
        var index = Rows.FindIndex(r => r.Session.Id == SelectedId);
        Rows = rows.OrderBy(r => !r.Alive).ThenBy(r => r.Number).ToList();
        if (Selected is null)
            SelectedId = Rows.Count == 0 ? null : Rows[Math.Clamp(index, 0, Rows.Count - 1)].Session.Id;
    }

    public void Select(string id) => SelectedId = id;

    public void Move(int by)
    {
        if (Rows.Count == 0)
            return;
        var index = Rows.FindIndex(r => r.Session.Id == SelectedId);
        SelectedId = Rows[Math.Clamp(index + by, 0, Rows.Count - 1)].Session.Id;
    }
}

/// <summary>A line of text being typed.</summary>
internal sealed class TextField(string text = "")
{
    public string Text { get; private set; } = text;
    public int Cursor { get; private set; } = text.Length;
    public bool AllowLines { get; init; }

    public void Set(string value) => (Text, Cursor) = (value, value.Length);

    public void Handle(KeyInput key)
    {
        switch (key.Key)
        {
            case Key.None:
                Text = Text.Insert(Cursor++, key.Char == '\n' && !AllowLines ? " " : key.Char.ToString());
                break;
            case Key.Backspace when Cursor > 0:
                Text = Text.Remove(--Cursor, 1);
                break;
            case Key.Delete when Cursor < Text.Length:
                Text = Text.Remove(Cursor, 1);
                break;
            case Key.Left when Cursor > 0:
                Cursor--;
                break;
            case Key.Right when Cursor < Text.Length:
                Cursor++;
                break;
            case Key.Home:
                Cursor = 0;
                break;
            case Key.End:
                Cursor = Text.Length;
                break;
        }
    }
}

/// <summary>The new session box: a name, a folder and a work type.</summary>
/// <param name="defaultName">What it's called if you don't give it a name.</param>
/// <param name="isInUse">Whether another running session is working in the repository a folder is in.</param>
internal sealed class NewSessionForm(string defaultName, string folder, IReadOnlyList<string> works, string? work, IReadOnlyList<string> folders,
    Func<string, bool>? isInUse = null)
{
    public const int NameField = 0, AboutField = 1, IssueField = 2, FolderField = 3, WorkField = 4, WorktreeField = 5, FieldCount = 6;

    public string DefaultName { get; } = defaultName;
    public TextField Name { get; } = new();
    public TextField About { get; } = new();
    public TextField Issue { get; } = new();
    public TextField Folder { get; } = new(folder);
    public IReadOnlyList<string> Works { get; } = works;
    /// <summary>Folders other sessions use, to pick from.</summary>
    public IReadOnlyList<string> Folders { get; } = folders;
    public int WorkIndex { get; set; } = Math.Max(0, works.ToList().FindIndex(w => w.Equals(work, StringComparison.OrdinalIgnoreCase)));
    /// <summary>Whether it gets its own copy of the repository. Until you choose, it does if the repository's in use.</summary>
    public bool Worktree { get => _worktree ?? IsInUse; set => _worktree = value; }
    private bool? _worktree;

    /// <summary>Only looks again when the folder changes, as this is drawn all the time.</summary>
    public bool IsInUse
    {
        get
        {
            if (_lookedAt != Folder.Text)
                (_lookedAt, _isInUse) = (Folder.Text, isInUse?.Invoke(Folder.Text) == true);
            return _isInUse;
        }
    }
    private string? _lookedAt;
    private bool _isInUse;

    public int Field { get; set; }
    public string? Error { get; set; }

    public string ChosenName => NameClash.CleanName(Name.Text) is { Length: > 0 } name ? name : DefaultName;

    public string? Work => Works.Count == 0 ? null : Works[WorkIndex];

    public void Handle(KeyInput key)
    {
        Error = null;
        switch (key.Key)
        {
            case Key.Tab or Key.Down:
                Field = (Field + 1) % FieldCount;
                break;
            case Key.BackTab or Key.Up:
                Field = (Field + FieldCount - 1) % FieldCount;
                break;
            case Key.Left or Key.Right when Field == WorkField && Works.Count > 0:
                WorkIndex = (WorkIndex + (key.Key == Key.Right ? 1 : Works.Count - 1)) % Works.Count;
                break;
            case Key.Left or Key.Right when Field == WorktreeField:
            case Key.None when Field == WorktreeField && key.Char == ' ':
                Worktree = !Worktree;
                break;
            default:
                (Field switch
                {
                    NameField => Name,
                    AboutField => About,
                    IssueField => Issue,
                    FolderField => Folder,
                    _ => null,
                })?.Handle(key);
                break;
        }
    }
}
