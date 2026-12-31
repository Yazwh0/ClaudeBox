using System.Reflection;
using System.Text.Json;

namespace Claudebox.Launch;

/// <summary>Whether there's a newer cb, from NuGet's list of versions, asked for at most once a day.</summary>
internal static class Updates
{
    private const string Versions = "https://api.nuget.org/v3-flatcontainer/bitmagic.claudebox.cli/index.json";
    public const string Command = "dotnet tool update -g BitMagic.ClaudeBox.Cli";

    private sealed record Known(string Version, DateTimeOffset At);

    public static string Current { get; } = (typeof(Updates).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    /// <summary>The newer version, if there is one that's known about.</summary>
    public static string? Newer() => Read() is { } known && IsNewer(known.Version, Current) ? known.Version : null;

    /// <summary>A build that isn't a release, such as one from source, is left alone.</summary>
    internal static bool IsNewer(string latest, string current) =>
        Version.TryParse(latest, out var l) && Version.TryParse(current, out var c) && l > c;

    /// <summary>Asks again if it's been a day. It only fetches a public file: nothing about you or your sessions is sent.</summary>
    public static void Refresh(Config config, DateTimeOffset now)
    {
        if (!config.CheckForUpdates || !Version.TryParse(Current, out _) || Read() is { } known && now - known.At < TimeSpan.FromDays(1))
            return;
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            if (Latest(client.GetStringAsync(Versions).GetAwaiter().GetResult()) is { } latest)
                Live.LiveFolder.Write(AppPaths.Latest, JsonSerializer.Serialize(new Known(latest, now), Config.JsonOptions));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or JsonException)
        {
            // There's always tomorrow.
        }
    }

    /// <summary>The last full release in NuGet's list.</summary>
    internal static string? Latest(string index)
    {
        using var doc = JsonDocument.Parse(index);
        return doc.RootElement.GetProperty("versions").EnumerateArray().Select(v => v.GetString())
            .Where(v => Version.TryParse(v, out _)).MaxBy(v => Version.Parse(v!));
    }

    private static Known? Read()
    {
        try
        {
            return Live.LiveFolder.Read(AppPaths.Latest) is { } json ? JsonSerializer.Deserialize<Known>(json, Config.JsonOptions) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
