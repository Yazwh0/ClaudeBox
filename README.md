# ClaudeBox

`cb` runs Claude Code sessions in named, colour-coded Windows Terminal tabs, keeps track of them, and brings back the ones that were running after a reboot.

> ClaudeBox is an independent project. It isn't affiliated with, endorsed by or supported by Anthropic. Claude and Claude Code are Anthropic's products and trademarks; ClaudeBox just runs the Claude Code you've installed. See [NOTICE](NOTICE.md).

## Install

```
dotnet tool install -g BitMagic.ClaudeBox.Cli
```

Needs the .NET 10 runtime, [Claude Code](https://code.claude.com) and Windows Terminal.

To update, run `dotnet tool update -g BitMagic.ClaudeBox.Cli` (see [Updating](#updating)).

## Quick start

```
cb                                  start a session here, in a new tab, called "Claude"
cb new "Login bug" --work hotfix    start a named session with a red tab
cb ls                               see what you've got
cb dash                             see it all on one screen, and click to switch
cb next                             go to whichever session has needed you longest
cb restore                          after a reboot, reopen what was running
```

`cb -?` shows every command with examples; `cb <command> -?` shows all of a command's options.

Sessions can be given by name, the start of a name, their number in `cb ls`, or the start of their id. Inside a session, `.` is that session. Commands that launch Claude open a new tab in the current Windows Terminal window; add `--here` to use the current tab instead. A `--here` session keeps the current tab's colours: Windows Terminal can't change a tab's colour or scheme once it's open, so only the title is set.

## Commands

### `cb`

Starts a session in the current folder, named from `defaultName` in the config (`Claude`, then `Claude 2`, ...).

| Option | |
| --- | --- |
| `--here` | Run in this tab |

### `cb new <name> [-- <claude args>]`

Starts a new named session. Anything after `--` is passed to `claude`, e.g. `cb new "Spike" -- --model opus`.

| Option | |
| --- | --- |
| `-d`, `--dir <path>` | Folder to run Claude in (default: the current folder) |
| `-w`, `--work <type>` | Work type from the config, which sets the tab colour |
| `--colour <colour>` | Tab colour, overriding the work type's (`--color` works too) |
| `--here` | Run in this tab |
| `--worktree` | Give the session its own copy of the git repository |
| `--about <text>` | A description, to remind you what it's for. Claude isn't told it |
| `--issue <issue>` | The issue it's for: a link to any tracker, `owner/repo#12`, or `#12` if the folder's `origin` is on GitHub |
| `--on-clash <action>` | If the name is taken: `ask`, `resume`, `replace`, `rename` or `fail` |
| `--resume-existing` | Same as `--on-clash resume` |
| `--replace` | Same as `--on-clash replace` |
| `--rename-pattern <p>` | Pattern for a free name, e.g. `"{name} {n}"` |

If the name is taken, `cb` asks whether to resume it, delete it and start again, or use a different name (see `nameClash` in the config).

With `--worktree`, Claude makes a git worktree for the session in `.claude/worktrees`, named after it, with its own branch, so sessions working on the same repository don't change each other's files. Resuming the session goes back to it, and when you exit, Claude asks whether to keep it. Claude only does this in a folder you've already told it you trust, so open it there once first. If you start a session without one in a checkout another session is using, cb says so.

### `cb resume <session>`

Reopens a saved session with its conversation, in its own folder. Refuses if it's already running.

| Option | |
| --- | --- |
| `--here` | Run in this tab |

### `cb dash`

Shows every session on one screen, in a new tab called Claude Dash, with what Claude is doing in each, how long it's been doing it, how full its context is, what it has running in the background, the folder, its git branch and pull request, and the last thing you and Claude said. The top line has how much of your 5 hour and weekly limits you've used. It keeps itself up to date. Running sessions come first, and any that need you stand out.

Hover over a session and click it to go to its tab, or to resume it if it isn't running. Or use the keys:

| Key | |
| --- | --- |
| Up, Down (or `K`, `J`), or its number in `cb ls` (1 to 9) | Choose a session |
| Enter | Go to its tab, or resume it |
| `Y` | See everything the session is asking, and approve, refuse or answer it (see [`cb answer`](#cb-answer-session-answer)) |
| `G` | Go to the session that has needed you longest, like `cb next` |
| `S` | Send the session a prompt, or queue one (see [`cb send`](#cb-send-session-prompt)). Pasting several lines works |
| `V` | Read back through the conversation |
| `/` | Search every conversation, and open one (see [`cb search`](#cb-search-words)) |
| `N` | Start a new session: pick its name (or leave it empty for the default), description and issue if it has them, folder (the one you ran `cb dash` in to begin with) and work type, and whether it gets its own copy of the repository, which it does unless you say otherwise if another running session is using that one |
| `R` | Reopen interrupted sessions, like `cb restore` |
| `D` | Forget a session that isn't running, after asking; its transcript is kept |
| `E` | Change the session's name, description or issue |
| `O` | Open the session's issue in your browser (or click it in the details) |
| `L` | Lock the session, or unlock it (see [`cb lock`](#cb-lock-session)); locked ones have a `§` |
| `A` | Show sessions closed more than two weeks ago too, or stop |
| `Q` or Esc | Quit |
| `C` | Make the clouds behind the banner move, or stop them |

| Option | |
| --- | --- |
| `--here` | Run in this tab |
| `--window` | Open it in a window of its own, to keep beside your sessions. Sessions you open from there still go in the window your others are in |

If it's already open, `cb dash` goes to it instead of opening another.

By the branch, `*3` is three files changed and not committed, `↑1` a commit to push and `↓1` one to pull. The branch is amber when another running session is working in the same checkout. Pull requests and their checks come from [GitHub's `gh`](https://cli.github.com), if you have it and are signed in.

To approve something you have to have seen all of it, so a long command or edit has to be scrolled to the end first.

When there's a newer cb, the bottom line says so. It asks NuGet at most once a day, which you can turn off with `cb config set checkForUpdates false`.

The columns fit what's in them. Drag the line at the right of a heading to make a column wider or narrower, and double-click it to go back to fitting. Widths are remembered (in `%APPDATA%\claudebox\dashboard.json`).

The name in the banner changes every ten minutes. It's still ClaudeBox underneath.

The clouds stay still unless you press `C`, as moving them is slow over Remote Desktop. That's remembered too.

The animation only plays while the dashboard is in front, and stops after two minutes without a key or the mouse.

### `cb switch <session>`

Goes to the tab a session is running in, in any window, or resumes it if it isn't running. cb finds the tab by its title, so it can't find one you've renamed, or a session that's still running outside cb.

### `cb next`

Goes to the session that has been waiting longest for you to approve or answer something, or that stopped on an error.

### `cb answer <session> [<answer>]`

Shows what a session is asking and answers it without going to its tab. Leave the answer off to be asked. For approval it can be `yes`, `no`, or what to do instead, which Claude is told so it can carry on; `no` on its own stops it, like pressing Esc. For a question it's the number of an option (several with commas between, where that's allowed) or your own words.

| Option | |
| --- | --- |
| `--id <id>` | Which prompt you're answering, from `cb info` or `cb ls --json`. Needed to approve something without being shown it and asked, as in a script, so you can't approve something other than what you looked at |

You can still answer in the tab as usual; whichever comes first counts.

### `cb send <session> <prompt>`

Gives a session a prompt. If Claude is busy it waits until it has finished, so you can queue several, e.g. `cb send 2 "now run the tests"`. A prompt can also be piped in, for one with several lines.

| Option | |
| --- | --- |
| `--now` | Send it even while Claude is working, to read when it can |
| `--list` | Show what's waiting to be sent |
| `--clear` | Forget what's waiting to be sent |

cb types it into the tab for you. If you're part way through writing something there, it waits until you've sent or cleared it. The queue goes when the session is closed.

`cb answer` and `cb send` refuse to run from inside Claude, so that it doesn't approve its own requests or speak for you in another session. That's there to stop it happening casually rather than as a security barrier: anything running as you could get round it.

### `cb search <words>`

Finds conversations by what you or Claude said in them, in any folder and whether or not cb knows about them, and offers to open one. All the words have to be in the same message, or in the conversation's title.

### `cb ls`

Lists sessions with their work type (in its colour), status, how long ago they were last active, how full their context is and their folder, and then how much of your limits you've used (see [Context and limits](#context-and-limits)). Each keeps its number when others are filtered out, so `cb resume 3` always means the same session.

| Option | |
| --- | --- |
| `-a`, `--all` | Include sessions closed more than two weeks ago |
| `-w`, `--work <type>` | Only sessions of this work type |
| `-s`, `--status <status>` | Only sessions with this status (see [Statuses](#statuses)), e.g. `waiting` or `interrupted` |
| `-d`, `--dir <path>` | Only sessions in this folder or one inside it (`.` for the current folder) |
| `--json` | Print the sessions as JSON, for scripts |

### `cb info <session>`

Shows everything about a session: its description and issue, its status and pid, what it's asking, how full its context is, its git branch and pull request, which other sessions are working on the same files, the conversation's title, work type, colour, folder, Claude's session ID (and earlier ones from before a `/clear`), where its transcript is, the Claude arguments it gets and where each comes from, and when it was created, last active and closed.

### `cb doctor`

Checks that everything cb needs is working: Claude and Windows Terminal can be found, the settings and sessions load, every session's folder and transcript is there, cb still understands Claude's running-session files, and nothing has gone wrong in the log in the last week. It also says whether `cb restore` runs when you log in. Exits with 1 if it finds a problem.

### `cb restore`

Reopens sessions in tabs, all in one go. On its own it reopens only sessions that were interrupted: by a reboot or shutdown, Claude or the terminal crashing, or closing the whole Windows Terminal window. Tabs you closed one at a time, and sessions you exited, stay closed.

| Option | |
| --- | --- |
| `-a`, `--all` | Reopen every session that isn't running |
| `-w`, `--work <type>` | Reopen every session of this work type that isn't running |
| `--new-window` | Open the tabs in a new window |
| `--dry-run` | Show what would be reopened without opening anything |
| `--missing <action>` | If Claude's transcript for a session is gone: `fresh` (start a new conversation), `skip` or `remove` (from cb). Without it, `cb restore` asks, or starts them fresh when there's no one to ask |

### `cb startup`

Shows whether `cb restore` runs when you log in. `cb startup enable` turns it on and `cb startup disable` turns it off. It's added to your Startup apps (the per-user Run key), and opens a new Windows Terminal window with the restored sessions as tabs. The window uses the same profile as the tabs (see [Tab profile](#tab-profile)), falling back to the one you ran `cb startup enable` from; run it again after changing it.

### `cb set <session>`

Changes a session's details. A new name shows in an open session's tab straight away; a new colour or scheme shows the next time it's opened, as Windows Terminal can't change them on an open tab.

| Option | |
| --- | --- |
| `-n`, `--name <name>` | New name |
| `--about <text>` | A description, or `none` |
| `--issue <issue>` | The issue it's for, given as for [`cb new`](#cb-new-name----claude-args), or `none` |
| `-w`, `--work <type>` | Work type; brings that type's colour and scheme |
| `--colour <colour>` | Tab colour, or `none` |
| `--scheme <scheme>` | Windows Terminal colour scheme, or `none` |

You can also do it from inside a session, where `.` is the session you're in: type `! cb set . --about "token refresh"`, or ask Claude to. The dashboard shows changes straight away, and `cb ls` shows descriptions and issues if any session has one.

Renaming a session in Claude with `/rename` renames it in cb too. If another session already has that name, it gets a number on the end.

### `cb rename <session> <new name>`

Same as `cb set <session> --name <new name>`.

### `cb rm [<session>]`

Forgets sessions. Claude's transcripts are kept unless you ask otherwise, and running and [locked](#cb-lock-session) sessions are never removed. Removing several lists them and asks first.

| Option | |
| --- | --- |
| `--exited` | Every session that was exited or closed (interrupted ones, including those closed with their window, are kept so they can be restored) |
| `--interrupted` | Every session that shows as `interrupted`; with `--exited`, both kinds |
| `-w`, `--work <type>` | Every session of this work type that isn't running; with `--exited` or `--interrupted`, only those ones |
| `-y`, `--yes` | Don't ask before removing several |
| `--forget-transcript` | Also delete Claude's transcripts of the conversation, including ones from before a `/clear` |

### `cb lock <session>`

Locks a session, so you can close it and know it'll still be there. Nothing in cb removes a locked session: `cb rm` refuses, `cb rm --exited` and the like leave it out and say so, and `cb new --replace` won't replace it. `cb ls` always lists it, however long ago it was closed. `cb unlock <session>` undoes it. It works on running sessions too.

This protects cb's record of the session, not Claude's conversation (see [Expiry](#expiry)).

### `cb adopt [<session-id>]`

Adds a Claude session that was started outside cb, then resumes it in a tab (unless it's still running somewhere else; see below). Without a session ID it lists the recent Claude sessions in this folder for you to pick from; with one (or the start of one) it finds that session in any folder. It's named after the name you gave it in Claude, or else the conversation's title.

| Option | |
| --- | --- |
| `-n`, `--name <name>` | Name for it instead of the title |
| `-w`, `--work <type>` | Work type from `config.json` |
| `--colour <colour>` | Tab colour; overrides the work type's |
| `--here` | Run in this tab instead of opening a new one |
| `--no-open` | Just add it; don't resume it now |
| `--running` | Add every Claude session that's running now, from any folder |

A session that's still running somewhere else is only added, not opened a second time. It shows as `running` in `cb ls` until you close it, then `cb resume` carries it on in a cb tab. cb finds running sessions from a file Claude Code keeps for each one (`~/.claude/sessions`); that isn't a documented file, so if a Claude update changes it, cb can't tell which outside sessions are running.

### `cb config`

Shows your settings and where the file is. Values are checked before they're saved, so a typo can't leave a config that won't load.

| Command | Description |
| --- | --- |
| `cb config set <setting> <value>` | Change a setting, e.g. `cb config set nameClash.action rename` |
| `cb config unset <setting>` | Put a setting back to its default |
| `cb config edit` | Open `config.json` in `$VISUAL`/`$EDITOR`, or whatever opens `.json` files |

To pass something to Claude in every session, such as turning on Remote Control, set `claudeArgs`:

```
cb config set claudeArgs --remote-control
cb config set claudeArgs "--remote-control --model opus"
cb config unset claudeArgs
```

Setting it replaces what was there, so give every argument you want each time. Put quotes round the whole value when there's more than one argument, and round any single argument that has spaces in it (`"--append-system-prompt \"be brief\""`). These arguments are used on every launch, including resumes and restores, and go before any you gave a session with `cb new <name> -- <claude args>`.

### Tab profile

cb's tabs open in their own Windows Terminal profile, `ClaudeBox`, so you can give them their own icon, font or background in Windows Terminal's settings. cb adds it the first time it opens a tab, as a fragment (the way apps add profiles, without touching your `settings.json`). It's hidden from the dropdown and has the Claude icon, which cb copies next to the fragment so it stays put when cb updates. The icon is Anthropic's and cb's profiles are the only thing it's used for (see [NOTICE](NOTICE.md)). cb keeps the fragment up to date; changes show once Windows Terminal restarts. Windows Terminal reads it when it next starts; until then, and whenever a profile isn't there, tabs copy the profile of the tab you run cb from. `cb doctor` shows which they get. Use `profile` to pick a different profile by name or GUID:

```
cb config set profile "My profile"               a different profile
cb work add hotfix --profile "ClaudeBox hotfix"  hotfix tabs get their own
cb config set profile none                       always copy the current tab's
cb config unset profile                          back to ClaudeBox
```

The dashboard has a profile too, `ClaudeBox Dash`, with a brighter icon so you can pick out its tab. cb adds it the first time you run `cb dash`, copying everything else from your sessions' profile, and the dashboard uses it once Windows Terminal restarts. With `profile` set to `none` it copies the current tab's like the rest.

A work type's profile comes first, then `profile`, then the current tab's; any that Windows Terminal doesn't have is skipped. Like Claude arguments, it's read each time a session opens.

### `cb work`

Lists the work types, their colours, Claude arguments, and which is the default.

| Command | Description |
| --- | --- |
| `cb work add <type> [--colour <c>] [--scheme <s>] [--claude-args "<args>"] [--profile <p>]` | Add a work type, or change one; `none` clears a colour, scheme, Claude arguments or profile |
| `cb work rm <type>` | Remove a work type (not the default one) |

Sessions keep the colour they were given, so changing a work type doesn't recolour existing sessions; use `cb set <session> --work <type>` for that. Claude arguments are different: they're read each time a session opens, so a change applies to the type's existing sessions the next time they're opened.

A work type's Claude arguments go after the global `claudeArgs` (see [`cb config`](#cb-config)) and before a session's own, so the more specific one comes last. Setting them replaces what the type had. For example:

```
cb work add research --claude-args "--permission-mode plan"     research sessions plan rather than edit
cb work add hotfix --claude-args "--model opus"                 hotfixes use Opus
cb work add query --colour teal --claude-args "--model haiku"   a new type for quick questions
cb work add hotfix --claude-args none                           back to no extra arguments
```

### `cb alias`

Lists your aliases: shortcuts for `cb` commands you use a lot. With `"c": "rm --exited --yes"`, `cb c` runs `cb rm --exited --yes`, and anything you type after the alias is added to the end.

| Command | Description |
| --- | --- |
| `cb alias add <alias> "<command>"` | Add an alias, or change one, e.g. `cb alias add c "rm --exited --yes"` |
| `cb alias rm <alias>` | Remove an alias |

An alias is one word and can't be the name of a `cb` command. Its command is what you'd type after `cb`, with quotes around parts that have spaces, and it can't use another alias.

## Statuses

| Status | Tab | |
| --- | --- | --- |
| `running` | `Name` | Claude has started |
| `waiting` | `○ Name` | Waiting for you to type |
| `idle` | `◌ Name` | Still waiting for you, a minute or more after Claude finished |
| `busy` | `● Name` | Working on a prompt |
| `command` | `⚙ Name` | Running a command |
| `editing` | `✎ Name` | Editing files |
| `compacting` | `≈ Name` | Compacting the conversation |
| `attention` | `? Name` | Needs you to approve a tool |
| `asking` | `‽ Name` | Asking you a question, or for approval of a plan |
| `failed` | `⚠ Name` | The turn stopped on an error, e.g. a rate limit |
| `exited` | `✕ Name` | You exited Claude |
| `closed` | | You closed the tab |
| `interrupted` | | Was running when Windows shut down, Claude or the terminal crashed, or its window was closed; `cb restore` brings these back |

cb sets each tab's title instead of Claude, so the tab keeps the session's name rather than Claude's title for the conversation. While Claude has subagents running, their number goes on the end, e.g. `● Name +2`. `cb ls`, `cb info` and `cb dash` also show what Claude has running in the background, e.g. `2 agents, 1 command`, and `cb info` and the dashboard say what each one is. A session can be `waiting` for you while they carry on. The hooks that run on every tool call run in the background, so they don't slow Claude down.

Most of this comes from Claude's hooks, but there isn't one for everything, such as when you approve a tool or run a `!` command. So tab titles, `cb ls`, `cb info` and `cb dash` also go by what Claude says it's doing. In sessions running outside cb, there's only what Claude says to go on.

## Notifications

Each session's own tab tells you, with a Windows notification, when Claude needs you to approve something, asks you a question, stops on an error, or finishes something that took a minute or more. The dashboard doesn't have to be open. Click it to go to the tab. You don't get one if you're already looking at that tab or deal with it within a few seconds, and it goes away once you have.

```
cb config set notify.when approval,question     only when Claude needs an answer
cb config set notify.when none                  none at all
cb config set notify.longJob 300                only say it's finished after five minutes or more
```

## Context and limits

Claude only tells its status line how full the context is and how much of your 5 hour and weekly limits is used. So if you have a status line, cb goes in front of it, keeps a copy of what it's told and passes it on; yours works as it did. If you don't have one, cb leaves it that way and can't show these. Run `/statusline` in Claude to make one, then reopen your sessions.

## Expiry

Claude Code deletes conversations you haven't used for 30 days, and locking a session in cb doesn't stop it. For each session that isn't running, `cb ls`, `cb info` and `cb dash` show how long its conversation has left, e.g. `12d`. `due` means it goes the next time Claude tidies up, and `gone` that it already has, so the session would start afresh. The dashboard shows the last week in amber and the last two days in red.

Using the session starts the countdown again. To keep conversations for longer, set `cleanupPeriodDays` in Claude's own settings (`~/.claude/settings.json`); cb reads it from there, or from the session's folder's settings if they have it. Conversations started or last continued in the Claude desktop app aren't deleted, so they show nothing.

The countdown is worked out from when the transcript last changed, which is cb's understanding of what Claude does rather than something Claude tells it.

## Config

`%APPDATA%\claudebox\config.json` is created on first run. Change it from the command line with `cb config`, `cb work` and `cb alias`, or edit it by hand (`cb config` rewrites the file, so comments you add are lost). Command-line options override it for a single command.

```json
{
  "claudePath": null,
  "claudeArgs": [],
  "defaultWork": "general",
  "profile": "ClaudeBox",
  "defaultName": "Claude",
  "checkForUpdates": true,
  "notify": { "when": "all", "longJob": 60 },
  "nameClash": { "action": "ask", "nonInteractive": "fail", "renamePattern": "{name} {n}" },
  "work": {
    "general":  {},
    "hotfix":   { "colour": "red" },
    "feature":  { "colour": "green" },
    "research": { "colour": "blue" }
  },
  "aliases": {}
}
```

| Setting | |
| --- | --- |
| `claudePath` | Full path to `claude`, if it isn't on your PATH |
| `claudeArgs` | Extra arguments for `claude` on every launch, e.g. `--remote-control` (see [`cb config`](#cb-config)) |
| `defaultName` | Name for `cb` on its own; `{folder}` is replaced with the current folder's name |
| `defaultWork` | Work type when `--work` isn't given |
| `profile` | Windows Terminal profile for cb's tabs, if it exists, or `none` (see [Tab profile](#tab-profile)) |
| `checkForUpdates` | Whether the dashboard checks once a day for a new version of cb |
| `notify.when` | Which [notifications](#notifications) you get: `all`, `none`, or any of `approval`, `question`, `failed` and `finished` with commas between |
| `notify.longJob` | How many seconds Claude has to work for before you're told it has finished |
| `nameClash.action` | What `cb new` does when the name is taken: `ask`, `resume`, `replace`, `rename` or `fail` |
| `nameClash.nonInteractive` | The same, when there's no one to ask (e.g. in a script) |
| `nameClash.renamePattern` | How `rename` makes a free name; needs `{n}` |
| `work` | Work types: a tab `colour`, and optionally a Windows Terminal colour `scheme` for the whole pane, a `profile`, and `claudeArgs` for their sessions |
| `aliases` | Shortcuts for `cb` commands (see [`cb alias`](#cb-alias)) |

Colours can be a name or hex (`#RRGGBB` or `#RGB`), and names are saved as names rather than converted to hex. `red`, `orange`, `amber`, `yellow`, `green`, `teal`, `blue`, `purple`, `pink` and `grey` are picked to look good as tab colours; any other standard web colour name works too (`crimson`, `navy`, `darkorange`, ...). Spaces and case don't matter, so `Dark Orange` is `darkorange`.

## How it works

`cb` starts `claude` with a session ID it chooses and passes some hooks with `--settings`, so your own Claude settings aren't touched. The hooks keep the session ID up to date after `/clear` and track whether Claude is busy or waiting. Exiting Claude or closing its tab marks the session as ended; a shutdown or crash leaves it open, which is how `cb restore` knows what to bring back. Claude exiting with an error counts as a crash. Closing a window closes all its tabs within a second or two, so sessions closed less than two seconds apart count as interrupted too; this also covers the terminal crashing, which looks like the window being closed. A window with only one tab looks like closing that tab, so it stays closed.

While a session is open, its tab's cb, its hooks, the dashboard and your commands leave each other files in `%APPDATA%\claudebox\live`; nothing goes over the network. When Claude wants approval, a hook writes down what for and waits, and gives Claude the answer if one turns up. Prompts are typed into the tab, once cb has checked on screen that the box is free, and only sent if what's there is exactly what was typed. The folder for a session is deleted when it closes.

Sessions are kept in `%APPDATA%\claudebox\sessions.json`, with the previous save as `sessions.json.bak`. If the file is ever damaged, cb goes back to the backup and keeps the damaged one as `sessions.json.damaged`.

## Updating

```
dotnet tool update -g BitMagic.ClaudeBox.Cli
```

Tabs run a private copy of `cb` (in `%APPDATA%\claudebox\bin`), so you can update while sessions are open; old copies are removed once nothing is using them. A session or dashboard started with `--here` runs from the installed tool itself, so close those before updating.

Open sessions carry on with the version they were started with. Close and resume them to get what's new.

## Building from source

```
dotnet build
dotnet test
install-local-build.bat
```

`install-local-build.bat` installs your build as the global tool, numbered `<next version>-local.<timestamp>`, and `install-from-nuget.bat` switches back to the latest release. Both uninstall first and install an exact version from a single source, so it doesn't matter which one is numbered higher.

Releases are published to NuGet by pushing a `v*` tag (e.g. `v0.2.0`), or by running the Release workflow on GitHub.

## Licence

GPL-3.0. See [LICENSE](LICENSE).
