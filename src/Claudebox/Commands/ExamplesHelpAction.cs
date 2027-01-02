using System.CommandLine;
using System.CommandLine.Invocation;

namespace Claudebox.Commands;

/// <summary>
/// The standard help only lists commands at the top level, so `cb -?` adds examples showing the
/// common options. Each command's own help (`cb rm -?`) is unchanged.
/// </summary>
internal sealed class ExamplesHelpAction(SynchronousCommandLineAction standardHelp) : SynchronousCommandLineAction
{
    private const string Examples = """
        Examples:
          cb                                  start a session here, in a new tab
          cb new "API refactor"               start a named session
          cb new "Login bug" --work hotfix    colour the tab by work type (from config.json)
          cb new "Spike" --dir C:\src --here  choose the folder; run in this tab
          cb new "API refactor" --replace     if the name is taken, replace it without asking
          cb new "Spike" --worktree           ... with its own copy of the git repository
          cb ls                               list sessions and their status
          cb ls -s interrupted -d .           ... only interrupted ones in this folder (--json for scripts)
          cb dash                             every session on one screen: click one to switch to it or resume it
          cb dash --window                    ... in a window of its own
          cb switch "API refactor"            go to a session's tab, or resume it if it isn't running
          cb next                             go to the session that has needed you longest
          cb answer "API refactor"            see what a session is asking, and approve, refuse or answer it
          cb send 2 "now run the tests"       give a session its next prompt, once it has finished
          cb send 2 --list                    ... what's waiting to be sent (--clear to forget it)
          cb search token expired             find an old conversation by what was said, and open it
          cb info 2                           everything about a session: IDs, transcript, Claude arguments
          cb resume "API refactor"            reopen a session (name, number from ls, or prefix)
          cb restore                          reopen sessions lost to a reboot, crash or closed window
          cb restore --all                    reopen every session that isn't running
          cb restore --work hotfix            ... only one work type (--dry-run to preview)
          cb set 2 --work hotfix              change a session's name, work type, colour or scheme
          cb set 2 --about "token refresh" --issue owner/repo#12
                                              note what it's for (also on cb new)
          cb set . --about "token refresh"    ... from inside the session, with ! or by asking Claude to
          cb rm "API refactor"                forget a session (its transcript is kept)
          cb rm --exited                      forget every exited or closed session
          cb rm --interrupted                 forget every interrupted session, e.g. from a closed window
          cb rm --work hotfix                 forget every hotfix session that isn't running
          cb rm --exited -y                   ... without asking first
          cb lock "API refactor"              keep a session safe from cb rm (cb unlock to undo)
          cb adopt                            add a Claude session started outside cb (pick from this folder)
          cb adopt 56b8da2c                   ... or one by Claude's session ID (or its start), from any folder
          cb adopt --running                  add every Claude session that's open now, leaving them open
          cb startup enable                   run cb restore when you log in
          cb config                           show your settings
          cb config set defaultName Claude    change a setting (cb config unset to go back)
          cb config set claudeArgs --remote-control
                                              pass arguments to claude in every session
          cb work add bug --colour orange     add a work type, or change one's colour
          cb work add research --claude-args "--permission-mode plan"
                                              pass arguments to claude in that type's sessions
          cb alias add c "rm --exited -y"     make cb c a shortcut for that command
          cb doctor                           check that everything cb needs is working

        Run cb <command> -? for all of a command's options.
        Settings: %APPDATA%\claudebox\config.json (cb config edit opens it)

        """;

    public override int Invoke(ParseResult parseResult)
    {
        var result = standardHelp.Invoke(parseResult);
        if (parseResult.CommandResult.Command is RootCommand)
            Console.WriteLine(Examples);
        return result;
    }
}
