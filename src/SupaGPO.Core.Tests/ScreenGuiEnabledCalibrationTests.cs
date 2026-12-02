using SupaGPO.Core.Roblox;
using Xunit;

namespace SupaGPO.Core.Tests;

/// <summary>
/// ScreenGui.Enabled when the offsets file says 0. Measured live on 2026-12-03 (55 PlayerGui ScreenGuis):
/// the byte at 0x260 is 0 on the closed Crafting, FishSellerGui, Shop, Settings and Inventory menus and 1 on
/// HUD, BackpackGui, the Topbar and ProximityPrompts. GPO closes Blacksmith Sen's menu by disabling the
/// Crafting ScreenGui while Crafting/Main stays Visible.
/// </summary>
public class ScreenGuiEnabledCalibrationTests
{
    private static (FakeRobloxWorld Mem, RobloxInstances Inst, long PlayerGui, long CraftMain, long HudFrame) World(
        byte hud, byte backpack, byte crafting)
    {
        var mem = new FakeRobloxWorld();
        long pg = mem.NewInstance("PlayerGui", "PlayerGui");
        long Screen(string name, byte enabled)
        {
            long s = mem.NewInstance(name, "ScreenGui", pg);
            mem.WriteBytes(s + RobloxInstances.KnownScreenGuiEnabled, [enabled]);
            return s;
        }
        long Shown(string name, long parent)
        {
            long g = mem.NewInstance(name, "Frame", parent);
            mem.WriteBytes(g + FakeRobloxWorld.GuiVisible, [1]);
            return g;
        }
        long hudFrame = Shown("Bars", Screen("HUD", hud));
        Shown("Slots", Screen("BackpackGui", backpack));
        long craftMain = Shown("Main", Screen("Crafting", crafting));
        return (mem, new RobloxInstances(mem), pg, craftMain, hudFrame);
    }

    [Fact]
    public void ClosedCraftingMenu_IsNotShown_ThoughMainStaysVisible()
    {
        var (_, inst, pg, craftMain, hudFrame) = World(hud: 1, backpack: 1, crafting: 0);
        Assert.True(inst.CalibrateScreenGuiEnabled(pg));
        Assert.Equal(false, inst.IsGuiShown(craftMain));
        Assert.Equal(true, inst.IsGuiShown(hudFrame));
    }

    [Fact]
    public void OpenCraftingMenu_IsShown()
    {
        var (_, inst, pg, craftMain, _) = World(hud: 1, backpack: 1, crafting: 1);
        Assert.True(inst.CalibrateScreenGuiEnabled(pg));
        Assert.Equal(true, inst.IsGuiShown(craftMain));
    }

    [Fact]
    public void ByteThatDoesNotLookLikeEnabled_IsNotUsed()
    {
        // HUD is always on screen: a 0 there means Roblox moved the field, so keep the old behaviour.
        var (_, inst, pg, craftMain, _) = World(hud: 0, backpack: 1, crafting: 0);
        Assert.False(inst.CalibrateScreenGuiEnabled(pg));
        Assert.Null(inst.GetScreenGuiEnabled(craftMain));
        Assert.Equal(true, inst.IsGuiShown(craftMain));
    }

    [Fact]
    public void NonBooleanByte_IsNotUsed()
    {
        var (mem, inst, pg, craftMain, _) = World(hud: 1, backpack: 1, crafting: 0);
        long crafting = inst.GetParent(craftMain);
        mem.WriteBytes(crafting + RobloxInstances.KnownScreenGuiEnabled, [7]);
        Assert.False(inst.CalibrateScreenGuiEnabled(pg));
        Assert.Equal(true, inst.IsGuiShown(craftMain));
    }
}
