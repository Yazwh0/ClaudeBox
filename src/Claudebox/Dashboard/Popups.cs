using Claudebox.Launch;
using Claudebox.Live;
using Claudebox.Registry;
using Claudebox.Terminal;

namespace Claudebox.Dashboard;

/// <summary>A box over the dashboard that takes the keys until it's closed.</summary>
internal abstract class Popup
{
    public bool Closed { get; protected set; }

    public abstract void Draw(Canvas canvas, DashboardState state, List<Hit> hits);

    public abstract void Handle(KeyInput key);

    /// <summary>One of its buttons or choices was clicked.</summary>
    public abstract void Click(int index);

    public virtual void Wheel(int by) { }

    /// <summary>A shadowed box in the middle. Returns where it is.</summary>
    protected static (int Left, int Top) Frame(Canvas canvas, int width, int height, string title, Rgb colour)
    {
        var left = (canvas.Width - width) / 2;
        var top = Math.Max(0, (canvas.Height - height) / 2);
        for (var y = top + 1; y <= top + height; y++)
            for (var x = left + 2; x < left + width + 2; x++)
                if (x < canvas.Width && y < canvas.Height)
                    canvas.Put(x, y, canvas[x, y].Char, Theme.Faint, new(3, 3, 6));
        DashboardView.Box(canvas, left, top, width, height, Canvas.Fit(Canvas.Clean(title), width - 6), colour);
        return (left, top);
    }

    /// <summary>A row of buttons, leaving off any that won't fit.</summary>
    protected static void Buttons(Canvas canvas, DashboardState state, List<Hit> hits, int x, int y, int room, params (string Text, int Index)[] buttons)
    {
        var end = x + room;
        foreach (var (text, index) in buttons)
        {
            if (x + text.Length + 2 > end)
                break;
            var target = new Target(Act.Popup, null, index);
            var hovered = state.Hover == target;
            canvas.Text(x, y, $" {text} ", hovered ? Theme.Bright : Theme.Cyan, hovered ? Theme.Magenta : Theme.Shadow);
            hits.Add(new Hit(x, y, text.Length + 2, 1, target));
            x += text.Length + 3;
        }
    }

    protected static void Field(Canvas canvas, int x, int y, int width, TextField field, bool active = true, string placeholder = "")
    {
        var back = active ? new Rgb(40, 30, 70) : new Rgb(24, 20, 40);
        canvas.Fill(x, y, width, 1, back);
        // Scrolls sideways to keep the cursor in view.
        var from = Math.Max(0, field.Cursor - width + 1);
        var text = field.Text[from..];
        canvas.Text(x, y, Canvas.Fit(Canvas.Clean(text), width), Theme.Bright, back);
        if (field.Text.Length == 0)
            canvas.Text(x, y, Canvas.Fit(placeholder, width), Theme.Dim, back);
        if (active)
            canvas.Put(x + field.Cursor - from, y, canvas[x + field.Cursor - from, y].Char, Theme.Back, Theme.Cyan);
    }
}

/// <summary>Shows what a session is asking and answers it.</summary>
internal sealed class AnswerPopup(string session, Ask ask, Action<string> answer) : Popup
{
    private const int GoAhead = 1000, SayNo = 1001, Close = 1002;

    private readonly List<string> _answers = [];
    private readonly HashSet<int> _chosen = [];
    private TextField? _typing;
    private int _option;
    private int _scroll;
    private bool _seenAll;
    private bool _wantsRest;

    public string SessionId { get; } = session;
    public Ask Ask { get; } = ask;
    public required string Name { get; init; }

    private Ask.Question? Question => Ask.IsQuestion ? Ask.Questions[_answers.Count] : null;

    /// <summary>The last choice is to type your own answer.</summary>
    private int Options => (Question?.Options.Count ?? 0) + 1;

