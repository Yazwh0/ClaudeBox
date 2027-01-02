using Claudebox.Launch;
using Claudebox.Registry;

namespace Claudebox.Live;

/// <summary>Spots when you've renamed a session in Claude, with /rename.</summary>
internal sealed class Renames
{
    private string? _sessionId;
    private string? _name;

    /// <summary>
    /// The new name, if it has one since last time. What it's called to begin with doesn't count, nor
    /// does what another conversation is called after a /clear or /resume: those aren't renames.
    /// </summary>
    public string? Next(ClaudeStatus? claude)
    {
        if (claude?.SessionId is null)
            return null;
        if (claude.SessionId != _sessionId)
        {
            (_sessionId, _name) = (claude.SessionId, claude.Name);
            return null;
        }
        if (claude.Name is null || claude.Name == _name)
            return null;
        return _name = claude.Name;
    }

    /// <summary>Gives the session the name, with a number on the end if another has it.</summary>
    public static void Apply(SessionFile file, string id, string name)
    {
        name = NameClash.CleanName(name);
        if (name.Length == 0 || file.Sessions.Find(s => s.Id == id) is not { } record)
            return;
        var taken = file.Sessions.Where(s => s.Id != id).Select(s => s.Name).ToList();
        record.Name = taken.Contains(name, StringComparer.OrdinalIgnoreCase) ? NameClash.NextFreeName(name, "{name} {n}", taken) : name;
    }
}
