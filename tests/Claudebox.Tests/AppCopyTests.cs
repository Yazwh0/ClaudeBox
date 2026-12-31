using Claudebox.Launch;

namespace Claudebox.Tests;

public sealed class AppCopyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "claudebox-tests", Guid.NewGuid().ToString("N"));
    private string Temp => Path.Combine(_dir, "copy.1.tmp");
    private string Target => Path.Combine(_dir, "copy");

    public AppCopyTests()
    {
        Directory.CreateDirectory(Temp);
        File.WriteAllText(Path.Combine(Temp, "cb.dll"), "new");
    }

    /// <summary>As a virus scanner does while it checks a new file.</summary>
    private FileStream HoldOpen() => new(Path.Combine(Temp, "cb.dll"), FileMode.Open, FileAccess.Read, FileShare.Read);

    [Fact]
    public async Task Move_WaitsForAFileInUse()
    {
        var held = HoldOpen();
        var move = Task.Run(() => AppCopy.MoveIntoPlace(Temp, Target, TimeSpan.FromSeconds(20)));
        await Task.Delay(300);
        Assert.False(move.IsCompleted);
        held.Dispose();
        Assert.Equal(Target, await move);
        Assert.True(File.Exists(Path.Combine(Target, "cb.dll")));
    }

    [Fact]
    public void Move_UsesTheCopyWhereItIsIfItNeverCan()
    {
        using var held = HoldOpen();
        Assert.Equal(Temp, AppCopy.MoveIntoPlace(Temp, Target, TimeSpan.FromMilliseconds(200)));
        Assert.True(File.Exists(Path.Combine(Temp, "cb.dll")));
    }

    [Fact]
    public void Move_UsesACopyAnotherCbMadeFirst()
    {
        Directory.CreateDirectory(Target);
        File.WriteAllText(Path.Combine(Target, "copy-complete"), "");
        Assert.Equal(Target, AppCopy.MoveIntoPlace(Temp, Target, TimeSpan.Zero));
        Assert.False(Directory.Exists(Temp));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}
