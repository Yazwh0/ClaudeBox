using Claudebox.Terminal;

namespace Claudebox.Registry;

/// <summary>
/// Changes for `cb set`. Null means leave as is; "none" clears a colour, scheme, description or issue.
/// The issue is a link by now (see IssueLink).
/// </summary>
internal sealed record SessionChanges(string? Name = null, string? Work = null, string? Colour = null, string? Scheme = null,
    string? About = null, string? Issue = null)
{
    public bool IsEmpty => Name is null && Work is null && Colour is null && Scheme is null && About is null && Issue is null;

    /// <summary>Applies the changes to one record in the file; returns an error message, or null on success.</summary>
    public string? ApplyTo(SessionFile file, string id, Config config)
    {
        if (file.Sessions.Find(s => s.Id == id) is not { } record)
            return "That session has just been removed.";

        if (Name is not null)
        {
            var name = NameClash.CleanName(Name);
            if (name.Length == 0)
                return "The name can't be empty.";
            if (file.Sessions.Find(s => s.Id != id && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } other)
                return $"A session called '{other.Name}' already exists.";
            record.Name = name;
        }

        // A new work type brings its colour and scheme, unless they're given explicitly too.
        if (Work is not null)
        {
            if (config.FindWork(Work) is not { } workType)
                return $"Unknown work type '{Work}'. Configured: {string.Join(", ", config.Work.Keys)}.";
            record.Work = Work;
            record.Colour = workType.Colour is null ? null : Colours.Validate(workType.Colour);
            record.Scheme = workType.Scheme;
        }

        if (Colour is not null)
            record.Colour = IsNone(Colour) ? null : Colours.Validate(Colour);
        if (Scheme is not null)
            record.Scheme = IsNone(Scheme) ? null : Scheme;
        if (About is not null)
            record.About = CleanAbout(About);
        if (Issue is not null)
            record.Issue = IsCleared(Issue) ? null : Issue;

        return null;
    }

    /// <summary>A description on one line, or null if there isn't one.</summary>
    public static string? CleanAbout(string? about) =>
        about is null || IsCleared(about) ? null : string.Join(' ', about.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static bool IsCleared(string value) => string.IsNullOrWhiteSpace(value) || IsNone(value.Trim());

    private static bool IsNone(string value) => value.Equals("none", StringComparison.OrdinalIgnoreCase);
}
