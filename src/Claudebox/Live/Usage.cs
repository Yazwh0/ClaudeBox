using System.Text.Json;

namespace Claudebox.Live;

/// <summary>How much of one of your limits is used, in percent, and when it starts again.</summary>
internal sealed record Limit(double Used, DateTimeOffset ResetsAt);

/// <summary>What a session's status line was last told: how full its context is, and where your limits stand.</summary>
internal sealed record Usage(int? Context, int? ContextSize, string? Model, Limit? FiveHour, Limit? Week)
{
    private const string FileName = "usage.json";

    public static void Save(string sessionId, string statusLineInput)
    {
        // Not once the session has ended and tidied up.
        if (Directory.Exists(LiveFolder.For(sessionId)) && Parse(statusLineInput) is { } usage)
            LiveFolder.Write(Path.Combine(LiveFolder.For(sessionId), FileName), JsonSerializer.Serialize(usage, Config.JsonOptions));
    }

    public static Usage? Of(string sessionId)
    {
        try
        {
            return LiveFolder.Read(Path.Combine(LiveFolder.For(sessionId), FileName)) is { } json
                ? JsonSerializer.Deserialize<Usage>(json, Config.JsonOptions) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static Usage? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var context = Object(root, "context_window");
        var limits = Object(root, "rate_limits");
        return new Usage(
            Number(context, "used_percentage") is { } used ? (int)Math.Round(used) : null,
            (int?)Number(context, "context_window_size"),
            Object(root, "model") is { } model && model.TryGetProperty("display_name", out var name) ? name.GetString() : null,
            Read(limits, "five_hour"), Read(limits, "seven_day"));

        static Limit? Read(JsonElement? limits, string name) =>
            Object(limits, name) is { } limit && Number(limit, "used_percentage") is { } used && Number(limit, "resets_at") is { } resets
                ? new Limit(used, DateTimeOffset.FromUnixTimeSeconds((long)resets)) : null;

        static JsonElement? Object(JsonElement? element, string name) =>
            element is { ValueKind: JsonValueKind.Object } e && e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

        static double? Number(JsonElement? element, string name) =>
            element is { ValueKind: JsonValueKind.Object } e && e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
    }

    /// <summary>
    /// Your limits are the same for every session, but each only hears about them when it's used. The
    /// latest is the one that starts again last, or of those the one that's gone up the furthest.
    /// </summary>
    public static (Limit? FiveHour, Limit? Week) Limits(IEnumerable<Usage?> sessions, DateTimeOffset now)
    {
        var all = sessions.OfType<Usage>().ToList();
        return (Latest(all.Select(u => u.FiveHour)), Latest(all.Select(u => u.Week)));

        Limit? Latest(IEnumerable<Limit?> limits) =>
            limits.OfType<Limit>().Where(l => l.ResetsAt > now).OrderByDescending(l => l.ResetsAt).ThenByDescending(l => l.Used).FirstOrDefault();
    }

    /// <summary>"10% of your 5 hour limit (resets 16:40) and 33% of the week's (resets Mon 00:00)", or null if nothing's known.</summary>
    public static string? Sentence((Limit? FiveHour, Limit? Week) limits)
    {
        List<string> parts = [];
        if (limits.FiveHour is { } five)
            parts.Add($"{five.Used:0}% of your 5 hour limit (resets {five.ResetsAt.LocalDateTime:HH:mm})");
        if (limits.Week is { } week)
            parts.Add($"{week.Used:0}% of {(parts.Count > 0 ? "the week's" : "your weekly limit")} (resets {week.ResetsAt.LocalDateTime:ddd HH:mm})");
        return parts.Count == 0 ? null : string.Join(" and ", parts);
    }
}
