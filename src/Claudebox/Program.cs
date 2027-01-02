using System.CommandLine;
using System.Reflection;
using Claudebox;
using Claudebox.Commands;
using Claudebox.Registry;

// Hooks run on every prompt and stop, inside Claude, so skip building the whole command line for them.
if (args is ["hook", var hookEventName, .. var hookOptions])
    return HookCommand.Handle(hookEventName, hold: hookOptions is [Claudebox.Launch.HooksFile.HoldArgument]);
if (args is [Claudebox.Launch.StatusLine.Argument])
    return UsageCommand.Handle();

var hereOption = new Option<bool>("--here") { Description = "Run in this tab instead of opening a new one (keeps this tab's colours)" };
var sessionArgument = new Argument<string>("session") { Description = "Session name, number from 'cb ls', or id prefix; or . for the session you're in" };

// new
var newName = new Argument<string>("name") { Description = "Name for the session (shown as the tab title)" };
var newDir = new Option<DirectoryInfo?>("--dir", "-d") { Description = "Folder to run Claude in (default: current folder)" };
var newWork = new Option<string?>("--work", "-w") { Description = "Work type from config.json, e.g. hotfix" };
var newColour = new Option<string?>("--colour", "--color") { Description = "Tab colour (#RRGGBB or a name); overrides the work type's" };
var newOnClash = new Option<string?>("--on-clash") { Description = "If the name exists: ask, resume, replace, rename or fail" };
var newResumeExisting = new Option<bool>("--resume-existing") { Description = "Same as --on-clash resume" };
var newReplace = new Option<bool>("--replace") { Description = "Same as --on-clash replace" };
var newRenamePattern = new Option<string?>("--rename-pattern") { Description = "Pattern for a free name, e.g. \"{name} {n}\"" };
var newWorktree = new Option<bool>("--worktree") { Description = "Give it its own copy of the git repository to work in, so sessions don't get in each other's way" };
var aboutOption = new Option<string?>("--about") { Description = "A description, for you rather than Claude" };
var issueOption = new Option<string?>("--issue") { Description = "The issue it's for: a link, owner/repo#12, or #12 in this folder's GitHub repository" };
var newClaudeArgs = new Argument<string[]>("claude-args")
{
    Description = "Extra arguments for claude, after --",
    Arity = ArgumentArity.ZeroOrMore,
};
var newCommand = new Command("new", "Start a new named Claude session")
{
    newName, newDir, newWork, newColour, hereOption, newOnClash, newResumeExisting, newReplace, newRenamePattern, newWorktree, aboutOption, issueOption, newClaudeArgs,
};
newCommand.SetAction(r =>
{
    ClashAction? onClash = r.GetValue(newOnClash) is { } value ? NameClash.Parse(value)
        : r.GetValue(newResumeExisting) ? ClashAction.Resume
        : r.GetValue(newReplace) ? ClashAction.Replace
        : null;

    return SessionCommands.New(new NewOptions(
        r.GetValue(newName)!, r.GetValue(newDir), r.GetValue(newWork), r.GetValue(newColour), r.GetValue(hereOption),
        r.GetValue(newClaudeArgs) ?? [], onClash, r.GetValue(newRenamePattern), r.GetValue(newWorktree),
        r.GetValue(aboutOption), r.GetValue(issueOption)));
});

// resume
var resumeCommand = new Command("resume", "Resume a saved session") { sessionArgument, hereOption };
resumeCommand.SetAction(r => SessionCommands.Resume(r.GetValue(sessionArgument)!, r.GetValue(hereOption)));

// switch
var switchCommand = new Command("switch", "Go to the tab a session is running in, or resume it if it isn't running") { sessionArgument };
switchCommand.SetAction(r => SessionCommands.Switch(r.GetValue(sessionArgument)!));

// next
var nextCommand = new Command("next", "Go to the session that has been waiting longest for you to approve or answer something");
nextCommand.SetAction(_ => SessionCommands.Next());

// dash
var dashWindow = new Option<bool>("--window") { Description = "Open it in a window of its own, to keep beside your sessions" };
var dashCommand = new Command("dash", "Show every session on one screen, to switch to, resume or start with the mouse or keys") { hereOption, dashWindow };
dashCommand.SetAction(r => DashCommand.Run(r.GetValue(hereOption), r.GetValue(dashWindow)));

// answer
var answerReply = new Argument<string?>("answer")
{
    Description = "yes, no, what to do instead, or for a question the number of an option or your own answer (default: ask)",
    Arity = ArgumentArity.ZeroOrOne,
};
var answerId = new Option<string?>("--id") { Description = "Which one you're answering, from cb info or cb ls --json" };
var answerCommand = new Command("answer", "See what a session is asking you, and answer it from here") { sessionArgument, answerReply, answerId };
answerCommand.SetAction(r => TalkCommands.Answer(r.GetValue(sessionArgument)!, r.GetValue(answerReply), r.GetValue(answerId)));