    public override void Draw(Canvas canvas, DashboardState state, List<Hit> hits)
    {
        var width = Math.Min(110, canvas.Width - 4);
        var inner = width - 6;
        // Each line, and the option it's part of.
        List<(string Text, Rgb Colour, int Option)> lines = [];
        if (Question is { } question)
        {
            foreach (var line in Canvas.WrapLine(Canvas.Clean(question.Text), inner))
                lines.Add((line, Theme.Bright, -1));
            lines.Add(("", Theme.Text, -1));
            for (var i = 0; i < Options; i++)
            {
                var mark = i < question.Options.Count ? $"{i + 1}. {(question.Multiple ? _chosen.Contains(i) ? "[x] " : "[ ] " : "")}{question.Options[i].Label}" : "   Something else...";
                lines.Add((Canvas.Fit(Canvas.Clean(mark), inner - 2), i == _option ? Theme.Bright : Theme.Text, i));
                if (i < question.Options.Count && question.Options[i].Description is { Length: > 0 } description && description != question.Options[i].Label)
                    lines.AddRange(Canvas.Wrap(Canvas.Clean(description), inner - 7, 3).Select(l => ("     " + l, Theme.Dim, i)));
            }
        }
        else
        {
            foreach (var line in Ask.Lines())
                foreach (var part in Canvas.Split(Canvas.Clean(line), inner))
                    lines.Add((part, Theme.Text, -1));
        }

        var height = Math.Min(canvas.Height - 2, lines.Count + 6 + (_typing is null ? 0 : 2));
        var visible = height - 6 - (_typing is null ? 0 : 2);
        if (width < 40 || visible < 1)
        {
            canvas.Text(0, 0, Canvas.Fit("Make me bigger to answer this", canvas.Width), Theme.Hot, Theme.Back);
            return;
        }
        var title = $"{Name}: {(Question is null ? Ask.Tool : "question" + (Ask.Questions.Count > 1 ? $" {_answers.Count + 1} of {Ask.Questions.Count}" : ""))}{(Ask.AgentId is null ? "" : " (subagent)")}";
        var (left, top) = Frame(canvas, width, height, title, Theme.Hot);

        if (Question is not null && lines.FindIndex(l => l.Option == _option) is var first and >= 0)
            _scroll = Math.Clamp(_scroll, lines.FindLastIndex(l => l.Option == _option) - visible + 1, first);
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, lines.Count - visible));
        _seenAll |= _scroll + visible >= lines.Count;
        for (var i = 0; i < visible && _scroll + i < lines.Count; i++)
        {
            var (text, colour, option) = lines[_scroll + i];
            var y = top + 2 + i;
            if (option >= 0 && option == _option)
                canvas.Fill(left + 2, y, width - 4, 1, Theme.Shadow);
            canvas.Text(left + 3, y, text, colour, option >= 0 && option == _option ? Theme.Shadow : null);
            if (option >= 0)
                hits.Add(new Hit(left + 2, y, width - 4, 1, new Target(Act.Popup, null, option)));
        }

        var bottom = top + height - 3;
        if (_typing is not null)
        {
            canvas.Text(left + 3, bottom - 2, Question is null ? "What should it do instead? (Leave it empty to just stop it)" : "Your answer", Theme.Dim);
            Field(canvas, left + 3, bottom - 1, inner, _typing);
        }
        var rest = lines.Count - visible - _scroll;
        if (rest > 0)
            canvas.Text(left + 3, top + height - 1, $" {rest} more line{(rest == 1 ? "" : "s")} below ", _wantsRest ? Theme.Hot : Theme.Dim, Theme.Back);
        Buttons(canvas, state, hits, left + 3, top + height - 2, inner,
            _typing is not null ? [("Enter send", GoAhead), ("Esc back", Close)]
            : Question is null ? [(Ask.IsPlan ? "Enter go ahead" : "Enter approve", GoAhead), ("N say no", SayNo), ("Esc leave it", Close)]
            : [(Question.Multiple ? "Enter done" : "Enter choose", GoAhead), ("Esc leave it", Close)]);
    }

    public override void Handle(KeyInput key)
    {
        if (key.Key is Key.Enter or Key.Escape)
        {
            Click(key.Key == Key.Enter ? GoAhead : Close);
            return;
        }
        if (_typing is not null)
        {
            _typing.Handle(key);
            return;
        }
        if (key.Pasted)
            return;
        switch (key.Key)
        {
            case Key.Up: Move(-1); break;
            case Key.Down: Move(1); break;
            case Key.PageUp: Wheel(-10); break;
            case Key.PageDown: Wheel(10); break;
            case Key.None when Question is null && char.ToLowerInvariant(key.Char) == 'n': Click(SayNo); break;
            case Key.None when Question is { Multiple: true } && key.Char == ' ': Toggle(_option); break;
            case Key.None when Question is not null && key.Char - '1' is var n && n >= 0 && n < Options - 1: Click(n); break;
        }
    }

    private void Move(int by)
    {
        if (Question is null)
            _scroll += by;
        else
            _option = Math.Clamp(_option + by, 0, Options - 1);
    }

    public override void Wheel(int by) => Move(Question is null ? by * 3 : by);

    private void Toggle(int option)
    {
        if (option < Options - 1 && !_chosen.Remove(option))
            _chosen.Add(option);
    }

    public override void Click(int index)
    {
        switch (index)
        {
            case Close when _typing is not null:
                _typing = null;
                break;
            case Close:
                Closed = true;
                break;
            case SayNo:
                _typing = new TextField();
                break;
            case GoAhead when _typing is not null && Question is null:
                Finish(Ask.Deny(_typing.Text.Trim()));
                break;
            case GoAhead when _typing is not null:
                if (_typing.Text.Trim() is { Length: > 0 } own)
                    Next(own);
                break;
            case GoAhead when Question is null:
                // Not until you've had the chance to see all of it.
                if (_seenAll)
                    Finish(Ask.Allow());
                else
                    (_scroll, _wantsRest) = (_scroll + 5, true);
                break;
            case GoAhead when Question!.Multiple && _option < Options - 1:
                if (_chosen.Count == 0)
                    _chosen.Add(_option);
                Next(string.Join(", ", _chosen.Order().Select(i => Question.Options[i].Label)));
                break;
            case GoAhead:
                Choose(_option);
                break;
            default:
                _option = index;
                if (Question is { Multiple: true } && index < Options - 1)
                    Toggle(index);
                else
                    Choose(index);
                break;
        }
    }

    private void Choose(int option)
    {
        if (option == Options - 1)
            _typing = new TextField();
        else
            Next(Question!.Options[option].Label);
    }

    private void Next(string text)
    {
        _answers.Add(text);
        (_typing, _option, _scroll) = (null, 0, 0);
        _chosen.Clear();
        if (_answers.Count == Ask.Questions.Count)
            Finish(Ask.Reply(_answers));
    }

    private void Finish(string reply)
    {
        Closed = true;
        answer(reply);
    }
}

