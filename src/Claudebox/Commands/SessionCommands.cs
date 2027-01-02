using Claudebox.Launch;
using Claudebox.Live;
using Claudebox.Registry;
using Claudebox.Terminal;

namespace Claudebox.Commands;

internal sealed record NewOptions(
    string Name,
    DirectoryInfo? Dir,
    string? Work,
    string? Colour,
    bool Here,
    string[] ClaudeArgs,
    ClashAction? OnClash,
    string? RenamePattern,
    bool Worktree = false,
    string? About = null,
    string? Issue = null);

/// <summary>What `cb restore` does with sessions whose Claude transcript has gone.</summary>
internal enum MissingAction { Fresh, Skip, Remove }

internal static class SessionCommands
{
    public static MissingAction ParseMissing(string value) => value.Trim().ToLowerInvariant() switch
    {
        "fresh" => MissingAction.Fresh,
        "skip" => MissingAction.Skip,
        "remove" => MissingAction.Remove,
        _ => throw new ConfigException($"Unknown --missing action '{value}'. Use fresh, skip or remove."),
    };

    public static int New(NewOptions options)
    {
        var config = Config.Load();
        var name = NameClash.CleanName(options.Name);
        if (name.Length == 0)
            return Fail("The name can't be empty.");

        var cwd = (options.Dir ?? new DirectoryInfo(Environment.CurrentDirectory)).FullName;
        if (!Directory.Exists(cwd))
            return Fail($"Folder not found: {cwd}");

        if (options.Worktree && Git.Root(cwd) is null)
            return Fail($"A worktree needs a git repository, and this isn't in one: {cwd}");

        var issue = options.Issue is null || SessionChanges.IsCleared(options.Issue) ? null : IssueLink.Parse(options.Issue, cwd);
        if (issue is null && options.Issue is not null && !SessionChanges.IsCleared(options.Issue))
            return Fail(IssueLink.Help);

        var work = options.Work ?? config.DefaultWork;
        var workType = work is null ? null : config.FindWork(work);
        if (options.Work is not null && workType is null)
            return Fail($"Unknown work type '{options.Work}'. Configured: {string.Join(", ", config.Work.Keys)}.");
        var colour = options.Colour ?? workType?.Colour;

        var action = NameClash.Choose(options.OnClash, config.NameClash, interactive: !Console.IsInputRedirected);
        var pattern = options.RenamePattern ?? config.NameClash.RenamePattern;
        var store = SessionStore.Default;

        while (store.ReadAll() is var sessions && FindByName(sessions, name) is { } existing)
        {
            var running = ProcessLiveness.IsAlive(existing);
            var choice = action == ClashAction.Ask ? AskAboutClash(existing) : action;
            if (choice is null)
                return 1;

            if (running && choice is ClashAction.Resume or ClashAction.Replace)
            {
                if (action != ClashAction.Ask)
                    return Fail($"'{existing.Name}' is already running, so it can't be resumed or replaced.");
                Console.WriteLine($"'{existing.Name}' is already running. Pick another option.");
                continue;
            }
            if (existing.Locked && choice is ClashAction.Replace)
            {
                if (action != ClashAction.Ask)
                    return Fail(LockedMessage(existing));
                Console.WriteLine($"'{existing.Name}' is locked, so it can't be deleted. Pick another option.");
                continue;
            }

            switch (choice)
            {
                case ClashAction.Fail:
                    return Fail($"A session called '{existing.Name}' already exists. Use 'cb resume \"{existing.Name}\"' or --on-clash.");
                case ClashAction.Resume:
                    return Launch(store, config, existing, options.Here);
                case ClashAction.Replace:
                    store.Update(f => f.Sessions.RemoveAll(s => s.Id == existing.Id && !s.Locked));
                    break;
                case ClashAction.Rename:
                    var suggestion = NameClash.NextFreeName(name, pattern, sessions.Select(s => s.Name));
                    name = action == ClashAction.Ask ? NameClash.CleanName(Prompt.Ask("New name", suggestion)) : suggestion;
                    break;
            }
        }

        var record = store.Update(file =>
        {
            // Re-checked under the lock in case another cb created the same name meanwhile.
            if (FindByName(file.Sessions, name) is not null)
                return null;

            var created = new SessionRecord
            {
                Name = name,
                Cwd = cwd,
                Worktree = options.Worktree ? FreeWorktree(cwd, name, file.Sessions) : null,
                About = SessionChanges.CleanAbout(options.About),
                Issue = issue,
                Work = workType is null ? null : work,
                Colour = colour is null ? null : Colours.Validate(colour),
                Scheme = workType?.Scheme,
                ClaudeArgs = [.. options.ClaudeArgs],
            };
            file.Sessions.Add(created);
            return created;
        });

        if (record is null)
            return Fail($"A session called '{name}' was just created elsewhere.");
        if (!options.Worktree && SessionListing.Sharing(SessionListing.Rows(store.ReadAll(), all: true, DateTimeOffset.Now), record) is { Count: > 0 } sharing)
            Console.WriteLine($"Note: {string.Join(" and ", sharing.Select(s => $"'{s}'"))} {(sharing.Count == 1 ? "is" : "are")} working on the same files. " +
                              "cb new --worktree gives a session its own copy.");
        return Launch(store, config, record, options.Here);
    }

