using System.ComponentModel;
using System.Diagnostics;
using Claudebox.Terminal;

namespace Claudebox.Commands;

/// <summary>`cb config` and `cb work`: change config.json from the command line.</summary>
internal static class ConfigCommands
{
    public static int Show()
    {
        var config = Config.Load();
        Console.WriteLine(AppPaths.Config);
        Console.WriteLine();

        var settings = ConfigSettings.List(config).ToList();
        var width = settings.Max(s => s.Key.Length);
        foreach (var (key, value, description) in settings)
            Console.WriteLine($"  {key.PadRight(width)}  {(value ?? "(not set)").PadRight(14)}  {description}");

        Console.WriteLine();
        Console.WriteLine("Work types:");
        WriteWorkTypes(config);
        Console.WriteLine();
        Console.WriteLine("Aliases:");
        WriteAliases(config);
        Console.WriteLine();
        Console.WriteLine("Change with: cb config set <setting> <value>, cb config unset <setting>, cb work add|rm, cb alias add|rm, or cb config edit");
        return 0;
    }

    public static int Set(string key, string value)
    {
        var config = Config.Load();
        var stored = ConfigSettings.Set(config, key, value);
        config.Save();
        Console.WriteLine($"{key} = {stored}");
        return 0;
    }

    public static int Unset(string key)
    {
        var config = Config.Load();
        var builtIn = ConfigSettings.Unset(config, key);
        config.Save();
        Console.WriteLine($"{key} = {builtIn ?? "(not set)"} (the default)");
        return 0;
    }

    /// <summary>Opens config.json in $VISUAL / $EDITOR, else whatever Windows opens .json files with, else Notepad.</summary>
    public static int Edit()
    {
        Config.Load(); // writes the defaults if there's no file yet
        var editor = Environment.GetEnvironmentVariable("VISUAL") ?? Environment.GetEnvironmentVariable("EDITOR");

        try
        {
            if (!string.IsNullOrEmpty(editor))
                Process.Start(new ProcessStartInfo(editor, $"\"{AppPaths.Config}\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(AppPaths.Config) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            Process.Start("notepad.exe", $"\"{AppPaths.Config}\"");
        }

        Console.WriteLine($"Opened {AppPaths.Config}");
        return 0;
    }

    public static int ListWork()
    {
        WriteWorkTypes(Config.Load());
        return 0;
    }

    public static int AddWork(string name, string? colour, string? scheme, string? claudeArgs, string? profile)
    {
        var config = Config.Load();
        var added = config.SetWork(name, colour, scheme, claudeArgs, profile);
        config.Save();

        Console.WriteLine(added ? $"Added work type '{name}'." : $"Updated work type '{name}'.");
        if (!added && (colour is not null || scheme is not null))
            Console.WriteLine("Existing sessions keep their colours; change one with cb set <session> --work " + name + ".");
        if (!added && (claudeArgs ?? profile) is not null)
            Console.WriteLine("Its sessions pick up the change the next time they're opened.");
        return 0;
    }

    public static int RemoveWork(string name)
    {
        var config = Config.Load();
        config.RemoveWork(name);
        config.Save();
        Console.WriteLine($"Removed work type '{name}'. Sessions that used it keep their colours.");
        return 0;
    }

    public static int ListAliases()
    {
        WriteAliases(Config.Load());
        return 0;
    }

    public static int AddAlias(string name, string command, ISet<string> commands)
    {
        var config = Config.Load();
        var added = config.SetAlias(name, command, commands);
        config.Save();
        Console.WriteLine($"{(added ? "Added" : "Updated")} alias: cb {name.Trim()} runs cb {command.Trim()}");
        return 0;
    }

    public static int RemoveAlias(string name)
    {
        var config = Config.Load();
        config.RemoveAlias(name);
        config.Save();
        Console.WriteLine($"Removed alias '{name}'.");
        return 0;
    }

    private static void WriteAliases(Config config)
    {
        if (config.Aliases.Count == 0)
        {
            Console.WriteLine("  (none) Add one with: cb alias add c \"rm --exited --yes\"");
            return;
        }

        var width = config.Aliases.Keys.Max(k => k.Length);
        foreach (var (name, command) in config.Aliases.OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase))
            Console.WriteLine($"  cb {name.PadRight(width)}  runs  cb {command}");
    }

    private static void WriteWorkTypes(Config config)
    {
        var useColour = !Console.IsOutputRedirected;
        var width = config.Work.Keys.Max(k => k.Length);
        foreach (var (name, work) in config.Work)
        {
            var label = name.PadRight(width);
            if (useColour && work.Colour is { } colour)
                label = Colours.Ansi(colour) + label + Colours.Reset;

            var isDefault = string.Equals(name, config.DefaultWork, StringComparison.OrdinalIgnoreCase) ? "  (default)" : "";
            var scheme = work.Scheme is null ? "" : $"  scheme: {work.Scheme}";
            var args = work.ClaudeArgs is { Count: > 0 } a ? $"  claude: {Aliases.Join(a)}" : "";
            var profile = work.Profile is null ? "" : $"  profile: {work.Profile}";
            Console.WriteLine($"  {label}  {work.Colour ?? "no colour",-10}{scheme}{profile}{args}{isDefault}");
        }
    }
}
