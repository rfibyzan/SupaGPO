using SupaGPO.Core.Overlay;
using SupaGPO.Core.Settings;
using Xunit;

namespace SupaGPO.Core.Tests;

public class OverlayPlacementTests
{
    private static readonly PixelRect Area = new(0, 0, 1920, 1040);

    [Fact]
    public void Default_IsBottomCenter24() =>
        Assert.Equal((810, 936), OverlayPlacement.Default.TopLeft(Area, 300, 80));

    [Fact]
    public void TopRight_Is24FromBothEdges() =>
        Assert.Equal((1596, 24), OverlayPlacement.For(OverlayAnchor.TopRight).TopLeft(Area, 300, 80));

    [Fact]
    public void SecondMonitor_IsOffsetByItsOrigin() =>
        Assert.Equal((1920 + 810, 936), OverlayPlacement.Default.TopLeft(new PixelRect(1920, 0, 1920, 1040), 300, 80));

    [Fact]
    public void Snap_TopRightDrop() =>
        Assert.Equal(new OverlayPlacement(OverlayAnchor.TopRight, 20, 30), OverlayPlacement.Snap(Area, 300, 80, 1600, 30));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(810, 480)]
    [InlineData(1620, 960)]
    [InlineData(100, 900)]
    [InlineData(1500, 400)]
    public void Snap_ThenTopLeft_RoundTrips(int x, int y) =>
        Assert.Equal((x, y), OverlayPlacement.Snap(Area, 300, 80, x, y).TopLeft(Area, 300, 80));

    [Fact]
    public void HugeOffset_StaysInsideTheArea() =>
        Assert.Equal((0, 960), new OverlayPlacement(OverlayAnchor.BottomRight, 5000, -50).TopLeft(Area, 300, 80));

    [Fact]
    public void OldPrefsWithoutOverlayFields_LoadDefaults()
    {
        string dir = Path.Combine(Path.GetTempPath(), "supagpo-prefs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "preferences.json"), """{"General":{"MacroHotkey":"F6"}}""");
            var settings = new JsonPreferenceStore(dir).Load();
            Assert.Equal("F6", settings.General.MacroHotkey);
            Assert.Equal(OverlayPlacement.Default, settings.General.Placement);
        }
        finally { Directory.Delete(dir, true); }
    }
}
