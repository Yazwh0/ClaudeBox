using Claudebox.Dashboard;
using Claudebox.Registry;

namespace Claudebox.Tests;

public sealed class GridTests : IDisposable
{
    private static readonly List<(Column, int)> Columns = [(Column.Name, 30), (Column.Status, 7), (Column.Branch, 20), (Column.Folder, 40)];
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "claudebox-tests", Guid.NewGuid().ToString("N"));

    private static int WidthOf(List<Slot> slots, Column column) => slots.Find(s => s.Column == column).Width;

    [Fact]
    public void Place_FitsContentAndSpreadsOut()
    {
        var slots = Grid.Place(Columns, new Dictionary<Column, int>(), 400);
        Assert.Equal([30, 7, 20, 40], slots.Select(s => s.Width));
        Assert.Equal([0, 35, 47, 72], slots.Select(s => s.X));
    }

    [Fact]
    public void Place_SqueezesTheWidestFirst()
    {
        var slots = Grid.Place(Columns, new Dictionary<Column, int>(), 83);
        Assert.Equal([25, 7, 20, 25], slots.Select(s => s.Width));
        Assert.Equal(83, slots[^1].X + slots[^1].Width);
    }

    [Fact]
    public void Place_KeepsWidthsYouChose()
    {
        var slots = Grid.Place(Columns, new Dictionary<Column, int> { [Column.Name] = 50, [Column.Branch] = 1 }, 90);
        Assert.Equal(50, WidthOf(slots, Column.Name));
        Assert.Equal(Grid.MinWidth, WidthOf(slots, Column.Branch));
    }

    [Fact]
    public void Place_LeavesOffWhatWontFit()
    {
        for (var room = 0; room < 130; room++)
            Assert.All(Grid.Place(Columns, new Dictionary<Column, int> { [Column.Status] = 60 }, room),
                s => Assert.True(s.Width >= Grid.MinWidth && s.X + s.Width <= room));
    }

    [Fact]
    public void Settings_AreRemembered()
    {
        var path = Path.Combine(_dir, "dashboard.json");
        Assert.Empty(DashboardSettings.Load(path).Widths);
        Assert.False(DashboardSettings.Load(path).Clouds);
        new DashboardSettings { Widths = { [Column.Folder] = 70 }, Clouds = true }.Save(path);
        Assert.Equal(70, Assert.Single(DashboardSettings.Load(path).Widths).Value);
        Assert.True(DashboardSettings.Load(path).Clouds);
        // As saved before there were clouds to set.
        File.WriteAllText(path, """{"widths":{"name":12,"nonsense":3}}""");
        Assert.Equal(Column.Name, Assert.Single(DashboardSettings.Load(path).Widths).Key);
        Assert.False(DashboardSettings.Load(path).Clouds);
        File.WriteAllText(path, "{ nope");
        Assert.Empty(DashboardSettings.Load(path).Widths);
    }

    [Fact]
    public void Draw_CloudsOnlyMoveWhenAsked()
    {
        var state = new DashboardState();
        Assert.Equal("", Changes(() => state.Frame = 80)); // the shine is past the end of the name in both
        Assert.NotEqual("", Changes(() => state.CloudFrame += 10));

        string Changes(Action then)
        {
            state.Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
            state.Frame = 50;
            var before = new Canvas(120, 40, Theme.Back);
            DashboardView.Draw(before, state);
            then();
            var after = new Canvas(120, 40, Theme.Back);
            DashboardView.Draw(after, state);
            return after.Changes(before);
        }
    }

    [Fact]
    public void Draw_WideTerminalShowsWholeFolders()
    {
        const string folder = @"C:\projects\a-long-way-down\to-the\repository-folder";
        var state = new DashboardState();
        state.SetRows([new SessionRow(1, new SessionRecord { Name = "EOD document configuration tables", Cwd = folder }, SessionStatus.Waiting, true)]);
        var canvas = new Canvas(200, 40, Theme.Back);
        var hits = DashboardView.Draw(canvas, state);
        var y = hits.Single(h => h.Target.Act == Act.Open && h.Target.Index == 0).Y;
        var line = string.Concat(Enumerable.Range(0, 200).Select(x => canvas[x, y].Char));
        Assert.Contains(folder, line);
        Assert.Contains("EOD document configuration tables", line);
        Assert.Contains(hits, h => h.Target == new Target(Act.Resize, null, (int)Column.Folder));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }
}