    /// <summary>A name for a worktree, from the session's, that isn't one there is already.</summary>
    internal static string FreeWorktree(string cwd, string name, IEnumerable<SessionRecord> sessions)
    {
        var clean = string.Join('-', string.Concat(name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : ' '))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        clean = clean.Length == 0 ? "session" : clean.Length > 40 ? clean[..40].TrimEnd('-') : clean;
        var taken = sessions.Select(s => s.Worktree).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var folder = Path.Combine(Git.Root(cwd) ?? cwd, ".claude", "worktrees");
        var free = clean;
        for (var n = 2; taken.Contains(free) || Directory.Exists(Path.Combine(folder, free)); n++)
            free = $"{clean}-{n}";
        return free;
    }

    /// <summary>Opens a conversation: goes to its session if cb has one, or adds it.</summary>
    public static int OpenConversation(string sessionId) =>
        SessionStore.Default.ReadAll().Find(s => s.SessionId.Equals(sessionId, StringComparison.OrdinalIgnoreCase)) is { } known
            ? Switch(known.Id)
            : Adopt(sessionId, name: null, work: null, colour: null, here: false, noOpen: false, running: false);

    /// <summary>Finds conversations by what was said in them, and offers to open one.</summary>
    public static int Search(string[] words)
    {
        const int most = 20;
        var found = ConversationSearch.Find(string.Join(' ', words));
        if (found.Count == 0)
        {
            Console.WriteLine("Nothing found.");
            return 1;
        }
        var sessions = SessionStore.Default.ReadAll();
        for (var i = 0; i < Math.Min(most, found.Count); i++)
        {
            var f = found[i];
            Console.WriteLine($"{i + 1,3}  {ConversationName(f, sessions)}  ({TimeText.Ago(f.LastWritten, DateTimeOffset.Now)}, {f.Cwd ?? "unknown folder"}, {f.SessionId[..8]})");
            if (f.Excerpt.Length > 0)
                Console.WriteLine($"     {(f.IsYou ? "you" : "Claude")}: {f.Excerpt}");
        }
        if (found.Count > most)
            Console.WriteLine($"     ... and {found.Count - most} older");
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
            return 0;

        Console.Write("Open which? (Enter for none) ");
        return int.TryParse(Console.ReadLine(), out var chosen) && chosen >= 1 && chosen <= Math.Min(most, found.Count)
            ? OpenConversation(found[chosen - 1].SessionId) : 0;
    }

    /// <summary>What to call a conversation: its session's name, or its title if cb doesn't have it.</summary>
    internal static string ConversationName(Found found, IEnumerable<SessionRecord> sessions) =>
        sessions.FirstOrDefault(s => s.SessionId.Equals(found.SessionId, StringComparison.OrdinalIgnoreCase))?.Name
        ?? Shorten(found.Title) ?? "(no title)";

    public static int Resume(string query, bool here)
    {
        var store = SessionStore.Default;
        var record = SessionResolver.Resolve(store.ReadAll(), query);

        if (ProcessLiveness.IsAlive(record))
            return Fail($"'{record.Name}' is already running (pid {record.Pid}).");

        return Launch(store, Config.Load(), record, here);
    }