/// <summary>Changes a session's name, description and issue.</summary>
/// <param name="save">Returns what's wrong, or null if it worked.</param>
internal sealed class EditPopup(SessionRecord session, Func<SessionChanges, string?> save) : Popup
{
    private const int Go = 1000, Close = 1001;
    private static readonly (string Label, string Placeholder)[] Labels =
        [("name", ""), ("about", "what it's for"), ("issue", "a link, owner/repo#12 or #12")];

    private readonly TextField[] _fields = [new(session.Name), new(session.About ?? ""), new(session.Issue ?? "")];
    private int _field;
    private string? _error;

    public override void Draw(Canvas canvas, DashboardState state, List<Hit> hits)
    {
        const int height = 9, label = 8;
        var width = Math.Min(100, canvas.Width - 4);
        if (width < 40 || canvas.Height < height)
        {
            canvas.Text(0, 0, Canvas.Fit("Make me bigger to edit this", canvas.Width), Theme.Hot, Theme.Back);
            return;
        }
        var (left, top) = Frame(canvas, width, height, $"edit {session.Name}", Theme.Cyan);
        for (var i = 0; i < _fields.Length; i++)
        {
            canvas.Text(left + 3, top + 2 + i, Labels[i].Label, i == _field ? Theme.Cyan : Theme.Dim);
            Field(canvas, left + 3 + label, top + 2 + i, width - 6 - label, _fields[i], i == _field, Labels[i].Placeholder);
            hits.Add(new Hit(left + 3, top + 2 + i, width - 6, 1, new Target(Act.Popup, null, i)));
        }
        if (_error is { } error)
            canvas.Text(left + 3, top + 5, Canvas.Fit(Canvas.Clean(error), width - 6), Theme.Error);
        Buttons(canvas, state, hits, left + 3, top + height - 2, width - 6, ("Enter save", Go), ("Esc cancel", Close));
    }