// send
var sendText = new Argument<string[]>("prompt") { Description = "What to tell it (or pipe it in)", Arity = ArgumentArity.ZeroOrMore };
var sendNow = new Option<bool>("--now") { Description = "Send it even if Claude is working, to read when it can, rather than waiting until it has finished" };
var sendList = new Option<bool>("--list") { Description = "Show what's waiting to be sent" };
var sendClear = new Option<bool>("--clear") { Description = "Forget what's waiting to be sent" };
var sendCommand = new Command("send", "Send a session a prompt, once it has finished what it's doing") { sessionArgument, sendText, sendNow, sendList, sendClear };
sendCommand.SetAction(r => TalkCommands.Send(
    r.GetValue(sessionArgument)!, r.GetValue(sendText) ?? [], r.GetValue(sendNow), r.GetValue(sendList), r.GetValue(sendClear)));

// search
var searchWords = new Argument<string[]>("words") { Description = "What was said, by you or Claude", Arity = ArgumentArity.OneOrMore };
var searchCommand = new Command("search", "Find an old conversation by what was said in it, from any folder, and open it") { searchWords };
searchCommand.SetAction(r => SessionCommands.Search(r.GetValue(searchWords)!));

// ls
var lsAll = new Option<bool>("--all", "-a") { Description = "Include sessions closed more than two weeks ago" };
var lsWork = new Option<string?>("--work", "-w") { Description = "Only sessions of this work type" };
var lsStatus = new Option<string?>("--status", "-s") { Description = "Only sessions with this status, e.g. waiting or interrupted" };
var lsDir = new Option<DirectoryInfo?>("--dir", "-d") { Description = "Only sessions in this folder or one inside it (. for this one)" };
var lsJson = new Option<bool>("--json") { Description = "Print the sessions as JSON" };
var lsCommand = new Command("ls", "List sessions") { lsAll, lsWork, lsStatus, lsDir, lsJson };
lsCommand.SetAction(r => SessionCommands.List(
    r.GetValue(lsAll), r.GetValue(lsWork), r.GetValue(lsStatus), r.GetValue(lsDir), r.GetValue(lsJson)));

// restore
var restoreAll = new Option<bool>("--all", "-a") { Description = "Reopen every session that isn't running, not just interrupted ones" };
var restoreWork = new Option<string?>("--work", "-w") { Description = "Reopen every session of this work type that isn't running" };
var restoreNewWindow = new Option<bool>("--new-window") { Description = "Open the tabs in a new window" };
var restoreDryRun = new Option<bool>("--dry-run") { Description = "Show what would be restored without opening anything" };
var restoreMissing = new Option<string?>("--missing")
{
    Description = "If a session's transcript is gone: fresh (start a new conversation), skip or remove (default: ask)",
};
var restoreCommand = new Command("restore", "Reopen sessions that were running when Windows shut down")
{
    restoreAll, restoreWork, restoreNewWindow, restoreDryRun, restoreMissing,
};
restoreCommand.SetAction(r => SessionCommands.Restore(
    r.GetValue(restoreAll), r.GetValue(restoreWork), r.GetValue(restoreNewWindow), r.GetValue(restoreDryRun),
    r.GetValue(restoreMissing) is { } missing ? SessionCommands.ParseMissing(missing) : null));

// set
var setName = new Option<string?>("--name", "-n") { Description = "New name" };
var setWork = new Option<string?>("--work", "-w") { Description = "Work type from config.json (brings its colour and scheme)" };
var setColour = new Option<string?>("--colour", "--color") { Description = "Tab colour (#RRGGBB or a name), or none" };
var setScheme = new Option<string?>("--scheme") { Description = "Windows Terminal colour scheme, or none" };
var setAbout = new Option<string?>("--about") { Description = "A description, for you rather than Claude, or none" };
var setIssue = new Option<string?>("--issue") { Description = "The issue it's for: a link, owner/repo#12, or #12 in the session's GitHub repository; or none" };
var setCommand = new Command("set", "Change a session's name, description, issue, work type, colour or scheme") { sessionArgument, setName, setAbout, setIssue, setWork, setColour, setScheme };
setCommand.SetAction(r => SessionCommands.Set(r.GetValue(sessionArgument)!,
    new SessionChanges(r.GetValue(setName), r.GetValue(setWork), r.GetValue(setColour), r.GetValue(setScheme), r.GetValue(setAbout), r.GetValue(setIssue))));

// rename
var renameNewName = new Argument<string>("new-name");
var renameCommand = new Command("rename", "Rename a session (same as cb set --name)") { sessionArgument, renameNewName };
renameCommand.SetAction(r => SessionCommands.Set(r.GetValue(sessionArgument)!, new SessionChanges(Name: r.GetValue(renameNewName))));

