using Claudebox.Registry;

namespace Claudebox.Live;

/// <summary>
/// Where a running session's cb, its hooks, the dashboard and other commands leave things for each
/// other, one folder for each session. Files are written under another name and then moved, so nothing
/// reads half of one.
/// </summary>
internal static class LiveFolder
{
    private const string ReadyFile = "ready";

    public static string For(string sessionId) => Path.Combine(AppPaths.Live, sessionId);

    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>What's in a file, or null if it has gone.</summary>
    public static string? Read(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static List<string> Files(string folder, string pattern)
    {
        try
        {
            return Directory.Exists(folder) ? [.. Directory.GetFiles(folder, pattern).Order(StringComparer.Ordinal)] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Deletes a file, or a folder and everything in it. It doesn't matter if it has gone or is in use.</summary>
    public static void Delete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            else
                File.Delete(path);
        }
        catch (DirectoryNotFoundException)
        {
            // Something else deleted it first.
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Couldn't delete {path}: {e.Message}");
        }
    }

    /// <summary>Starts afresh: whatever was waiting was for the last time it ran.</summary>
    public static void Open(string sessionId)
    {
        Delete(For(sessionId));
        Write(Path.Combine(For(sessionId), ReadyFile), Environment.ProcessId.ToString());
    }

    /// <summary>Leaves it alone if the session has already been reopened in another tab, which has it now.</summary>
    public static void Close(string sessionId)
    {
        if (Read(Path.Combine(For(sessionId), ReadyFile)) == Environment.ProcessId.ToString())
            Delete(For(sessionId));
    }

    /// <summary>Whether the session's own cb is new enough to be looking in the folder.</summary>
    public static bool IsOpen(SessionRecord record) =>
        record.ConsolePid is { } pid && Read(Path.Combine(For(record.Id), ReadyFile)) == pid.ToString();
}
