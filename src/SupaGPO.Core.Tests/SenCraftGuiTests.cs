using SupaGPO.Core.Fishing;
using SupaGPO.Core.Roblox;
using Xunit;

namespace SupaGPO.Core.Tests;

public class SenCraftGuiTests
{
    private sealed class World
    {
        public readonly FakeRobloxWorld Mem = new();
        public readonly long LocalPlayer, PlayerGui;

        public World()
        {
            long dm = Mem.NewInstance("Ugc", "DataModel");
            long players = Mem.NewInstance("Players", "Players", dm);
            LocalPlayer = Mem.NewInstance("Me", "Player", players);
            PlayerGui = Mem.NewInstance("PlayerGui", "PlayerGui", LocalPlayer);
        }

        public long Gui(string name, string cls, long parent, float x, float y, float w, float h, string? text = null)
        {
            long g = Mem.NewInstance(name, cls, parent);
            Mem.WriteBytes(g + FakeRobloxWorld.GuiVisible, [1]);
            Mem.WriteF32(g + FakeRobloxWorld.AbsPosition, x);
            Mem.WriteF32(g + FakeRobloxWorld.AbsPosition + 4, y);
            Mem.WriteF32(g + FakeRobloxWorld.AbsPosition + 8, w);
            Mem.WriteF32(g + FakeRobloxWorld.AbsPosition + 12, h);
            if (text is not null) Mem.WriteStdString(g + FakeRobloxWorld.GuiText, text);
            return g;
        }

        public SenCraftGui Sen()
        {
            var inst = new RobloxInstances(Mem);
            var bait = new FishingBaitGui(inst, () => LocalPlayer);
            var shop = new BaitShopGui(inst, () => LocalPlayer, bait);
            return new SenCraftGui(inst, () => LocalPlayer, shop, bait, new FishSellerGui(inst, () => LocalPlayer, shop, bait));
        }
    }

    /// <summary>PlayerGui/craftCountSelector as dumped live on 2026-12-03 (rects from that dump).</summary>
    private static (World W, long Main, long Box, long CraftOneLabel) AmountWindow()
    {
        var w = new World();
        long screen = w.Mem.NewInstance("craftCountSelector", "ScreenGui", w.PlayerGui);
        long main = w.Gui("Main", "Frame", screen, 672, 448, 576, 176);
        long options = w.Gui("OptionsFrame", "Frame", main, 758, 569, 403, 34);
        long accept = w.Gui("Accept", "ImageButton", options, 812, 569, 121, 34);
        w.Gui("Text", "TextLabel", accept, 813, 574, 119, 24, "Craft Selected");
        long decline = w.Gui("Decline", "ImageButton", options, 987, 569, 121, 34);
        long one = w.Gui("Text", "TextLabel", decline, 988, 574, 119, 24, "Craft 1");
        long slider = w.Gui("Slider", "Frame", main, 686, 470, 547, 78);
        long row = w.Gui("AmountRow", "Frame", slider, 714, 470, 492, 46);
        long box = w.Gui("AmountInput", "TextBox", row, 714, 470, 172, 46);
        w.Gui("Value", "TextLabel", row, 906, 470, 300, 46, "Legendary Fish Bait");
        return (w, main, box, one);
    }

    [Fact]
    public void CountSelector_ReadsTheAmountWindow()
    {
        var (w, main, _, _) = AmountWindow();
        var gui = w.Sen();
        var sel = gui.CountSelector();
        Assert.NotNull(sel);
        Assert.Equal(new GuiRect(714, 470, 172, 46), sel!.Amount);
        Assert.Equal(new GuiRect(906, 470, 300, 46), sel.Label);
        Assert.Equal(new GuiRect(812, 569, 121, 34), sel.CraftSelected);
        Assert.Equal(new GuiRect(987, 569, 121, 34), sel.CraftOne);

        w.Mem.WriteBytes(main + FakeRobloxWorld.GuiVisible, [0]);       // window closed
        Assert.Null(gui.CountSelector());
    }

    [Fact]
    public void CountSelector_AButtonWithAnotherLabel_IsNotOffered()
    {
        var (w, _, _, one) = AmountWindow();
        w.Mem.WriteStdString(one + FakeRobloxWorld.GuiText, "Cancel");
        Assert.Null(w.Sen().CountSelector()!.CraftOne);
    }

    [Fact]
    public void AmountTextIs_FindsTheTypedAmountInTheTextBox()
    {
        var (w, _, box, _) = AmountWindow();
        var gui = w.Sen();
        Assert.NotNull(gui.CountSelector());
        // TextBox.Text does not sit at the TextLabel offset: it is found by scanning for the typed value.
        w.Mem.WriteStdString(box + FakeRobloxWorld.GuiText + 0x40, "4");
        Assert.True(gui.AmountTextIs("4"));
        Assert.False(gui.AmountTextIs("5"));
    }
}