// info
var infoCommand = new Command("info", "Show everything about a session: its IDs, transcript, Claude arguments and times") { sessionArgument };
infoCommand.SetAction(r => InfoCommands.Info(r.GetValue(sessionArgument)!));

// doctor
var doctorCommand = new Command("doctor", "Check that everything cb needs is working");
doctorCommand.SetAction(_ => InfoCommands.Doctor());

// rm
var rmSession = new Argument<string?>("session")
{
    Description = "Session name, number from 'cb ls', or id prefix",
    Arity = ArgumentArity.ZeroOrOne,
};
var rmExited = new Option<bool>("--exited") { Description = "Remove every session that was exited or closed (not interrupted ones)" };
var rmInterrupted = new Option<bool>("--interrupted") { Description = "Remove every interrupted session (shutdown, crash or closed window)" };
var rmWork = new Option<string?>("--work", "-w") { Description = "Remove every session of this work type that isn't running" };
var rmYes = new Option<bool>("--yes", "-y") { Description = "Don't ask before removing several sessions" };
var rmForget = new Option<bool>("--forget-transcript") { Description = "Also delete Claude's transcript of the conversation" };
var rmCommand = new Command("rm", "Remove a session from cb") { rmSession, rmExited, rmInterrupted, rmWork, rmYes, rmForget };
rmCommand.SetAction(r => SessionCommands.Remove(
    r.GetValue(rmSession), r.GetValue(rmExited), r.GetValue(rmInterrupted), r.GetValue(rmWork), r.GetValue(rmYes),
    r.GetValue(rmForget)));

// lock, unlock
var lockCommand = new Command("lock", "Keep a session safe from cb rm, so you can close it and come back to it") { sessionArgument };
lockCommand.SetAction(r => SessionCommands.Lock(r.GetValue(sessionArgument)!, locked: true));
var unlockCommand = new Command("unlock", "Let cb rm remove a locked session again") { sessionArgument };
unlockCommand.SetAction(r => SessionCommands.Lock(r.GetValue(sessionArgument)!, locked: false));

// adopt
var adoptSession = new Argument<string?>("session-id")
{
    Description = "Claude's session ID, or the start of it (default: pick from this folder's sessions)",
    Arity = ArgumentArity.ZeroOrOne,
};
var adoptName = new Option<string?>("--name", "-n") { Description = "Name for it (default: the conversation's title)" };
var adoptWork = new Option<string?>("--work", "-w") { Description = "Work type from config.json" };
var adoptColour = new Option<string?>("--colour", "--color") { Description = "Tab colour (#RRGGBB or a name); overrides the work type's" };
var adoptNoOpen = new Option<bool>("--no-open") { Description = "Just add it; don't resume it now" };
var adoptRunning = new Option<bool>("--running") { Description = "Add every Claude session that's running now, from any folder (they're left open where they are)" };
var adoptCommand = new Command("adopt", "Add a Claude session that was started outside cb")
{
    adoptSession, adoptName, adoptWork, adoptColour, hereOption, adoptNoOpen, adoptRunning,
};
adoptCommand.SetAction(r => SessionCommands.Adopt(
    r.GetValue(adoptSession), r.GetValue(adoptName), r.GetValue(adoptWork), r.GetValue(adoptColour),
    r.GetValue(hereOption), r.GetValue(adoptNoOpen), r.GetValue(adoptRunning)));

// startup
var startupEnableCommand = new Command("enable", "Run cb restore when you log in");
startupEnableCommand.SetAction(_ => OperatingSystem.IsWindows() ? StartupCommands.Enable() : 1);
var startupDisableCommand = new Command("disable", "Stop running cb restore when you log in");
startupDisableCommand.SetAction(_ => OperatingSystem.IsWindows() ? StartupCommands.Disable() : 1);
var startupCommand = new Command("startup", "Show or change whether cb restore runs when you log in")
{
    startupEnableCommand, startupDisableCommand,
};
startupCommand.SetAction(_ => OperatingSystem.IsWindows() ? StartupCommands.Show() : 1);

// config
var configKey = new Argument<string>("setting") { Description = "Setting name, e.g. defaultName or nameClash.action" };
var configValue = new Argument<string>("value");
var configSetCommand = new Command("set", "Change a setting") { configKey, configValue };
configSetCommand.SetAction(r => ConfigCommands.Set(r.GetValue(configKey)!, r.GetValue(configValue)!));
var configUnsetCommand = new Command("unset", "Put a setting back to its default") { configKey };
configUnsetCommand.SetAction(r => ConfigCommands.Unset(r.GetValue(configKey)!));
var configEditCommand = new Command("edit", "Open config.json in your editor");
configEditCommand.SetAction(_ => ConfigCommands.Edit());
var configCommand = new Command("config", "Show or change your settings") { configSetCommand, configUnsetCommand, configEditCommand };
configCommand.SetAction(_ => ConfigCommands.Show());