    public override void Handle(KeyInput key)
    {
        switch (key.Key)
        {
            case Key.Enter: Click(Go); break;
            case Key.Escape: Click(Close); break;
            case Key.Tab or Key.Down: _field = (_field + 1) % _fields.Length; break;
            case Key.BackTab or Key.Up: _field = (_field + _fields.Length - 1) % _fields.Length; break;
            default:
                _error = null;
                _fields[_field].Handle(key);
                break;
        }
    }

    public override void Click(int index)
    {
        if (index == Close)
            Closed = true;
        else if (index != Go)
            _field = index;
        else
        {
            // Only what's different, so it can't undo a change made somewhere else meanwhile.
            var changes = new SessionChanges(Name: Changed(0, session.Name), About: Changed(1, session.About), Issue: Changed(2, session.Issue));
            _error = changes.IsEmpty ? null : save(changes);
            Closed = _error is null;
        }

        string? Changed(int field, string? before) => _fields[field].Text.Trim() is var now && now != (before ?? "") ? now : null;
    }
}

/// <summary>Writes a prompt for a session.</summary>
internal sealed class SendPopup(string name, bool isBusy, IReadOnlyList<string> queued, Action<string, bool> send) : Popup
{
    private const int Go = 0, Toggle = 1, Close = 2;
    private readonly TextField _text = new() { AllowLines = true };
    private bool _now;

    public override void Draw(Canvas canvas, DashboardState state, List<Hit> hits)
    {
        var width = Math.Min(110, canvas.Width - 4);
        var shown = queued.Take(3).ToList();
        var height = 7 + (shown.Count > 0 ? shown.Count + 1 : 0);
        if (width < 40 || canvas.Height < height)
        {
            canvas.Text(0, 0, Canvas.Fit("Make me bigger to write a prompt", canvas.Width), Theme.Hot, Theme.Back);
            return;
        }
        var (left, top) = Frame(canvas, width, height, $"to {name}", Theme.Cyan);
        var y = top + 2;
        if (shown.Count > 0)
        {
            foreach (var prompt in shown)
                canvas.Text(left + 3, y++, Canvas.Fit("queued: " + Canvas.Clean(prompt), width - 6), Theme.Dim);
            y++;
        }
        Field(canvas, left + 3, y++, width - 6, _text);
        canvas.Text(left + 3, y, Canvas.Fit(!isBusy && queued.Count == 0 ? "It's free, so this goes straight away."
            : _now ? "Goes now. Claude reads it when it gets the chance." : "Goes once it has finished what it's doing.", width - 6), Theme.Dim);
        Buttons(canvas, state, hits, left + 3, top + height - 2, width - 6,
            isBusy ? [("Enter send", Go), (_now ? "Tab when it's finished" : "Tab now instead", Toggle), ("Esc cancel", Close)] : [("Enter send", Go), ("Esc cancel", Close)]);
    }

    public override void Handle(KeyInput key)
    {
        switch (key.Key)
        {
            case Key.Enter: Click(Go); break;
            case Key.Escape: Click(Close); break;
            case Key.Tab: Click(Toggle); break;
            default: _text.Handle(key); break;
        }
    }

    public override void Click(int index)
    {
        if (index == Toggle)
            _now = isBusy && !_now;
        else if (index == Close)
            Closed = true;
        else if (Prompts.Clean(_text.Text).Length > 0)
        {
            Closed = true;
            send(_text.Text, _now);
        }
    }
}

/// <summary>Reads back through a conversation, over the whole screen. It follows along if you're at the end.</summary>
internal sealed class ReaderPopup(string name, string transcript) : Popup
{
    private List<SessionDetails.Message> _messages = [];
    private DateTime _written;
    private List<(string Text, Rgb Colour)> _lines = [];
    private int _wrappedFor;
    private int _page = 10;
    /// <summary>How many lines from the end, so what's new doesn't move what you're reading.</summary>
    private int _fromEnd;

