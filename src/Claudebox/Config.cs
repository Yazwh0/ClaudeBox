using System.Text.Json;
using System.Text.Json.Serialization;

namespace Claudebox;

internal sealed class ConfigException(string message) : Exception(message);

/// <summary>config.json: user defaults. Command-line flags override these.</summary>
internal sealed class Config
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string? ClaudePath { get; set; }

    /// <summary>Passed to claude every time cb starts or resumes a session, e.g. ["--remote-control"].</summary>
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Replace)]
    public List<string> ClaudeArgs { get; set; } = [];
    public string? DefaultWork { get; set; } = "general";

    /// <summary>
    /// Windows Terminal profile (name or GUID) for cb's tabs, used if Windows Terminal has it;
    /// "none", or a profile it doesn't have, copies the current tab's.
    /// </summary>
    public string Profile { get; set; } = DefaultProfile;

    internal const string DefaultProfile = "ClaudeBox";

    /// <summary>Name for `cb` on its own; {folder} is the current folder's name. Clashes get a number.</summary>
    public string DefaultName { get; set; } = "Claude";
    public NameClashConfig NameClash { get; set; } = new();
    /// <summary>Whether the dashboard asks NuGet, once a day, if there's a newer cb.</summary>
    public bool CheckForUpdates { get; set; } = true;
    public NotifyConfig Notify { get; set; } = new();

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Replace)]
    public Dictionary<string, WorkType> Work { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["general"] = new(),
        ["hotfix"] = new() { Colour = "red" },
        ["feature"] = new() { Colour = "green" },
        ["research"] = new() { Colour = "blue" },
    };

    /// <summary>Shortcuts for cb commands, e.g. "c": "rm --exited --yes" (see Aliases).</summary>
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Replace)]
    public Dictionary<string, string> Aliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Loads config.json, writing the defaults on first run so there is something to edit.</summary>
    public static Config Load() => Load(AppPaths.Config);

    internal static Config Load(string path)
    {
        if (!File.Exists(path))
        {
            var defaults = new Config();
            defaults.Save(path);
            return defaults;
        }

        try
        {
            var config = JsonSerializer.Deserialize<Config>(File.ReadAllText(path), JsonOptions) ?? new Config();
            config.Work = new Dictionary<string, WorkType>(config.Work, StringComparer.OrdinalIgnoreCase);
            config.Aliases = new Dictionary<string, string>(config.Aliases, StringComparer.OrdinalIgnoreCase);
            // "profile": null by hand would otherwise get past the default.
            if (string.IsNullOrWhiteSpace(config.Profile))
                config.Profile = DefaultProfile;
            return config;
        }
        catch (JsonException e)
        {
            throw new ConfigException($"Couldn't read {path}: {e.Message}");
        }
    }

    public void Save() => Save(AppPaths.Config);

    /// <summary>Via a temp file so other cb processes never read a half-written config.</summary>
    internal void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = $"{path}.{Environment.ProcessId}.tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    public WorkType? FindWork(string name) => Work.GetValueOrDefault(name);

    /// <summary>Adds a work type, or changes the one with that name. Returns true if it was added.</summary>
    public bool SetWork(string name, string? colour, string? scheme, string? claudeArgs = null, string? profile = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ConfigException("The work type needs a name.");

        var added = !Work.TryGetValue(name, out var workType);
        workType ??= Work[name.Trim()] = new WorkType();
        if (colour is not null)
            workType.Colour = IsNone(colour) ? null : Terminal.Colours.Validate(colour);
        if (scheme is not null)
            workType.Scheme = IsNone(scheme) ? null : scheme;
        if (claudeArgs is not null)
            workType.ClaudeArgs = IsNone(claudeArgs) || Claudebox.Aliases.Split(claudeArgs) is not { Count: > 0 } args ? null : args;
        if (profile is not null)
            workType.Profile = IsNone(profile) || profile.Trim().Length == 0 ? null : profile.Trim();
        return added;
    }

    public void RemoveWork(string name)
    {
        if (!Work.ContainsKey(name))
            throw new ConfigException($"There's no work type called '{name}'.");
        if (string.Equals(DefaultWork, name, StringComparison.OrdinalIgnoreCase))
            throw new ConfigException($"'{name}' is the default work type. Change defaultWork first (cb config set defaultWork <type>).");
        Work.Remove(name);
    }

    /// <summary>Adds an alias, or changes the one with that name. Returns true if it was added.</summary>
    public bool SetAlias(string name, string command, ISet<string> commands)
    {
        (name, command) = Claudebox.Aliases.Check(name, command, commands);
        var added = !Aliases.Remove(name);
        Aliases[name] = command;
        return added;
    }

    public void RemoveAlias(string name)
    {
        if (!Aliases.Remove(name))
            throw new ConfigException($"There's no alias called '{name}'.");
    }

    internal static bool IsNone(string value) => value.Equals("none", StringComparison.OrdinalIgnoreCase);
}

/// <summary>When a session's tab shows a Windows notification.</summary>
internal sealed class NotifyConfig
{
    public const string Everything = "all";

    /// <summary>"all", "none", or a list of approval, question, failed and finished.</summary>
    public string When { get; set; } = Everything;

    /// <summary>How many seconds Claude has to have worked for finishing to be worth a notification.</summary>
    public int LongJob { get; set; } = 60;

    public bool Wants(Live.AlertKind kind) => When.Equals(Everything, StringComparison.OrdinalIgnoreCase)
        || When.Split(',', StringSplitOptions.TrimEntries).Contains(kind.ToString(), StringComparer.OrdinalIgnoreCase);

    /// <summary>The setting tidied up, or an error if it has something else in it.</summary>
    internal static string Check(string value)
    {
        var parts = value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Select(p => p.ToLowerInvariant()).Distinct().ToList();
        string[] kinds = [.. Enum.GetNames<Live.AlertKind>().Select(k => k.ToLowerInvariant())];
        if (parts is [Everything] or ["none"])
            return parts[0];
        if (parts.Count == 0 || parts.Except(kinds).Any())
            throw new ConfigException($"notify.when can be all, none, or any of {string.Join(", ", kinds)} with commas between.");
        return string.Join(",", parts);
    }
}

internal sealed class NameClashConfig
{
    public string Action { get; set; } = "ask";
    public string NonInteractive { get; set; } = "fail";
    public string RenamePattern { get; set; } = "{name} {n}";
}

internal sealed class WorkType
{
    public string? Colour { get; set; }
    public string? Scheme { get; set; }

    /// <summary>Passed to claude after the config's claudeArgs, read at each launch (unlike colours, which a session keeps).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? ClaudeArgs { get; set; }

    /// <summary>Windows Terminal profile for this type's tabs, ahead of the config's. Read at each launch.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Profile { get; set; }
}
