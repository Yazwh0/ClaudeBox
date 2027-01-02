using Claudebox.Launch;
using Claudebox.Live;
using Claudebox.Registry;
using Claudebox.Terminal;

namespace Claudebox.Dashboard;

/// <summary>Draws the dashboard, in the style of a 1990s demo scene .nfo, and says what can be clicked where.</summary>
internal static class DashboardView
{
    private const int MinWidth = 44, MinHeight = 10;

    public static List<Hit> Draw(Canvas canvas, DashboardState state)
    {
        List<Hit> hits = [];
        if (canvas.Width < MinWidth || canvas.Height < MinHeight)
        {
            canvas.Text(0, 0, Canvas.Fit($"Make me bigger ({MinWidth}x{MinHeight})", canvas.Width), Theme.Hot);
            return hits;
        }

        var width = canvas.Width - 2;
        var left = (canvas.Width - width) / 2;

        var top = Header(canvas, state, left, width);
        var bottom = canvas.Height - 1;
        if (state.Message is { } message)
            canvas.Text(left, bottom, Canvas.Fit(Canvas.Clean(message), width), state.MessageIsError ? Theme.Error : Theme.Good);
        else if (state.NewVersion is { } version)
            canvas.Text(left, bottom, Canvas.Fit($"cb {version} is out. To update: {Updates.Command}", width), Theme.Dim);
        bottom -= 2;
        Buttons(canvas, state, hits, left, width, bottom, banner: top > 1);

        // The details only get room the list doesn't need.
        const int details = 6, moreDetails = 11;
        var listRows = state.Rows.Count + (Divider(state) > 0 ? 1 : 0);
        var spare = bottom - top - 3;
        if (spare - details >= Math.Min(listRows, 6))
        {
            var height = spare - moreDetails >= listRows ? moreDetails : details;
            bottom -= height + 1;
            Details(canvas, state, hits, left, width, bottom + 1, height);
        }
        List(canvas, state, hits, left, width, top, bottom - 1);

        if (state.Popup is { } popup)
        {
            hits.Clear();
            popup.Draw(canvas, state, hits);
        }
        else if (state.Form is { } form)
        {
            // Nothing behind the box can be clicked.
            hits.Clear();
            Form(canvas, form, state, hits);
        }
        return hits;
    }

    /// <summary>The logo over some clouds if there's room, or one line if not. Returns the row after it.</summary>
    private static int Header(Canvas canvas, DashboardState state, int left, int width)
    {
        if (canvas.Height < 26 || Logo.Name(state.Now, width - 2) is not { } name)
        {
            Rule(canvas, left, 0, width, "ClaudeBox", Summary(state));
            return 1;
        }

        Clouds(canvas, 0, Logo.Rows + 2, state.CloudFrame);
        Logo.Draw(canvas, name, (canvas.Width - Logo.Width(name)) / 2, 1, state.Frame);
        Rule(canvas, left, Logo.Rows + 2, width, "sessions", Summary(state));
        return Logo.Rows + 3;
    }

    private static void Clouds(Canvas canvas, int top, int rows, int frame)
    {
        var t = frame * 0.06;
        for (var y = 0; y < rows; y++)
        {
            for (var x = 0; x < canvas.Width; x++)
            {
                var v = Math.Sin(x * 0.11 + t) + Math.Sin(y * 0.55 - t * 0.8) + Math.Sin((x + y * 2) * 0.07 + t * 0.5);
                v = (v + 3) / 6;
                // Fades out towards the list.
                v *= 1 - y / (double)rows * 0.6;
                // In steps, so most cells stay the same from one frame to the next.
                var shade = " ░░▒▒▓"[(int)Math.Clamp(v * 7 - 1, 0, 5)];
                var colour = Rgb.Lerp(new(26, 16, 52), new(74, 34, 122), Math.Round(v * 8) / 8);
                canvas.Put(x, top + y, shade, colour);
            }
        }
    }

