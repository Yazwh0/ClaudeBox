using System.Runtime.InteropServices;
using Claudebox.Registry;

namespace Claudebox.Terminal;

internal static class TerminalTitle
{
    /// <summary>OSC 0 sets the tab/window title in Windows Terminal and most other terminals.</summary>
    public static void Set(string title)
    {
        if (!Console.IsOutputRedirected)
            Console.Write(Sequence(title));
    }

    /// <summary>The session's name with an icon for its status, as hooks show it in the tab.</summary>
    public static string WithStatus(string name, string status, int subagents = 0)
    {
        var title = Icon(status) is { } icon ? $"{icon} {name}" : name;
        return subagents > 0 ? $"{title} +{subagents}" : title;
    }

    /// <summary>Once Claude has ended but the tab is still open.</summary>
    public static string Ended(string name) => $"✕ {name}";

    /// <summary>True if the title is one cb gives the tab of the session with this name.</summary>
    internal static bool IsFor(string title, string name)
    {
        var hasIcon = title.Length > 2 && title[1] == ' ' && (title[0] == '✕' || SessionStatus.All.Any(s => Icon(s) == title[..1]));
        return Matches(title) || hasIcon && Matches(title[2..]);

        // Subagents add " +2" to the end.
        bool Matches(string text) => text.StartsWith(name, StringComparison.Ordinal)
            && (text.Length == name.Length
                || text[name.Length..].StartsWith(" +") && int.TryParse(text[(name.Length + 2)..], out _));
    }

    internal static string? Icon(string status) => status switch
    {
        SessionStatus.Waiting => "○",
        SessionStatus.Idle => "◌",
        SessionStatus.Busy => "●",
        SessionStatus.Command => "⚙",
        SessionStatus.Editing => "✎",
        SessionStatus.Compacting => "≈",
        SessionStatus.Attention => "?",
        SessionStatus.Asking => "‽",
        SessionStatus.Failed => "⚠",
        _ => null,
    };

    /// <summary>
    /// Sets the title of another process's console. Claude runs hooks with a hidden console of their
    /// own, so a hook has to attach to the tab's console (the cb process running there) to reach it.
    /// A command run from a shell passes reattach to go back to the shell's console afterwards.
    /// </summary>
    public static void SetOnConsoleOf(int pid, string title, bool reattach = false)
    {
        FreeConsole();
        try
        {
            if (!AttachConsole((uint)pid))
                throw new IOException($"Couldn't attach to the console of process {pid} (error {Marshal.GetLastPInvokeError()}).");
            try
            {
                using var console = File.OpenWrite("CONOUT$");
                console.Write(System.Text.Encoding.UTF8.GetBytes(Sequence(title)));
            }
            finally
            {
                FreeConsole();
            }
        }
        finally
        {
            if (reattach)
                AttachConsole(AttachParentProcess);
        }
    }

    private const uint AttachParentProcess = unchecked((uint)-1);

    private static string Sequence(string title) => $"\e]0;{title}\a";

    [DllImport("kernel32.dll")]
    private static extern bool FreeConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);
}