    /// <summary>Goes to the tab a session is running in, or resumes it in a new one if it isn't running.</summary>
    public static int Switch(string query)
    {
        var record = SessionResolver.Resolve(SessionStore.Default.ReadAll(), query);
        if (!ProcessLiveness.IsAlive(record))
            return Resume(query, here: false);

        if (TerminalTabs.Find(TerminalTabs.All(), record.Name) is not { } tab)
            return Fail($"'{record.Name}' is running (pid {record.Pid}), but cb can't find its tab. " +
                        "It may have been started outside cb, or its tab renamed.");
        if (!TerminalTabs.Switch(tab))
            return Fail($"Windows wouldn't bring '{record.Name}' to the front.");
        return 0;
    }

    /// <summary>Goes to whichever session has needed you longest.</summary>
    public static int Next()
    {
        if (SessionListing.Next(SessionListing.Rows(SessionStore.Default.ReadAll(), all: true, DateTimeOffset.Now)) is { } next)
            return Switch(next.Session.Id);
        Console.WriteLine("Nothing needs you.");
        return 0;
    }

    /// <summary>Internal: the command a new Windows Terminal tab runs.</summary>
    public static int Run(string id)
    {
        var store = SessionStore.Default;
        var record = store.ReadAll().Find(s => s.Id == id);
        if (record is null)
            return Fail($"Unknown session id {id}.");

        return new ClaudeLauncher(store, Config.Load()).Run(record);
    }

    /// <summary>Reopens interrupted sessions; with all, or a work type, every session that isn't running (of that type).</summary>
    public static int Restore(bool all, string? work, bool newWindow, bool dryRun, MissingAction? onMissing)
    {
        var lastShutdown = SystemTimes.LastShutdown();
        var everything = all || work is not null;
        var sessions = SessionStore.Default.ReadAll();
        var closedTogether = RestorePlanner.ClosedTogether(sessions);
        var toRestore = sessions
            .Where(s => SessionFilter.MatchesWork(s, work)
                     && RestorePlanner.IsRestorable(s, everything, ProcessLiveness.IsAlive(s), lastShutdown,
                         closedTogether.Contains(s.Id)))
            .ToList();

        if (toRestore.Count == 0)
        {
            Console.WriteLine(work is not null ? $"Nothing to restore: no '{work}' sessions that aren't already running."
                : all ? "Nothing to restore: every session is already running."
                : "Nothing to restore. Use --all to reopen closed sessions too.");
            return 0;
        }

        // A session that never had a message has no transcript yet, which is fine.
        var missing = toRestore
            .Where(s => s.Status != SessionStatus.New && Transcripts.Find(s.SessionId, s.TranscriptPath) is null)
            .ToHashSet();
        foreach (var s in toRestore)
            Console.WriteLine($"  {s.Name}{(missing.Contains(s) ? " (no transcript found)" : "")}");

        if (dryRun)
            return 0;

        if (missing.Count > 0)
        {
            var choice = onMissing ?? (Console.IsInputRedirected ? MissingAction.Fresh : AskAboutMissing(missing.Count));
            switch (choice)
            {
                case null:
                    return 1;
                case MissingAction.Skip:
                    toRestore.RemoveAll(missing.Contains);
                    break;
                case MissingAction.Remove:
                    var ids = missing.Select(s => s.Id).ToHashSet();
                    var removed = SessionStore.Default.Update(f => f.Sessions.RemoveAll(s => ids.Contains(s.Id) && !s.Locked));
                    toRestore.RemoveAll(missing.Contains);
                    Console.WriteLine($"Removed {removed} session{(removed == 1 ? "" : "s")} without a transcript.");
                    SayKept(missing.Where(s => s.Locked));
                    break;
            }

            if (toRestore.Count == 0)
            {
                Console.WriteLine("Nothing else to restore.");
                return 0;
            }
        }

        WindowsTerminal.OpenTabs(toRestore, Config.Load(), newWindow || !WindowsTerminal.IsHosting);
        Console.WriteLine($"Restored {toRestore.Count} session{(toRestore.Count == 1 ? "" : "s")}.");
        return 0;
    }

