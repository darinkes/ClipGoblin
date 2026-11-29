using Avalonia;
using ClipGoblin.App.Services;
using ClipGoblin.Core;

namespace ClipGoblin.Tests;

public sealed class WindowPlacementTests
{
    private static readonly PixelRect s_mainScreen = new(0, 0, 2560, 1400);
    private static readonly PixelRect s_rightScreen = new(2560, 0, 1920, 1040);

    [Fact]
    public void IsReachable_WindowOnScreen_IsTrue()
    {
        var window = new PixelRect(200, 100, 1400, 860);

        Assert.True(WindowPlacementKeeper.IsReachable(window, [s_mainScreen]));
    }

    [Fact]
    public void IsReachable_OnUnpluggedMonitor_IsFalse()
    {
        // Saved on the right monitor, which is gone now.
        var window = new PixelRect(2800, 100, 1400, 860);

        Assert.False(WindowPlacementKeeper.IsReachable(window, [s_mainScreen]));
    }

    [Fact]
    public void IsReachable_SecondMonitorStillThere_IsTrue()
    {
        var window = new PixelRect(2800, 100, 1400, 860);

        Assert.True(WindowPlacementKeeper.IsReachable(window, [s_mainScreen, s_rightScreen]));
    }

    [Fact]
    public void IsReachable_SnappedWindowSlightlyOutside_IsTrue()
    {
        // Windows places snapped windows a few pixels outside the screen edge.
        var window = new PixelRect(-7, 0, 1294, 1407);

        Assert.True(WindowPlacementKeeper.IsReachable(window, [s_mainScreen]));
    }

    [Fact]
    public void IsReachable_OnlyBottomOfWindowVisible_IsFalse()
    {
        // The title bar sits above the screen, so the window can't be grabbed and moved.
        var window = new PixelRect(200, -800, 1400, 860);

        Assert.False(WindowPlacementKeeper.IsReachable(window, [s_mainScreen]));
    }

    [Fact]
    public void IsReachable_SliverAtTheEdge_IsFalse()
    {
        var window = new PixelRect(2500, 100, 1400, 860);

        Assert.False(WindowPlacementKeeper.IsReachable(window, [s_mainScreen]));
    }

    [Fact]
    public void Settings_KeepTheWindowPlacement()
    {
        string path = Path.Combine(Path.GetTempPath(), $"clipgoblin-settings-{Guid.NewGuid():N}.json");
        try
        {
            var placement = new WindowPlacement { X = -1900, Y = 40, Width = 1280, Height = 720, IsMaximized = true };
            SettingsStore.Save(path, new AppSettings { MainWindow = placement });

            WindowPlacement? loaded = SettingsStore.Load(path).MainWindow;

            Assert.NotNull(loaded);
            Assert.Equal((-1900, 40, 1280d, 720d, true), (loaded.X, loaded.Y, loaded.Width, loaded.Height, loaded.IsMaximized));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Settings_WithoutPlacement_StartCentred()
    {
        Assert.Null(new AppSettings().MainWindow);
    }
}