    private static List<(string Text, Rgb Colour)> Summary(DashboardState state)
    {
        var live = state.Rows.Count(r => r.Alive);
        var working = state.Rows.Count(r => r.Alive && SessionStatus.IsWorking(r.Status));
        var needsYou = state.Rows.Count(r => r.Alive && SessionStatus.NeedsYou(r.Status));
        List<(string, Rgb)> parts = [($"{live} running", Theme.Cyan)];
        if (working > 0)
            parts.Add(($"{working} working", Theme.Good));
        if (needsYou > 0)
            parts.Add(($"{needsYou} need{(needsYou == 1 ? "s" : "")} you", Pulse(Theme.Hot, state)));

        var (fiveHour, week) = Usage.Limits(state.Usage.Values, state.Now);
        Add("5h", fiveHour);
        Add("week", week);
        return parts;

        void Add(string name, Limit? limit)
        {
            if (limit is not null)
                parts.Add(($"{name} {limit.Used:0}%", limit.Used >= 95 ? Theme.Error : limit.Used >= 80 ? Theme.Hot : Theme.Dim));
        }
    }

    /// <summary>▓▒░ title ░▒▓▄▄▄▄▄▄ part · part ▄▄</summary>
    private static void Rule(Canvas canvas, int left, int y, int width, string title, List<(string Text, Rgb Colour)>? parts = null)
    {
        canvas.Fill(left, y, width, 1, Theme.Back);
        for (var x = 0; x < width; x++)
            canvas.Put(left + x, y, '▄', Rgb.Lerp(Theme.Ramp(x / (double)width), Theme.Back, 0.55));
        canvas.Text(left, y, "▓▒░", Theme.Cyan);
        canvas.Text(left + 3, y, $" {title} ", Theme.Bright);
        canvas.Text(left + 5 + title.Length, y, "░▒▓", Rgb.Lerp(Theme.Cyan, Theme.Violet, 0.4));

        if (parts is null)
            return;
        var length = parts.Sum(p => p.Text.Length) + (parts.Count - 1) * 3 + 2;
        var at = left + width - length - 2;
        if (at < left + title.Length + 9)
            return;
        canvas.Put(at++, y, ' ', Theme.Back);
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                canvas.Text(at, y, " · ", Theme.Dim);
                at += 3;
            }
            canvas.Text(at, y, parts[i].Text, parts[i].Colour);
            at += parts[i].Text.Length;
        }
        canvas.Put(at, y, ' ', Theme.Back);
    }

    /// <summary>How many running sessions there are above ones that aren't, or 0 if there's only one kind.</summary>
    private static int Divider(DashboardState state)
    {
        var live = state.Rows.Count(r => r.Alive);
        return live == state.Rows.Count ? 0 : live;
    }

    private static void List(Canvas canvas, DashboardState state, List<Hit> hits, int left, int width, int top, int bottom)
    {
        if (state.Rows.Count == 0)
        {
            canvas.Text(left + 4, top + 1, "No sessions yet. Press N to start one.", Theme.Dim);
            return;
        }

        List<(Column, int)> columns =
        [
            (Column.Name, Widest(r => Canvas.Clean(r.Session.Name).Length + Extras(r))),
            (Column.Work, Widest(r => r.Session.Work?.Length ?? 0)),
            (Column.Status, Math.Max(7, Widest(r => r.Status.Length))),
            (Column.For, 4),
        ];
        if (state.Rows.Any(r => Context(r) is not null))
            columns.Add((Column.Context, 7));
        if (Widest(r => Background(r).Length) is var backgroundWidth and > 0)
            columns.Add((Column.Background, Math.Max(10, backgroundWidth)));
        if (state.Rows.Any(r => r.Expiry is not null))
            columns.Add((Column.Expires, 7));
        if (Widest(r => r.Session.About?.Length ?? 0) is var aboutWidth and > 0)
            columns.Add((Column.About, Math.Clamp(aboutWidth, 5, 50)));
        if (Widest(r => Issue(r).Length) is var issueWidth and > 0)
            columns.Add((Column.Issue, Math.Clamp(issueWidth, 5, 30)));
        if (Widest(r => Branch(r).Length) is var branchWidth and > 0)
            columns.Add((Column.Branch, Math.Max(6, branchWidth)));
        if (Widest(r => Facts(r)?.PullRequest?.Short.Length ?? 0) is var prWidth and > 0)
            columns.Add((Column.Pr, prWidth));
        columns.Add((Column.Folder, Math.Max(6, Widest(r => r.Session.Folder.Length))));
        var slots = Grid.Place(columns, state.Widths, width - 9 - 4);
        state.Slots = slots;

        canvas.Text(left + 3, top, "#", Theme.Faint);
        foreach (var slot in slots)
            canvas.Text(left + 9 + slot.X, top, Canvas.Fit(slot.Column.ToString().ToLowerInvariant(), slot.Width), Theme.Faint);
        var headings = top++;

        var divider = Divider(state);
        // Lines are the rows with the divider (null) among them.
        List<SessionRow?> lines = [.. state.Rows];
        if (divider > 0)
            lines.Insert(divider, null);
        var visible = Math.Max(1, bottom - top + 1);
        var selected = lines.FindIndex(r => r is not null && r.Session.Id == state.SelectedId);
        if (selected >= 0)
            state.Scroll = Math.Clamp(state.Scroll, selected - visible + 1, selected);
        state.Scroll = Math.Clamp(state.Scroll, 0, Math.Max(0, lines.Count - visible));

        for (var i = 0; i < visible && state.Scroll + i < lines.Count; i++)
        {
            var y = top + i;
            if (lines[state.Scroll + i] is not { } row)
            {
                canvas.Text(left + 3, y, "░░▒ not running ", Theme.Faint);
                for (var x = left + 19; x < left + width - 3; x += 2)
                    canvas.Put(x, y, '·', Theme.Faint);
                continue;
            }

            var session = row.Session;
            var workColour = Rgb.Parse(session.Colour);
            var isSelected = session.Id == state.SelectedId;
            if (isSelected)
                Bar(canvas, left, y, width, workColour ?? Theme.Violet);

            var needsYou = row.Alive && SessionStatus.NeedsYou(row.Status);
            var statusColour = Theme.Status(row.Status);
            if (isSelected)
                statusColour = Rgb.Lerp(statusColour, Theme.Bright, 0.6); // to stand out from the bar
            else if (needsYou || row.Alive && SessionStatus.IsWorking(row.Status))
                statusColour = Pulse(statusColour, state);
            var dim = isSelected ? Theme.Text : Theme.Dim;

            canvas.Text(left + 2, y, $"{row.Number,2}", dim);
            canvas.Text(left + 6, y, Icon(row), statusColour);
            hits.Add(new Hit(left, y, width, 1, new Target(Act.Open, session.Id)));
            foreach (var slot in slots)
                Value(row, slot.Column, left + 9 + slot.X, y, slot.Width, isSelected, statusColour, dim);
        }

        // The edges to drag. The one you're on shows all the way down.
        foreach (var slot in slots)
        {
            var x = left + 9 + slot.X + slot.Width;
            var target = new Target(Act.Resize, null, (int)slot.Column);
            var hovered = state.Hover == target;
            canvas.Put(x, headings, '│', hovered ? Theme.Magenta : Theme.Faint);
            if (hovered)
                for (var y = top; y < top + Math.Min(visible, lines.Count); y++)
                    canvas.Put(x, y, '│', Theme.Magenta);
            hits.Add(new Hit(x - 1, headings, 3, 1, target));
        }

        if (state.Scroll > 0)
            canvas.Put(left + width - 1, top, '▲', Theme.Magenta);
        if (state.Scroll + visible < lines.Count)
            canvas.Put(left + width - 1, top + visible - 1, '▼', Theme.Magenta);

        int Widest(Func<SessionRow, int> length) => state.Rows.Max(length);
        FolderFacts? Facts(SessionRow row) => state.Folders.GetValueOrDefault(row.Session.Folder);
        string Branch(SessionRow row) => Facts(row) is { } facts ? Canvas.Clean(facts.Branch + facts.Git?.Marks) : "";
        string Issue(SessionRow row) => row.Session.Issue is { } issue ? Canvas.Clean(IssueLink.Short(issue)) : "";
        int? Context(SessionRow row) => state.Usage.GetValueOrDefault(row.Session.Id)?.Context;

        void Value(SessionRow row, Column column, int x, int y, int room, bool isSelected, Rgb statusColour, Rgb dim)
        {
            var session = row.Session;
            switch (column)
            {
                case Column.Name:
                    var text = Canvas.Fit(Canvas.Clean(session.Name), room - Extras(row));
                    canvas.Text(x, y, text, isSelected ? Theme.Bright : row.Alive ? Theme.Text : Theme.Dim);
                    x += text.Length + (text.Length > 0 ? 1 : 0);
                    if (session.Locked)
                        canvas.Put(x, y, '§', isSelected ? Theme.Bright : Theme.Hot);
                    break;
                case Column.Work:
                    Put(Canvas.Clean(session.Work ?? ""), isSelected ? Theme.Text : Visible(Rgb.Parse(session.Colour) ?? dim, row.Alive));
                    break;
                case Column.Status:
                    Put(row.Status, statusColour);
                    break;
                case Column.For:
                    Put(Since(row, state.Now), dim);
                    break;
                case Column.Context when Context(row) is { } context:
                    Put($"{context}%", isSelected ? Theme.Bright : context >= 75 ? Theme.Hot : dim);
                    break;
                case Column.Background:
                    Put(Background(row), isSelected ? Theme.Bright : Theme.Good);
                    break;
                case Column.Expires when row.Expiry is { } expiry:
                    Put(expiry.Text(state.Now), ExpiryColour(expiry, state.Now) ?? dim);
                    break;
                case Column.About:
                    Put(Canvas.Clean(session.About ?? ""), isSelected ? Theme.Bright : row.Alive ? Theme.Text : Theme.Dim);
                    break;
                case Column.Issue when Issue(row) is { Length: > 0 } issue:
                    var open = new Target(Act.OpenIssue, session.Id);
                    Put(issue, state.Hover == open ? Theme.Magenta : isSelected ? Theme.Bright : row.Alive ? Theme.Cyan : dim);
                    hits.Add(new Hit(x, y, Math.Min(issue.Length, room), 1, open));
                    break;
                case Column.Branch:
                    // Amber when another running session could be changing the same files.
                    Put(Branch(row), row.Alive && Facts(row) is { Sessions.Count: > 1 } ? Theme.Hot : dim);
                    break;
                case Column.Pr when Facts(row)?.PullRequest is { } pullRequest:
                    Put(pullRequest.Short, isSelected ? Theme.Bright : ChecksColour(pullRequest) ?? dim);
                    break;
                case Column.Folder:
                    canvas.Text(x, y, Canvas.Fit(Canvas.Clean(session.Folder), room, fromStart: true), dim);
                    break;
            }

            void Put(string value, Rgb colour) => canvas.Text(x, y, Canvas.Fit(value, room), colour);
        }
    }

    /// <summary>Amber in the last week and red in the last two days or once it's gone, else null.</summary>
    private static Rgb? ExpiryColour(Expiry expiry, DateTimeOffset now) =>
        expiry.At is not { } at || at < now.AddDays(2) ? Theme.Error : at < now.AddDays(7) ? Theme.Hot : null;

    private static Rgb? ChecksColour(PullRequest pullRequest) => !pullRequest.IsOpen ? null : pullRequest.Checks switch
    {
        Checks.Failed => Theme.Error,
        Checks.Running => Theme.Hot,
        Checks.Passed => Theme.Good,
        _ => null,
    };

    /// <summary>Room for a locked session's mark after its name.</summary>
    private static int Extras(SessionRow row) => row.Session.Locked ? 2 : 0;

    private static string Background(SessionRow row) => row.Alive ? BackgroundTask.Summary(row.Session) : "";

    /// <summary>The highlight: solid at the left, breaking up into dither at the right.</summary>
    private static void Bar(Canvas canvas, int left, int y, int width, Rgb colour)
    {
        for (var x = 0; x < width; x++)
            canvas.Put(left + x, y, ' ', Theme.Text, Rgb.Lerp(Rgb.Lerp(colour, Theme.Back, 0.45), Theme.Back, x / (double)width * 0.75));
        var end = canvas[left + width - 1, y].Back;
        canvas.Put(left, y, '▌', Rgb.Lerp(colour, Theme.Bright, 0.35));
        for (var i = 0; i < 3; i++)
            canvas.Put(left + width - 3 + i, y, "▓▒░"[i], end, Theme.Back);
    }

    /// <summary>Some tab colours are too dark to read as text on black.</summary>
    private static Rgb Visible(Rgb colour, bool alive)
    {
        var brightness = (colour.R * 0.3 + colour.G * 0.59 + colour.B * 0.11) / 255;
        colour = brightness < 0.45 ? Rgb.Lerp(colour, Theme.Bright, 0.45 - brightness) : colour;
        return alive ? colour : Rgb.Lerp(colour, Theme.Back, 0.4);
    }

    /// <summary>The icons in the tab titles, but for the cog, which terminals draw as an oversized emoji.</summary>
    private static string Icon(SessionRow row) =>
        row.Status == SessionStatus.Command ? "¤" : TerminalTitle.Icon(row.Status) ?? (row.Alive ? "■" : row.Status == SessionStatus.Interrupted ? "↯" : "✕");

    /// <summary>How long a running session has had its status, or since another was last active.</summary>
    internal static string Since(SessionRow row, DateTimeOffset now) =>
        TimeText.Ago((row.Alive ? row.StatusAt : null) ?? row.Session.LastActiveAt, now) switch
        {
            "just now" => "now",
            var ago when ago.EndsWith(" ago") => ago[..^4],
            var date => date[2..],
        };

    /// <summary>Fades in and out while the animation plays, and stays bright when it stops.</summary>
    private static Rgb Pulse(Rgb colour, DashboardState state) =>
        state.Animating ? Rgb.Lerp(colour, Theme.Back, 0.25 + 0.25 * Math.Sin(state.Frame * 0.5)) : colour;

    private static void Details(Canvas canvas, DashboardState state, List<Hit> hits, int left, int width, int top, int height)
    {
        if (state.Selected is not { } row)
            return;
        var s = row.Session;
        var inner = width - 4;
        Box(canvas, left, top, width, height, Canvas.Fit(Canvas.Clean(s.About is null ? s.Name : $"{s.Name}: {s.About}"), inner - 6), Rgb.Parse(s.Colour) ?? Theme.Violet);

        var folder = state.Folders.GetValueOrDefault(s.Folder);
        var branch = folder?.Git?.Sentence ?? folder?.Branch;
        canvas.Text(left + 2, top + 1, Canvas.Fit(Canvas.Clean(s.Folder + (branch is null ? "" : $" ({branch})")), inner, fromStart: true), Theme.Text);
        var facts = (s.Locked ? "§ locked · " : "") + $"active {TimeText.Ago(s.LastActiveAt, state.Now)} · started {TimeText.Ago(s.CreatedAt, state.Now)}"
            + (state.Usage.GetValueOrDefault(s.Id) is { Context: { } context } usage ? $" · context {context}%{(usage.ContextSize is { } size ? $" of {size / 1000}k" : "")}" : "")
            + (row.Alive ? $" · pid {s.Pid}" : "") + $" · {s.SessionId}";
        var factsAt = 0;
        if (s.Issue is { } issue)
        {
            var target = new Target(Act.OpenIssue, null, ButtonIndex - 1);
            var link = Canvas.Fit(Canvas.Clean(IssueLink.Short(issue)), inner / 2);
            canvas.Text(left + 2, top + 2, link, state.Hover == target ? Theme.Bright : Theme.Cyan);
            hits.Add(new Hit(left + 2, top + 2, link.Length, 1, target));
            factsAt = link.Length;
            facts = " · " + facts;
        }
        canvas.Text(left + 2 + factsAt, top + 2, Canvas.Fit(facts, inner - factsAt), Theme.Dim);

        if (row.Alive && s.Background.Count > 0)
            canvas.Text(left + 2, top + height - 1, $" {Canvas.Fit(Canvas.Clean("running: " + string.Join(" · ", s.Background)), inner - 6)} ", Theme.Good, Theme.Back);
        if (row.Expiry is { } expiry)
            canvas.Text(left + 2, top + height - 1, $" {Canvas.Fit(expiry.Sentence(state.Now), inner - 6)} ", ExpiryColour(expiry, state.Now) ?? Theme.Dim, Theme.Back);

        var y = top + 3;
        var end = top + height - 1;
        var others = row.Alive && folder is not null ? folder.Sessions.Where(n => n != s.Name).ToList() : [];
        if (others.Count > 0)
            canvas.Text(left + 2, y++, Canvas.Fit(Canvas.Clean($"{string.Join(" and ", others)} {(others.Count == 1 ? "is" : "are")} working on the same files"), inner), Theme.Hot);
        if (folder?.PullRequest is { } pullRequest && end - y > 1)
            canvas.Text(left + 2, y++, Canvas.Fit(Canvas.Clean(pullRequest.Sentence), inner), ChecksColour(pullRequest) ?? Theme.Dim);

        if (state.Asking is { } ask)
        {
            canvas.Text(left + 2, y, "?", Theme.Hot);
            foreach (var line in Canvas.Wrap(Canvas.Clean((ask.IsQuestion ? "" : ask.Tool + ": ") + string.Join(' ', ask.Lines())), inner - 2, end - y))
                canvas.Text(left + 4, y++, line, Theme.Hot);
            return;
        }

        // Yours gets up to a third of the room, and Claude's the rest.
        Said("»", Theme.Magenta, state.LastPrompt, Theme.Text, state.LastReply is null ? end - y : (end - y) / 3);
        // Without the commonest Markdown, as it's shown plain.
        Said("«", Theme.Cyan, state.LastReply?.Replace("**", "").Replace("`", ""), Theme.Dim, end - y);

        void Said(string mark, Rgb markColour, string? text, Rgb colour, int lines)
        {
            if (text is null)
                return;
            var wrapped = Canvas.Wrap(Canvas.Clean(text), inner - 2, Math.Max(1, lines));
            if (wrapped.Count > 0)
                canvas.Text(left + 2, y, mark, markColour);
            foreach (var line in wrapped)
                canvas.Text(left + 4, y++, line, colour);
        }
    }

    internal static void Box(Canvas canvas, int left, int top, int width, int height, string title, Rgb colour)
    {
        canvas.Fill(left, top, width, height, Theme.Back);
        Rgb Edge(int x) => Rgb.Lerp(Rgb.Lerp(colour, Theme.Back, 0.3), Theme.Faint, x / (double)width);
        for (var x = 0; x < width; x++)
        {
            canvas.Put(left + x, top, '▀', Edge(x));
            canvas.Put(left + x, top + height - 1, '▄', Edge(x));
        }
        for (var y = top; y < top + height; y++)
        {
            canvas.Put(left, y, '█', Edge(0));
            canvas.Put(left + width - 1, y, '█', Edge(width));
        }
        canvas.Text(left + 2, top, $" {title} ", Theme.Bright);
    }

    private static void Buttons(Canvas canvas, DashboardState state, List<Hit> hits, int left, int width, int y, bool banner)
    {
        var x = left;
        if (state.Removing is { } removing)
        {
            var question = Canvas.Fit($"Forget '{Canvas.Clean(removing.Session.Name)}'? Its transcript is kept.", width - 20);
            canvas.Text(x, y, question, Theme.Hot);
            x += question.Length + 2;
            Button("Y", "yes", Act.Yes);
            Button("N", "no", Act.No);
            return;
        }

        var short_ = width < 160;
        Button("Enter", state.Selected is { Alive: false } ? "resume" : "switch", Act.Open, state.SelectedId);
        if (state.Asking is not null)
            Button("Y", "answer", Act.Answer);
        if (state.Rows.Any(r => r.Alive && SessionStatus.NeedsYou(r.Status)))
            Button("G", short_ ? "next" : "go to next", Act.Next);
        if (state.Selected is { Alive: true })
            Button("S", short_ ? "send" : "send prompt", Act.Send);
        if (state.Selected?.Session.TranscriptPath is not null)
            Button("V", short_ ? "read" : "read back", Act.Read);
        if (state.Selected?.Session.Issue is not null)
            Button("O", short_ ? "issue" : "open issue", Act.OpenIssue);
        Button("N", short_ ? "new" : "new session", Act.New);
        Button("/", "search", Act.Search);
        if (state.Rows.Any(r => r.Status == SessionStatus.Interrupted))
            Button("R", short_ ? "restore" : "restore interrupted", Act.Restore);
        if (state.Selected is { Alive: false, Session.Locked: false })
            Button("D", "forget", Act.Remove);
        if (state.Selected is not null)
            Button("E", "edit", Act.Edit);
        if (state.Selected is { } chosen)
            Button("L", chosen.Session.Locked ? "unlock" : "lock", Act.Lock);
        Button("A", state.ShowAll ? "recent" : "all", Act.ToggleAll);
        Button("Q", "quit", Act.Quit);
        // Last, as it matters least if there isn't room.
        if (banner)
            Button("C", state.Clouds ? "stop clouds" : "move clouds", Act.ToggleClouds);

        void Button(string key, string label, Act act, string? id = null)
        {
            var length = key.Length + label.Length + 4;
            if (x + length > left + width)
                return;
            // The row and the Enter button both open the session, so only the button lights up for itself.
            var hovered = state.Hover.Act == act && state.Hover.Index == ButtonIndex;
            var back = hovered ? Theme.Magenta : Theme.Shadow;
            canvas.Text(x, y, $" {key} ", hovered ? Theme.Bright : Theme.Cyan, back);
            canvas.Text(x + key.Length + 2, y, $"{label} ", hovered ? Theme.Bright : Theme.Text, back);
            canvas.Put(x + length - 1, y, '▒', back);
            hits.Add(new Hit(x, y, length - 1, 1, new Target(act, id, ButtonIndex)));
            x += length + 1;
        }
    }

    internal const int ButtonIndex = -1;

    private static void Form(Canvas canvas, NewSessionForm form, DashboardState state, List<Hit> hits)
    {
        var width = Math.Min(72, canvas.Width - 4);
        const int height = 13;
        var left = (canvas.Width - width) / 2;
        var top = Math.Max(0, (canvas.Height - height) / 2);
        // A drop shadow, as it should be.
        for (var y = top + 1; y <= top + height; y++)
            for (var x = left + 2; x < left + width + 2; x++)
                if (x < canvas.Width && y < canvas.Height)
                    canvas.Put(x, y, canvas[x, y].Char, Theme.Faint, new(3, 3, 6));
        Box(canvas, left, top, width, height, "new session", Theme.Magenta);

        const int label = 9;
        var x0 = left + 3 + label;
        var fieldWidth = width - label - 6;
        Field(NewSessionForm.NameField, top + 2, "name", form.Name, form.DefaultName);
        Field(NewSessionForm.AboutField, top + 3, "about", form.About, "what it's for, if you like");
        Field(NewSessionForm.IssueField, top + 4, "issue", form.Issue, "a link, owner/repo#12 or #12, if there is one");
        Field(NewSessionForm.FolderField, top + 5, "folder", form.Folder);

        // Folders already in use, a click away.
        var at = x0;
        for (var i = 0; i < form.Folders.Count; i++)
        {
            var folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(form.Folders[i])) is { Length: > 0 } n ? n : form.Folders[i];
            if (!Chip(top + 6, Canvas.Clean(folder), new Target(Act.FormFolder, null, i), false, Theme.Dim))
                break;
        }

        canvas.Text(left + 3, top + 8, "work", form.Field == NewSessionForm.WorkField ? Theme.Cyan : Theme.Dim);
        at = x0;
        // Start from later on if the chosen one wouldn't fit.
        var first = 0;
        while (first < form.WorkIndex && form.Works.Skip(first).Take(form.WorkIndex - first + 1).Sum(w => w.Length + 3) > fieldWidth)
            first++;
        for (var i = first; i < form.Works.Count; i++)
        {
            var colour = Rgb.Parse(state.WorkColours.GetValueOrDefault(form.Works[i])) ?? Theme.Text;
            if (!Chip(top + 8, Canvas.Clean(form.Works[i]), new Target(Act.FormWork, null, i), i == form.WorkIndex, Visible(colour, true)))
                break;
        }

        canvas.Text(left + 3, top + 9, "copy", form.Field == NewSessionForm.WorktreeField ? Theme.Cyan : Theme.Dim);
        at = x0;
        Chip(top + 9, $"[{(form.Worktree ? "x" : " ")}] its own copy of the repository ({(form.IsInUse ? "it's in use" : "a git worktree")})", new Target(Act.FormWorktree),
            form.Field == NewSessionForm.WorktreeField, form.Field == NewSessionForm.WorktreeField ? Theme.Cyan : Theme.Text);

        at = x0;
        Chip(top + 11, "Enter start", new Target(Act.FormStart), false, Theme.Cyan, Theme.Shadow);
        Chip(top + 11, "Esc cancel", new Target(Act.FormCancel), false, Theme.Text, Theme.Shadow);
        if (form.Error is { } error)
            canvas.Text(at + 1, top + 11, Canvas.Fit(Canvas.Clean(error), left + width - 3 - at), Theme.Error);

        void Field(int index, int y, string name, TextField field, string placeholder = "")
        {
            var active = form.Field == index;
            canvas.Text(left + 3, y, name, active ? Theme.Cyan : Theme.Dim);
            var back = active ? new Rgb(40, 30, 70) : new Rgb(24, 20, 40);
            canvas.Fill(x0, y, fieldWidth, 1, back);
            // Scrolls sideways to keep the cursor in view.
            var from = Math.Max(0, field.Cursor - fieldWidth + 1);
            var text = field.Text[from..];
            canvas.Text(x0, y, Canvas.Clean(text.Length > fieldWidth ? text[..fieldWidth] : text), Theme.Bright, back);
            if (field.Text.Length == 0)
                canvas.Text(x0, y, Canvas.Fit(Canvas.Clean(placeholder), fieldWidth), Theme.Dim, back);
            if (active)
            {
                var cursor = x0 + field.Cursor - from;
                canvas.Put(cursor, y, canvas[cursor, y].Char, Theme.Back, Theme.Cyan);
            }
            hits.Add(new Hit(left + 3, y, width - 6, 1, new Target(Act.FormField, null, index)));
        }

        bool Chip(int y, string text, Target target, bool chosen, Rgb colour, Rgb? back = null)
        {
            var length = text.Length + 2;
            if (at + length > left + width - 2)
                return false;
            var hovered = state.Hover == target;
            var background = hovered ? Theme.Magenta : chosen ? colour : back ?? Theme.Back;
            canvas.Text(at, y, $" {text} ", hovered ? Theme.Bright : chosen ? Theme.Back : colour, background);
            hits.Add(new Hit(at, y, length, 1, target));
            at += length + 1;
            return true;
        }
    }
}
