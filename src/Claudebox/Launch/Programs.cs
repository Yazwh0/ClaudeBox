using System.Diagnostics;

namespace Claudebox.Launch;

/// <summary>Runs other programs for what they print, such as git and gh.</summary>
internal static class Programs
{
    /// <summary>
    /// The program's full path, only from PATH. Left to Windows, one in the current folder would win,
    /// and that could be anyone's repository.
    /// </summary>
    public static string? Find(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathFullyQualified)
            .Select(dir => Path.Combine(dir, OperatingSystem.IsWindows() ? name + ".exe" : name))
            .FirstOrDefault(File.Exists);

    /// <summary>What it printed, or null if it isn't installed, failed or took too long.</summary>
    public static string? Read(string name, string folder, TimeSpan timeout, params string[] args)
    {
        if (Find(name) is not { } path || !Directory.Exists(folder))
            return null;
        try
        {
            var info = new ProcessStartInfo(path, args)
            {
                WorkingDirectory = folder,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            };
            info.Environment["GH_PROMPT_DISABLED"] = "1";
            info.Environment["GH_NO_UPDATE_NOTIFIER"] = "1";
            info.Environment["GIT_TERMINAL_PROMPT"] = "0";
            using var process = Process.Start(info);
            if (process is null)
                return null;
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }
            return process.ExitCode == 0 && output.Wait(TimeSpan.FromSeconds(2)) ? output.Result : null;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            return null;
        }
    }
}
