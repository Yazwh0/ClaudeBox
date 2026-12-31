using Claudebox.Dashboard;
using Claudebox.Terminal;

namespace Claudebox.Commands;

/// <summary>`cb dash`: every session on one screen, to switch to, resume or start.</summary>
internal static class DashCommand
{
    /// <summary>Opens in a new tab, like a session, or goes to the one that's open already.</summary>
    public static int Run(bool here, bool window)
    {
        if (!WindowsTerminal.IsHosting)
            return Fail("cb dash only works in Windows Terminal.");

        if (here && window)
            return Fail("Use --here or --window, not both.");

        if (!here)
        {
            if (TerminalTabs.All().Find(t => t.Title == DashboardApp.Title) is { } open)
                return TerminalTabs.Switch(open) ? 0 : Fail("The dashboard's already open, but Windows wouldn't bring it to the front.");
            WindowsTerminal.OpenDashboard(DashboardApp.Title, Config.Load(), window);
            return 0;
        }

        if (Console.IsInputRedirected || Console.IsOutputRedirected)
            return Fail("cb dash needs a terminal. For scripts, use cb ls --json.");
        return DashboardApp.Run();
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