    /// <summary>Reads it again if it has changed.</summary>
    public void Refresh()
    {
        var written = File.GetLastWriteTimeUtc(transcript);
        if (written == _written)
            return;
        (_written, _messages) = (written, SessionDetails.Conversation(transcript));
        var before = _lines.Count;
        if (_wrappedFor > 0)
            Wrap(_wrappedFor);
        if (_fromEnd > 0)
            _fromEnd = Math.Max(0, _fromEnd + _lines.Count - before);
    }

    private void Wrap(int width)
    {
        _wrappedFor = width;
        _lines = [];
        foreach (var message in _messages)
        {
            var mark = message.IsYou ? "» " : "  ";
            foreach (var line in message.Text.Split('\n').SelectMany(l => Canvas.WrapLine(Canvas.Clean(l), width - 2)))
            {
                _lines.Add((mark + line, message.IsYou ? Theme.Magenta : Theme.Text));
                mark = "  ";
            }
            _lines.Add(("", Theme.Text));
        }
    }

    public override void Draw(Canvas canvas, DashboardState state, List<Hit> hits)
    {
        var width = Math.Min(150, canvas.Width - 2);
        var left = (canvas.Width - width) / 2;
        canvas.Fill(0, 0, canvas.Width, canvas.Height, Theme.Back);
        DashboardView.Box(canvas, left, 0, width, canvas.Height, Canvas.Fit(Canvas.Clean(name), width - 6), Theme.Violet);
        if (_wrappedFor != width - 6)
            Wrap(width - 6);

        _page = Math.Max(1, canvas.Height - 5);
        _fromEnd = Math.Clamp(_fromEnd, 0, Math.Max(0, _lines.Count - _page));
        var first = Math.Max(0, _lines.Count - _page - _fromEnd);
        for (var i = 0; i < _page && first + i < _lines.Count; i++)
            canvas.Text(left + 3, 2 + i, _lines[first + i].Text, _lines[first + i].Colour);
        if (_lines.Count == 0)
            canvas.Text(left + 3, 2, "Nothing has been said yet.", Theme.Dim);
        if (_fromEnd > 0)
            canvas.Text(left + width - 24, 0, $" {_fromEnd,5} lines from end ", Theme.Dim, Theme.Back);
        Buttons(canvas, state, hits, left + 3, canvas.Height - 2, width - 6, ("Esc back", 0), ("Up", 1), ("Down", 2), ("End", 3));
    }

    public override void Handle(KeyInput key)
    {
        switch (key.Key)
        {
            case Key.Escape or Key.Enter: Closed = true; break;
            case Key.None when !key.Pasted && char.ToLowerInvariant(key.Char) is 'q' or 'v': Closed = true; break;
            case Key.Up: _fromEnd++; break;
            case Key.Down: _fromEnd--; break;
            case Key.PageUp: _fromEnd += _page - 1; break;
            case Key.PageDown: _fromEnd -= _page - 1; break;
            case Key.Home: _fromEnd = int.MaxValue / 2; break;
            case Key.End: _fromEnd = 0; break;
        }
    }

    public override void Click(int index)
    {
        if (index == 0)
            Closed = true;
        else
            _fromEnd = index == 1 ? _fromEnd + _page - 1 : index == 2 ? _fromEnd - _page + 1 : 0;
    }

    public override void Wheel(int by) => _fromEnd -= by * 3;
}

/// <summary>Finds a conversation by what was said in it.</summary>
internal sealed class SearchPopup(Func<string, CancellationToken, List<Found>> search, Func<Found, string> name, Action<Found> open) : Popup
{
    private const int Go = 1000, Close = 1001;
    private readonly TextField _text = new();
    private readonly CancellationTokenSource _cancel = new();
    private Task<List<Found>>? _searching;
    private List<Found>? _found;
    private string _searched = "";
    private string? _error;
    private int _chosen;
    private int _scroll;

