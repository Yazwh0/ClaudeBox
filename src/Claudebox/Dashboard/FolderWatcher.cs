using System.Collections.Concurrent;
using Claudebox.Launch;

namespace Claudebox.Dashboard;

/// <summary>
/// Keeps up with what git and GitHub say about the folders sessions are running in. It's done in the
/// background as either can take a while, and less often the longer they do.
/// </summary>
internal sealed class FolderWatcher
{
    private static readonly TimeSpan CheckGit = TimeSpan.FromSeconds(10), CheckPullRequest = TimeSpan.FromMinutes(2), CheckRunning = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, GitState> _git = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, PullRequest> _pullRequests = new(StringComparer.OrdinalIgnoreCase);
    private volatile IReadOnlyList<string> _folders = [];

    public string? NewVersion { get; private set; }

    public void Start()
    {
        new Thread(WatchGit) { IsBackground = true, Name = "git" }.Start();
        new Thread(WatchGitHub) { IsBackground = true, Name = "github" }.Start();
    }

    /// <summary>The folders to watch: only ones in a git repository.</summary>
    public void Watch(IReadOnlyList<string> folders) => _folders = folders;

    public GitState? Git(string folder) => _git.GetValueOrDefault(folder);

    public PullRequest? PullRequest(string folder) => _pullRequests.GetValueOrDefault(folder);

    private void WatchGit()
    {
        Dictionary<string, DateTime> due = new(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            foreach (var folder in _folders.Where(f => due.GetValueOrDefault(f) <= DateTime.UtcNow))
            {
                var started = DateTime.UtcNow;
                Keep(_git, folder, Launch.Git.State(folder));
                var took = DateTime.UtcNow - started;
                due[folder] = DateTime.UtcNow + (took * 20 > CheckGit ? took * 20 : CheckGit);
            }
            Thread.Sleep(500);
        }
    }

    private void WatchGitHub()
    {
        Dictionary<string, (string Branch, DateTime Due)> seen = new(StringComparer.OrdinalIgnoreCase);
        var checkedVersion = DateTime.MinValue;
        while (true)
        {
            if (DateTime.UtcNow - checkedVersion > TimeSpan.FromHours(1))
            {
                checkedVersion = DateTime.UtcNow;
                try
                {
                    Updates.Refresh(Config.Load(), DateTimeOffset.Now);
                    NewVersion = Updates.Newer();
                }
                catch (ConfigException)
                {
                    // It says so wherever the config matters.
                }
            }
            foreach (var folder in _folders)
            {
                if (_git.GetValueOrDefault(folder)?.Branch is not { } branch || branch is "main" or "master")
                {
                    Keep(_pullRequests, folder, null);
                    seen.Remove(folder);
                    continue;
                }
                if (seen.TryGetValue(folder, out var last) && last.Branch == branch && last.Due > DateTime.UtcNow)
                    continue;
                var pullRequest = Launch.Git.PullRequest(folder);
                Keep(_pullRequests, folder, pullRequest);
                seen[folder] = (branch, DateTime.UtcNow + (pullRequest is { IsOpen: true, Checks: Checks.Running } ? CheckRunning : CheckPullRequest));
            }
            Thread.Sleep(1000);
        }
    }

    private static void Keep<T>(ConcurrentDictionary<string, T> all, string folder, T? value) where T : class
    {
        if (value is null)
            all.TryRemove(folder, out _);
        else
            all[folder] = value;
    }
}