// work
var workName = new Argument<string>("type") { Description = "Work type name, e.g. hotfix" };
var workColour = new Option<string?>("--colour", "--color") { Description = "Tab colour (#RRGGBB or a name), or none" };
var workScheme = new Option<string?>("--scheme") { Description = "Windows Terminal colour scheme for the whole pane, or none" };
var workClaudeArgs = new Option<string?>("--claude-args")
{
    Description = "Extra arguments for claude in this type's sessions, in quotes, e.g. \"--permission-mode plan\", or none",
};
var workProfile = new Option<string?>("--profile") { Description = "Windows Terminal profile (name or GUID) for this type's tabs, or none" };
var workAddCommand = new Command("add", "Add a work type, or change one") { workName, workColour, workScheme, workClaudeArgs, workProfile };
workAddCommand.SetAction(r => ConfigCommands.AddWork(
    r.GetValue(workName)!, r.GetValue(workColour), r.GetValue(workScheme), r.GetValue(workClaudeArgs), r.GetValue(workProfile)));
var workRmCommand = new Command("rm", "Remove a work type") { workName };
workRmCommand.SetAction(r => ConfigCommands.RemoveWork(r.GetValue(workName)!));
var workLsCommand = new Command("ls", "List work types");
workLsCommand.SetAction(_ => ConfigCommands.ListWork());
var workCommand = new Command("work", "List, add or remove work types") { workLsCommand, workAddCommand, workRmCommand };
workCommand.SetAction(_ => ConfigCommands.ListWork());

// alias
var commandNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // filled in once root exists
var aliasName = new Argument<string>("alias") { Description = "Word to type after cb, e.g. c" };
var aliasTarget = new Argument<string>("command") { Description = "What it runs, in quotes, e.g. \"rm --exited --yes\"" };
var aliasAddCommand = new Command("add", "Add an alias, or change one") { aliasName, aliasTarget };
aliasAddCommand.SetAction(r => ConfigCommands.AddAlias(r.GetValue(aliasName)!, r.GetValue(aliasTarget)!, commandNames));
var aliasRmCommand = new Command("rm", "Remove an alias") { aliasName };
aliasRmCommand.SetAction(r => ConfigCommands.RemoveAlias(r.GetValue(aliasName)!));
var aliasLsCommand = new Command("ls", "List aliases");
aliasLsCommand.SetAction(_ => ConfigCommands.ListAliases());
var aliasCommand = new Command("alias", "List, add or remove shortcuts for cb commands") { aliasLsCommand, aliasAddCommand, aliasRmCommand };
aliasCommand.SetAction(_ => ConfigCommands.ListAliases());

// run (internal: what a new tab executes)
var runId = new Argument<string>("id");
var runCommand = new Command("run", "Internal: run a session in this console") { runId };
runCommand.Hidden = true;
runCommand.SetAction(r => SessionCommands.Run(r.GetValue(runId)!));

// hook (internal: called by Claude Code)
var hookEvent = new Argument<string>("event");
var hookCommand = new Command("hook", "Internal: handle a Claude Code hook") { hookEvent };
hookCommand.Hidden = true;
hookCommand.SetAction(r => HookCommand.Handle(r.GetValue(hookEvent)!, hold: false));

// The informational version ends in +<commit hash>, which is noise in the help.
var version = typeof(Program).Assembly
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];

var root = new RootCommand($"BitMagic ClaudeBox {version}: named, restorable Claude Code sessions. On its own, cb starts a session in this folder.")
{
    hereOption,
    dashCommand, newCommand, resumeCommand, switchCommand, nextCommand, answerCommand, sendCommand, searchCommand, lsCommand, infoCommand, restoreCommand, setCommand, renameCommand, rmCommand, lockCommand, unlockCommand, adoptCommand,
    doctorCommand,
    startupCommand, configCommand, workCommand, aliasCommand, runCommand, hookCommand,
};
root.SetAction(r => SessionCommands.Quick(r.GetValue(hereOption)));
commandNames.UnionWith(root.Subcommands.SelectMany(c => c.Aliases.Prepend(c.Name)));

var helpOption = root.Options.OfType<System.CommandLine.Help.HelpOption>().Single();
helpOption.Action = new ExamplesHelpAction((System.CommandLine.Invocation.SynchronousCommandLineAction)helpOption.Action!);

try
{
    if (Aliases.MightBeAlias(args, commandNames))
        args = Aliases.Expand(args, Config.Load().Aliases);
    return root.Parse(args).Invoke(new InvocationConfiguration { EnableDefaultExceptionHandler = false });
}
catch (Exception e) when (e is SessionNotFoundException or ConfigException or SessionStoreException or FileNotFoundException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