    public override void Draw(Canvas canvas, DashboardState state, List<Hit> hits)
    {
        if (_searching is { IsCompleted: true } done)
        {
            _found = done.IsCompletedSuccessfully ? done.Result : [];
            _error = done.Exception?.GetBaseException().Message;
            (_searching, _chosen, _scroll) = (null, 0, 0);
        }

        var width = Math.Min(130, canvas.Width - 4);
        var height = canvas.Height - 4;
        var visible = (height - 7) / 2;
        if (width < 40 || visible < 1)
        {
            canvas.Text(0, 0, Canvas.Fit("Make me bigger to search", canvas.Width), Theme.Hot, Theme.Back);
            return;
        }
        var (left, top) = Frame(canvas, width, height, "search every conversation", Theme.Cyan);
        Field(canvas, left + 3, top + 2, width - 6, _text);

        var note = _searching is not null ? "Searching..." : _error ?? (_found is null ? "Words you or Claude said, in any session, open or not."
            : _found.Count == 0 ? "Nothing found." : $"{_found.Count} found");
        canvas.Text(left + 3, top + 3, Canvas.Fit(Canvas.Clean(note), width - 6), _error is null ? Theme.Dim : Theme.Error);

        var found = _found ?? [];
        _scroll = Math.Clamp(Math.Clamp(_scroll, _chosen - visible + 1, _chosen), 0, Math.Max(0, found.Count - visible));
        for (var i = 0; i < visible && _scroll + i < found.Count; i++)
        {
            var (index, f, y) = (_scroll + i, found[_scroll + i], top + 5 + i * 2);
            Rgb? back = index == _chosen ? Theme.Shadow : null;
            if (index == _chosen)
                canvas.Fill(left + 2, y, width - 4, 2, Theme.Shadow);
            var where = $"{TimeText.Ago(f.LastWritten, state.Now)}  {f.Cwd}";
            var title = Canvas.Fit(Canvas.Clean(name(f)), Math.Max(12, width - 10 - Math.Min(where.Length, width / 2)));
            canvas.Text(left + 3, y, title, index == _chosen ? Theme.Bright : Theme.Text, back);
            canvas.Text(left + 5 + title.Length, y, Canvas.Fit(Canvas.Clean(where), width - 8 - title.Length), Theme.Dim, back);
            canvas.Text(left + 5, y + 1, Canvas.Fit(f.Excerpt.Length == 0 ? "" : (f.IsYou ? "» " : "« ") + Canvas.Clean(f.Excerpt), width - 8), f.IsYou ? Theme.Magenta : Theme.Dim, back);
            hits.Add(new Hit(left + 2, y, width - 4, 2, new Target(Act.Popup, null, index)));
        }
        Buttons(canvas, state, hits, left + 3, top + height - 2, width - 6, (IsNew || found.Count == 0 ? "Enter search" : "Enter open", Go), ("Esc close", Close));
    }

    /// <summary>What's typed hasn't been searched for yet.</summary>
    private bool IsNew => _text.Text.Trim() != _searched;

    public override void Handle(KeyInput key)
    {
        switch (key.Key)
        {
            case Key.Enter: Click(Go); break;
            case Key.Escape: Click(Close); break;
            case Key.Up: Wheel(-1); break;
            case Key.Down: Wheel(1); break;
            case Key.PageUp: Wheel(-8); break;
            case Key.PageDown: Wheel(8); break;
            default: _text.Handle(key); break;
        }
    }

    public override void Wheel(int by) => _chosen = Math.Clamp(_chosen + by, 0, Math.Max(0, (_found?.Count ?? 0) - 1));

    public override void Click(int index)
    {
        if (index == Close)
        {
            _cancel.Cancel();
            Closed = true;
        }
        else if (index == Go && IsNew)
        {
            if (_searching is not null)
                return;
            var text = _searched = _text.Text.Trim();
            _found = null;
            _searching = Task.Run(() => search(text, _cancel.Token));
        }
        else if (_searching is null && _found is { Count: > 0 } found)
        {
            Closed = true;
            open(found[index == Go ? _chosen : index]);
        }
    }
}