    /// <summary>
    /// Lists sessions, numbered by their place in the registry (what cb resume 3 means), so
    /// filtering never renumbers them. Old exited and closed ones are left out unless all.
    /// </summary>
    public static int List(bool all, string? work, string? status, DirectoryInfo? dir, bool json)
    {
        if (status is not null && !SessionStatus.All.Contains(status, StringComparer.OrdinalIgnoreCase))
            return Fail($"Unknown status '{status}'. Use one of {string.Join(", ", SessionStatus.All)}.");

        var sessions = SessionStore.Default.ReadAll();
        var now = DateTimeOffset.Now;
        var rows = SessionListing.Rows(sessions, all || status is not null, now)
            .Where(r => SessionFilter.MatchesWork(r.Session, work)
                     && (status is null || r.Status.Equals(status, StringComparison.OrdinalIgnoreCase))
                     && (dir is null || SessionFilter.IsUnder(r.Session, dir.FullName)))
            .ToList();

        var usage = rows.ToDictionary(r => r.Number, r => r.Alive ? Usage.Of(r.Session.Id) : null);
        if (json)
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(rows.Select(r => new
            {
                number = r.Number,
                name = r.Session.Name,
                about = r.Session.About,
                issue = r.Session.Issue,
                status = r.Status,
                work = r.Session.Work,
                colour = r.Session.Colour,
                folder = r.Session.Folder,
                worktree = r.Session.Worktree,
                context = usage[r.Number]?.Context,
                locked = r.Session.Locked,
                expires = r.Expiry?.At,
                background = r.Alive ? r.Session.Background.Select(t => new { type = t.Type, description = t.Description }) : [],
                asking = r.Alive ? Asks.Pending(r.Session.Id).Select(a => new { id = a.Id, tool = a.Tool, text = string.Join('\n', a.Lines()) }) : [],
                queued = r.Alive ? Prompts.List(r.Session.Id).Count : 0,
                conversationGone = r.Expiry is { At: null },
                lastActive = r.Session.LastActiveAt,
                sessionId = r.Session.SessionId,
                id = r.Session.Id,
            }), Config.JsonOptions));
            return 0;
        }

        if (rows.Count == 0)
        {
            Console.WriteLine(sessions.Count == 0 ? "No sessions yet. Run cb to start one here, or cb new \"<name>\"."
                : work is null && status is null && dir is null ? "No recent sessions. Use --all to see older ones."
                : "No sessions match.");
            return 0;
        }

        var useColour = !Console.IsOutputRedirected;
        var anyLocked = rows.Any(r => r.Session.Locked);
        var backgroundWidth = rows.Max(r => Background(r).Length);
        var anyContext = usage.Values.Any(u => u?.Context is not null);
        var anyExpire = rows.Any(r => r.Expiry is not null);
        var aboutWidth = rows.Max(r => About(r).Length);
        var issueWidth = rows.Max(r => Issue(r).Length);
        var nameWidth = Math.Max(4, rows.Max(r => r.Session.Name.Length));
        var workWidth = Math.Max(4, rows.Max(r => r.Session.Work?.Length ?? 0));
        Console.WriteLine($"{"#",3}  {"Name".PadRight(nameWidth)}  {"Work".PadRight(workWidth)}  {"Status",-12}  {"Last active",-11}  {(anyContext ? "Context  " : "")}{(backgroundWidth > 0 ? "Background".PadRight(Math.Max(10, backgroundWidth)) + "  " : "")}{(anyExpire ? "Expires  " : "")}{(anyLocked ? "Locked  " : "")}{(aboutWidth > 0 ? "About".PadRight(Math.Max(5, aboutWidth)) + "  " : "")}{(issueWidth > 0 ? "Issue".PadRight(Math.Max(5, issueWidth)) + "  " : "")}Folder");
        foreach (var row in rows)
        {
            var (number, s, rowStatus, _) = row;
            var expires = anyExpire ? $"{row.Expiry?.Text(now) ?? "",-7}  " : "";
            var workText = (s.Work ?? "").PadRight(workWidth);
            if (useColour && s.Colour is { } colour)
                workText = Colours.Ansi(colour) + workText + Colours.Reset;

            Console.WriteLine($"{number,3}  {s.Name.PadRight(nameWidth)}  {workText}  {rowStatus,-12}  {TimeText.Ago(s.LastActiveAt, now),-11}  {(anyContext ? $"{(usage[number]?.Context is { } context ? $"{context}%" : ""),-7}  " : "")}{(backgroundWidth > 0 ? Background(row).PadRight(Math.Max(10, backgroundWidth)) + "  " : "")}{expires}{(anyLocked ? s.Locked ? "locked  " : "        " : "")}{(aboutWidth > 0 ? About(row).PadRight(Math.Max(5, aboutWidth)) + "  " : "")}{(issueWidth > 0 ? Issue(row).PadRight(Math.Max(5, issueWidth)) + "  " : "")}{s.Folder}");
        }
        if (Usage.Sentence(Usage.Limits(usage.Values, now)) is { } limits)
            Console.WriteLine($"\nYou've used {limits}.");
        return 0;

        static string About(SessionRow row) => row.Session.About is { } about ? Notifier.Cut(about, 40) : "";
        static string Issue(SessionRow row) => row.Session.Issue is { } issue ? IssueLink.Short(issue) : "";
        static string Background(SessionRow row) => row.Alive ? BackgroundTask.Summary(row.Session) : "";
    }

    /// <summary>
    /// Adds Claude sessions started outside cb: one by session ID (or prefix) or picked from this
    /// folder's recent ones, or with running, every one that's open now. A session that's
    /// already running is only added, never opened a second time; others are resumed in a tab
    /// unless noOpen.
    /// </summary>
    public static int Adopt(string? sessionId, string? name, string? work, string? colour, bool here, bool noOpen, bool running)
    {
        if (running && (sessionId is not null || name is not null))
            return Fail("--running adopts every running session, so it can't take a session ID or --name.");

        var config = Config.Load();
        work ??= config.DefaultWork;
        var workType = work is null ? null : config.FindWork(work);
        if (work is not null && workType is null)
            return Fail($"Unknown work type '{work}'. Configured: {string.Join(", ", config.Work.Keys)}.");
        var adoption = new Adoption(config, workType is null ? null : work, workType, colour);

        var store = SessionStore.Default;
        var known = store.ReadAll().Select(s => s.SessionId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var live = RunningClaude.All().ToDictionary(r => r.SessionId, StringComparer.OrdinalIgnoreCase);

        if (running)
            return AdoptRunning(store, adoption, live.Values.Where(r => !known.Contains(r.SessionId)).ToList());

        TranscriptInfo? transcript;
        if (sessionId is null)
        {
            transcript = PickTranscript(known, live);
            if (transcript is null)
                return 1;
        }
        else
        {
            var matches = Transcripts.FindByPrefix(sessionId.Trim());
            if (matches.Count == 0)
                return Fail($"No Claude session found with ID '{sessionId}'.");
            if (matches.Count > 1)
                return Fail($"'{sessionId}' matches {matches.Count} sessions. Give more of the ID.");
            transcript = Transcripts.Read(matches[0]);
        }

        var existing = store.ReadAll().FirstOrDefault(s => s.SessionId.Equals(transcript.SessionId, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            return Fail($"That session is already in cb as '{existing.Name}'. Use cb resume \"{existing.Name}\".");

        var process = live.GetValueOrDefault(transcript.SessionId);
        var cwd = transcript.Cwd ?? process?.Cwd;
        if (cwd is null)
            return Fail("The transcript doesn't say which folder the session ran in.");
        if (!Directory.Exists(cwd))
            return Fail($"The session's folder no longer exists: {cwd}");

        var record = adoption.Add(store, transcript.SessionId, cwd, transcript, name ?? process?.Name, process);
        if (record is null)
            return Fail("That session was just added to cb elsewhere.");

        if (process is not null)
        {
            Console.WriteLine($"Added '{record.Name}' ({record.Cwd}). It's open in another window, so it's been left there; " +
                              "cb resume opens it in a cb tab once you've closed it.");
            return 0;
        }

        Console.WriteLine($"Added '{record.Name}' ({record.Cwd}).");
        return noOpen ? 0 : Launch(store, adoption.Config, record, here);
    }

    private static int AdoptRunning(SessionStore store, Adoption adoption, List<RunningSession> running)
    {
        if (running.Count == 0)
        {
            Console.WriteLine("No running Claude sessions that cb doesn't already have.");
            return 0;
        }

        var added = 0;
        foreach (var process in running)
        {
            var transcript = Transcripts.Find(process.SessionId) is { } path ? Transcripts.Read(path) : null;
            var cwd = transcript?.Cwd ?? process.Cwd;
            if (cwd is null || !Directory.Exists(cwd))
            {
                Console.WriteLine($"  skipped {process.SessionId[..8]}: can't tell which folder it's in");
                continue;
            }

            if (adoption.Add(store, process.SessionId, cwd, transcript, process.Name, process) is { } record)
            {
                Console.WriteLine($"  {record.Name}  ({record.Cwd})");
                added++;
            }
        }

        Console.WriteLine($"Added {added} running session{(added == 1 ? "" : "s")}. They stay where they are; " +
                          "cb resume opens one in a cb tab once you've closed it.");
        return 0;
    }

    /// <summary>The choices that apply to every session being adopted.</summary>
    private sealed record Adoption(Config Config, string? Work, WorkType? WorkType, string? Colour)
    {
        /// <summary>Adds the record (with a free name), or returns null if cb already has the session.</summary>
        public SessionRecord? Add(SessionStore store, string sessionId, string cwd, TranscriptInfo? transcript, string? name, RunningSession? process)
        {
            var wanted = NameClash.CleanName(name ?? Shorten(transcript?.Title) ?? Config.DefaultName.Replace("{folder}", Path.GetFileName(cwd)));
            if (wanted.Length == 0)
                wanted = "Claude";
            var lastActive = transcript is null ? DateTimeOffset.Now : new DateTimeOffset(transcript.LastWritten);

            return store.Update(file =>
            {
                if (file.Sessions.Any(s => s.SessionId.Equals(sessionId, StringComparison.OrdinalIgnoreCase)))
                    return null;

                var free = FindByName(file.Sessions, wanted) is null
                    ? wanted
                    : NameClash.NextFreeName(wanted, Config.NameClash.RenamePattern, file.Sessions.Select(s => s.Name));
                // A running one keeps its process, so it shows as running and can't be opened twice.
                // cb has no hooks in it and won't see how it ends, so it isn't marked open either.
                var adopted = new SessionRecord
                {
                    Name = free,
                    Cwd = cwd,
                    SessionId = sessionId,
                    TranscriptPath = transcript?.Path,
                    Work = Work,
                    Colour = (Colour ?? WorkType?.Colour) is { } c ? Colours.Validate(c) : null,
                    Scheme = WorkType?.Scheme,
                    Status = SessionStatus.Exited,
                    Pid = process?.Pid,
                    ProcessStartedAt = process?.StartedAt,
                    LastActiveAt = lastActive,
                    ClosedAt = process is null ? lastActive : null,
                };
                file.Sessions.Add(adopted);
                return adopted;
            });
        }
    }

    /// <summary>Offers this folder's most recent Claude sessions that cb doesn't know about.</summary>
    private static TranscriptInfo? PickTranscript(HashSet<string> known, Dictionary<string, RunningSession> live)
    {
        var cwd = Environment.CurrentDirectory;
        var candidates = Transcripts.ForFolder(cwd)
            .Where(path => !known.Contains(Path.GetFileNameWithoutExtension(path)))
            .Take(9)
            .Select(Transcripts.Read)
            .ToList();

        if (candidates.Count == 0)
        {
            Console.Error.WriteLine($"No Claude sessions in {cwd} that cb doesn't already have. Give a session ID to adopt one from elsewhere.");
            return null;
        }
        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Give the session ID to adopt (there's no one to ask).");
            return null;
        }

        Console.WriteLine($"Claude sessions in {cwd}:");
        var options = candidates
            .Select((t, i) => ((char)('1' + i),
                $"{t.LastWritten:yyyy-MM-dd HH:mm}  {Shorten(t.Title) ?? "(untitled)"}  {t.SessionId[..8]}" +
                (live.ContainsKey(t.SessionId) ? "  (running)" : "")))
            .Append(('C', "Cancel"))
            .ToArray();
        var key = Prompt.Choose(options);
        return key == 'C' ? null : candidates[key - '1'];
    }

    private static string? Shorten(string? title) =>
        string.IsNullOrWhiteSpace(title) ? null : title.Length <= 50 ? title.Trim() : title[..47].Trim() + "...";

    /// <summary>`cb` on its own: a new session in this folder, named from config ("Claude", "Claude 2", ...).</summary>
    public static int Quick(bool here)
    {
        var config = Config.Load();
        return New(new NewOptions(DefaultName(config, Environment.CurrentDirectory), null, null, null, here, [], ClashAction.Rename, null));
    }

    /// <summary>The config's name for a session you don't name, before any number to make it free.</summary>
    internal static string DefaultName(Config config, string path)
    {
        var folder = new DirectoryInfo(path).Name.TrimEnd('\\', ':');
        return config.DefaultName.Replace("{folder}", folder.Length > 0 ? folder : "session");
    }

    /// <param name="retitle">
    /// Whether to change an open tab's title now. It means leaving this console for a moment, which the
    /// dashboard can't do; the tab's own cb soon puts the new name up anyway.
    /// </param>
    public static int Set(string query, SessionChanges changes, bool retitle = true)
    {
        if (changes.IsEmpty)
            return Fail("Nothing to change. Use --name, --about, --issue, --work, --colour or --scheme.");

        var config = Config.Load();
        var store = SessionStore.Default;
        var target = SessionResolver.Resolve(store.ReadAll(), query);
        if (changes.Issue is { } issue && !SessionChanges.IsCleared(issue))
        {
            if (IssueLink.Parse(issue, target.Folder) is not { } link)
                return Fail(IssueLink.Help);
            changes = changes with { Issue = link };
        }
        if (store.Update(file => changes.ApplyTo(file, target.Id, config)) is { } error)
            return Fail(error);

        var updated = store.ReadAll().Find(s => s.Id == target.Id) ?? target;
        var alive = ProcessLiveness.IsAlive(updated);
        // Windows Terminal can't recolour an open tab, but its title can change now. Adopted sessions
        // running outside cb have no cb tab to retitle.
        var hasTab = alive && changes.Name is not null && updated.ConsolePid is not null;
        var nameWaits = alive && changes.Name is not null && !hasTab;
        var coloursWait = alive && (changes.Work ?? changes.Colour ?? changes.Scheme) is not null;
        Console.WriteLine($"Updated '{updated.Name}'." +
            (nameWaits ? " Its tab changes next time it's opened."
            : coloursWait ? " Its tab's colours change next time it's opened."
            : ""));

        // Last, as it briefly leaves this console; the next hook would put the new name up anyway.
        if (hasTab && retitle)
        {
            try
            {
                TerminalTitle.SetOnConsoleOf(updated.ConsolePid!.Value, TerminalTitle.WithStatus(updated.Name, updated.Status, updated.Subagents), reattach: true);
            }
            catch (IOException e)
            {
                Log.Write($"Couldn't retitle '{updated.Name}': {e.Message}");
            }
        }
        return 0;
    }

    /// <summary>
    /// Removes one session, or in bulk: with exited, every session that was deliberately ended; with
    /// interrupted, every one that wasn't; with both, either. A work type narrows those, or on its own
    /// is every session of that type that isn't running.
    /// </summary>
    public static int Remove(string? query, bool exited, bool interrupted, string? work, bool yes,
        bool forgetTranscript)
    {
        var bulk = exited || interrupted || work is not null;
        if (query is null == !bulk)
            return Fail("Give either a session to remove, or --exited, --interrupted and/or --work.");

        var store = SessionStore.Default;
        var sessions = store.ReadAll();
        List<SessionRecord> targets;

        if (bulk)
        {
            var closedTogether = RestorePlanner.ClosedTogether(sessions);
            var matches = sessions.Where(s => SessionFilter.IsRemovable(s, ProcessLiveness.IsAlive(s), exited, work,
                closedTogether.Contains(s.Id), interrupted)).ToList();
            targets = matches.Where(s => !s.Locked).ToList();
            SayKept(matches.Where(s => s.Locked));
            if (targets.Count == 0)
            {
                if (matches.Count > 0)
                    return 0;
                Console.WriteLine(work is not null ? $"No '{work}' sessions to remove."
                    : exited && interrupted ? "No exited or interrupted sessions."
                    : interrupted ? "No interrupted sessions."
                    : "No exited sessions.");
                return 0;
            }

            foreach (var s in targets)
                Console.WriteLine($"  {s.Name}  ({ProcessLiveness.EffectiveStatus(s, closedTogether.Contains(s.Id))}, last active {s.LastActiveAt:yyyy-MM-dd HH:mm})");

            if (!yes)
            {
                if (Console.IsInputRedirected)
                    return Fail("Add --yes to remove these without asking.");
                Console.WriteLine($"Remove {targets.Count} session{(targets.Count == 1 ? "" : "s")}?");
                if (Prompt.Choose(('Y', "Yes"), ('N', "No")) != 'Y')
                    return 1;
            }
        }
        else
        {
            var record = SessionResolver.Resolve(sessions, query!);
            if (ProcessLiveness.IsAlive(record))
                return Fail($"'{record.Name}' is running. Exit it first.");
            if (record.Locked)
                return Fail(LockedMessage(record));
            targets = [record];
        }

        var ids = targets.Select(s => s.Id).ToHashSet();
        var remaining = store.Update(f =>
        {
            // Checked again in case one was locked while you were being asked.
            f.Sessions.RemoveAll(s => ids.Contains(s.Id) && !s.Locked);
            return f.Sessions;
        });
        targets.RemoveAll(t => remaining.Exists(s => s.Id == t.Id));

        var deleted = 0;
        if (forgetTranscript)
        {
            // A conversation another session has since resumed belongs to that one now.
            var inUse = remaining.SelectMany(ConversationIds).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var s in targets)
            {
                foreach (var conversation in ConversationIds(s).Where(c => !inUse.Contains(c)))
                {
                    if (Transcripts.Delete(conversation, conversation == s.SessionId ? s.TranscriptPath : null))
                        deleted++;
                }
            }
        }

        var what = targets.Count == 1 ? $"'{targets[0].Name}'" : $"{targets.Count} sessions";
        Console.WriteLine(forgetTranscript
            ? $"Removed {what} and deleted {deleted} transcript{(deleted == 1 ? "" : "s")}."
            : $"Removed {what}. Claude's transcripts are kept.");
        return 0;
    }

    /// <summary>Locks a session so nothing in cb removes it, or unlocks it.</summary>
    public static int Lock(string query, bool locked)
    {
        var store = SessionStore.Default;
        var record = SessionResolver.Resolve(store.ReadAll(), query);
        var found = store.Update(f =>
        {
            if (f.Sessions.Find(s => s.Id == record.Id) is not { } current)
                return false;
            current.Locked = locked;
            return true;
        });
        if (!found)
            return Fail("That session has just been removed.");
        Console.WriteLine(locked ? $"Locked '{record.Name}'. cb rm will leave it alone." : $"Unlocked '{record.Name}'.");
        return 0;
    }

    private static string LockedMessage(SessionRecord record) =>
        $"'{record.Name}' is locked. Use cb unlock \"{record.Name}\" first.";

    private static void SayKept(IEnumerable<SessionRecord> locked)
    {
        var names = locked.Select(s => s.Name).ToList();
        if (names.Count > 0)
            Console.WriteLine($"Kept {names.Count} locked: {string.Join(", ", names)}.");
    }

    private static MissingAction? AskAboutMissing(int count)
    {
        Console.WriteLine(count == 1
            ? "Claude's transcript for 1 session is gone, so it can't carry on where it left off."
            : $"Claude's transcripts for {count} sessions are gone, so they can't carry on where they left off.");
        return Prompt.Choose(
            ('F', "Start them as new conversations"),
            ('S', "Skip them this time"),
            ('R', "Remove them from cb"),
            ('C', "Cancel")) switch
        {
            'F' => MissingAction.Fresh,
            'S' => MissingAction.Skip,
            'R' => MissingAction.Remove,
            _ => null,
        };
    }

    private static ClashAction? AskAboutClash(SessionRecord existing)
    {
        Console.WriteLine($"A session called '{existing.Name}' already exists " +
                          $"({ProcessLiveness.EffectiveStatus(existing)}, last active {existing.LastActiveAt:yyyy-MM-dd HH:mm}, {existing.Cwd}).");
        return Prompt.Choose(
            ('R', "Resume it"),
            ('D', "Delete it and start a new one"),
            ('N', "Start a new one with a different name"),
            ('C', "Cancel")) switch
        {
            'R' => ClashAction.Resume,
            'D' => ClashAction.Replace,
            'N' => ClashAction.Rename,
            _ => null,
        };
    }

    private static IEnumerable<string> ConversationIds(SessionRecord record) =>
        record.PreviousSessionIds.Prepend(record.SessionId);

    private static SessionRecord? FindByName(IEnumerable<SessionRecord> sessions, string name) =>
        sessions.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static int Launch(SessionStore store, Config config, SessionRecord record, bool here)
    {
        if (here || !WindowsTerminal.IsHosting)
            return new ClaudeLauncher(store, config).Run(record);

        WindowsTerminal.OpenTabs([record], config);
        Console.WriteLine($"Opened '{record.Name}' in a new tab.");
        return 0;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
