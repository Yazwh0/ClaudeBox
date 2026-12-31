using System.Text.Json;

namespace Claudebox.Dashboard;

/// <summary>What the dashboard remembers for next time.</summary>
internal sealed class DashboardSettings
{
    /// <summary>Widths you've dragged columns to.</summary>
    public Dictionary<Column, int> Widths { get; init; } = [];
    /// <summary>Whether the clouds behind the banner move.</summary>
    public bool Clouds { get; init; }

    /// <summary>What was saved last time, or the defaults if there's nothing that can be read.</summary>
    public static DashboardSettings Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(path), Config.JsonOptions) is { } saved)
                return new()
                {
                    Widths = (saved.Widths ?? [])
                        .Where(w => Enum.TryParse<Column>(w.Key, ignoreCase: true, out _))
                        .ToDictionary(w => Enum.Parse<Column>(w.Key, ignoreCase: true), w => w.Value),
                    Clouds = saved.Clouds,
                };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Log.Write($"Couldn't read {path}: {e.Message}");
        }
        return new();
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = $"{path}.{Environment.ProcessId}.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(
                new Saved { Widths = Widths.ToDictionary(w => w.Key.ToString().ToLowerInvariant(), w => w.Value), Clouds = Clouds }, Config.JsonOptions));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // They still apply until the dashboard closes.
            Log.Write($"Couldn't save {path}: {e.Message}");
        }
    }

    private sealed class Saved
    {
        public Dictionary<string, int>? Widths { get; set; }
        public bool Clouds { get; set; }
    }
}
