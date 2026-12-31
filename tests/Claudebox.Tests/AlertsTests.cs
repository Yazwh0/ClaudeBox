using Claudebox.Live;
using Claudebox.Registry;

namespace Claudebox.Tests;

public sealed class AlertsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Runs through statuses, each from a time in seconds, looking every half second. A * means something's in the background.</summary>
    private static List<(double At, AlertKind Kind)> Run(double until, params (double At, string Status)[] steps)
    {
        var alerts = new Alerts(TimeSpan.FromSeconds(60));
        List<(double, AlertKind)> seen = [];
        for (var at = 0.0; at <= until; at += 0.5)
        {
            var status = steps.Last(s => s.At <= at).Status;
            if (alerts.Next(status.TrimEnd('*'), status.EndsWith('*'), Start.AddSeconds(at)) is { } kind)
                seen.Add((at, kind));
        }
        return seen;
    }

    [Theory]
    [InlineData(SessionStatus.Attention, AlertKind.Approval)]
    [InlineData(SessionStatus.Asking, AlertKind.Question)]
    [InlineData(SessionStatus.Failed, AlertKind.Failed)]
    internal void NeedingYou_AlertsOnceAfterAFewSeconds(string status, AlertKind expected)
    {
        Assert.Equal([(14.0, expected)], Run(60, (0, SessionStatus.Busy), (10, status)));
        Assert.Empty(Run(60, (0, SessionStatus.Busy), (10, status), (12, SessionStatus.Busy)));
    }

    [Fact]
    public void EachPrompt_AlertsAgain()
    {
        Assert.Equal(2, Run(60, (0, "busy"), (10, "attention"), (20, "busy"), (30, "attention")).Count);
    }

    [Fact]
    public void Finishing_OnlyAfterALongJob()
    {
        Assert.Empty(Run(90, (0, "waiting"), (5, "busy"), (50, "waiting")));
        Assert.Equal([(94.0, AlertKind.Finished)], Run(200, (0, "waiting"), (5, "busy"), (40, "command"), (90, "waiting"), (150, "idle")));
        // Being asked something doesn't start the clock again.
        Assert.Equal([AlertKind.Approval, AlertKind.Finished], Run(200, (0, "waiting"), (5, "busy"), (40, "attention"), (50, "busy"), (90, "waiting")).Select(a => a.Kind));
        Assert.Empty(Run(200, (0, "waiting"), (5, "busy"), (90, "waiting"), (92, "busy")));
    }

    [Fact]
    public void Finishing_WaitsForWhatsInTheBackground()
    {
        Assert.Empty(Run(200, (0, "waiting"), (5, "busy"), (90, "waiting*")));
        Assert.Equal([(154.0, AlertKind.Finished)], Run(300, (0, "waiting"), (5, "busy"), (90, "waiting*"), (140, "busy"), (150, "waiting")));
    }

    [Fact]
    public void Starting_SaysNothingAboutHowThingsAlreadyAre()
    {
        Assert.Empty(Run(60, (0, "attention")));
    }

    [Theory]
    [InlineData("all", "all", true, true)]
    [InlineData("none", "none", false, false)]
    [InlineData("Approval, question", "approval,question", true, false)]
    public void Setting_ChoosesWhich(string value, string stored, bool approval, bool finished)
    {
        var config = new Config();
        Assert.Equal(stored, ConfigSettings.Set(config, "notify.when", value));
        Assert.Equal(approval, config.Notify.Wants(AlertKind.Approval));
        Assert.Equal(finished, config.Notify.Wants(AlertKind.Finished));
        Assert.Throws<ConfigException>(() => ConfigSettings.Set(config, "notify.when", "sometimes"));
    }
}
