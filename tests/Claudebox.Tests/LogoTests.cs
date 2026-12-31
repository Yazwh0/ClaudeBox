using Claudebox.Dashboard;

namespace Claudebox.Tests;

public sealed class LogoTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Letters_AreAllTheRightShape()
    {
        Assert.All(Logo.Letters, l => Assert.Equal((10, 1), (l.Value.Length, l.Value.Select(row => row.Length).Distinct().Count())));
    }

    [Fact]
    public void Names_CanBeDrawnAndAreDifferent()
    {
        Assert.All(Logo.Names, n => Assert.All(n, c => Assert.True(Logo.Letters.ContainsKey(c), $"{n} needs {c}")));
        Assert.Equal(Logo.Names.Length, Logo.Names.Distinct().Count());
    }

    [Fact]
    public void Name_ChangesEveryTenMinutesThroughTheLot()
    {
        Assert.Equal(Logo.Name(Now, 400), Logo.Name(Now.AddMinutes(9.9), 400));
        var seen = Enumerable.Range(0, Logo.Names.Length).Select(i => Logo.Name(Now.AddMinutes(i * 10), 400));
        Assert.Equal(Logo.Names.Order(), seen.Order());
    }

    [Fact]
    public void Name_OnlyUsesOnesThatFit()
    {
        for (var i = 0; i < 100; i++)
            Assert.True(Logo.Width(Logo.Name(Now.AddMinutes(i * 10), 60)!) <= 60);
        Assert.Null(Logo.Name(Now, 10));
    }
}
