using System.Text.Json;
using System.Text.Json.Serialization;

namespace Claudebox.Registry;

internal sealed class SessionRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public required string Name { get; set; }
    public required string Cwd { get; set; }
    public string SessionId { get; set; } = Guid.NewGuid().ToString();
    public string? TranscriptPath { get; set; }
    /// <summary>Earlier conversations in this session, from before a /clear.</summary>
    public List<string> PreviousSessionIds { get; set; } = [];
    public List<string> ClaudeArgs { get; set; } = [];
    /// <summary>The name of the git worktree Claude makes for it, if it has one, under .claude/worktrees.</summary>
    public string? Worktree { get; set; }
    /// <summary>Where that is, once Claude has made it.</summary>
    public string? WorktreePath { get; set; }
    /// <summary>What you've said it's for.</summary>
    public string? About { get; set; }
    /// <summary>A link to the issue it's for (see IssueLink).</summary>
    public string? Issue { get; set; }
    public string? Work { get; set; }
    public string? Colour { get; set; }
    public string? Scheme { get; set; }
    public string Status { get; set; } = SessionStatus.New;
    /// <summary>When the hook that set Status ran, so a slower, older hook can't overwrite it.</summary>
    public DateTimeOffset? StatusAt { get; set; }
    /// <summary>
    /// Claude has finished its turn. Subagents it left running can still be using tools, which
    /// doesn't make Claude busy.
    /// </summary>
    public bool Stopped { get; set; }
    /// <summary>Subagents Claude has running.</summary>
    public int Subagents { get; set; }
    /// <summary>Everything Claude has running in the background, subagents included.</summary>
    public List<BackgroundTask> Background { get; set; } = [];
    /// <summary>When the hook that last listed Background ran, so an older one can't overwrite it.</summary>
    public DateTimeOffset? BackgroundAt { get; set; }
    public int? Pid { get; set; }
    public DateTimeOffset? ProcessStartedAt { get; set; }
    /// <summary>The cb process running the session in its tab, whose console the tab title belongs to.</summary>
    public int? ConsolePid { get; set; }
    public bool Open { get; set; }
    /// <summary>Kept safe from cb rm and anything else that removes sessions, until it's unlocked.</summary>
    public bool Locked { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset LastActiveAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>
    /// Anything a newer cb has added. Open sessions keep running the cb they were started with, and
    /// without this its hooks would drop those settings each time they save.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Other { get; set; }

    /// <summary>For when Claude starts or ends: nothing carries on without it.</summary>
    public void ClearBackground() => (Subagents, Background, BackgroundAt) = (0, [], DateTimeOffset.Now);

    /// <summary>Where Claude works: its worktree if it has one that's still there, or else the folder it's opened in.</summary>
    [JsonIgnore]
    public string Folder => WorktreePath is { } path && Directory.Exists(path) ? path : Cwd;

    [JsonIgnore]
    public string ShortId => Id[..8];
}

internal static class SessionStatus
{
    public const string New = "new";
    public const string Running = "running";
    public const string Waiting = "waiting";
    public const string Busy = "busy";
    public const string Idle = "idle";
    public const string Command = "command";
    public const string Editing = "editing";
    public const string Compacting = "compacting";
    public const string Attention = "attention";
    public const string Asking = "asking";
    public const string Failed = "failed";
    public const string Exited = "exited";
    public const string Closed = "closed";
    public const string Interrupted = "interrupted";

    /// <summary>Claude has stopped and can't go on without you.</summary>
    public static bool NeedsYou(string status) => status is Attention or Asking or Failed;

    public static bool IsWorking(string status) => status is Busy or Command or Editing or Compacting;

    public static readonly string[] All =
        [New, Running, Waiting, Idle, Busy, Command, Editing, Compacting, Attention, Asking, Failed, Exited, Closed, Interrupted];
}

internal sealed class SessionFile
{
    public int Version { get; set; } = 1;
    public List<SessionRecord> Sessions { get; set; } = [];
}
