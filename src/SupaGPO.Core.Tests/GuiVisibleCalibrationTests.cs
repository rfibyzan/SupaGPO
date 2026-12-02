using SupaGPO.Core.Roblox;
using Xunit;

namespace SupaGPO.Core.Tests;

/// <summary>
/// GuiObject.Visible calibration, with the shares measured live on 2026-12-02 (3000 PlayerGui objects):
/// 835 at 99.6% and 1484 at 99.1% are flags that stay true on closed menus, 837 at 85.3% is Visible,
/// 772 at 37.7% is some other flag.
/// </summary>
public class GuiVisibleCalibrationTests
{
    private static (FakeRobloxWorld Mem, RobloxInstances Inst, long Root, List<long> Frames) World(
        params (int Offset, int Ones)[] flags)
    {
        var mem = new FakeRobloxWorld();
        long root = mem.NewInstance("PlayerGui", "PlayerGui");
        var frames = new List<long>();
        for (int i = 0; i < 100; i++)
        {
            long f = mem.NewInstance($"F{i}", "Frame", root);
            foreach (var (off, ones) in flags) mem.WriteBytes(f + off, [(byte)(i < ones ? 1 : 0)]);
            frames.Add(f);
        }
        return (mem, new RobloxInstances(mem), root, frames);
    }

    [Fact]
    public void PicksTheFlagWithTheMostHiddenObjects_NotTheNearlyAlwaysTrueOnes()
    {
        var (_, inst, root, frames) = World((772, 38), (835, 99), (837, 85), (1484, 99));
        Assert.True(inst.CalibrateGuiVisible(root));
        Assert.StartsWith("GuiObject.Visible 837 ", inst.VisibleOffsetInfo);
        Assert.Equal(true, inst.GetGuiVisible(frames[0]));
        Assert.Equal(false, inst.GetGuiVisible(frames[90]));   // 837 = 0 there, though 835 and 1484 say 1
    }

    [Fact]
    public void FlagsUnderTheMinimumShareAreNotVisible()
    {
        var (_, inst, root, _) = World((772, 38), (835, 99));
        Assert.True(inst.CalibrateGuiVisible(root));
        Assert.StartsWith("GuiObject.Visible 835 ", inst.VisibleOffsetInfo);
    }

    [Fact]
    public void NoCandidate_FallsBackToTheOffsetsFile()
    {
        var (mem, inst, root, frames) = World();
        foreach (long f in frames) mem.WriteBytes(f + FakeRobloxWorld.GuiVisible, [1]);   // all true: not a candidate
        Assert.True(inst.CalibrateGuiVisible(root));
        Assert.Contains("offsets file", inst.VisibleOffsetInfo);
        Assert.Equal(true, inst.GetGuiVisible(frames[0]));
    }
}
