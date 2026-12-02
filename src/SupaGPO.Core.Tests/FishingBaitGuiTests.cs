using SupaGPO.Core.Fishing;
using SupaGPO.Core.Roblox;
using Xunit;

namespace SupaGPO.Core.Tests;

/// <summary>Reads the in-game "Fishing Baits" list (PlayerGui/FishingBaitGui/Main/List) for each bait choice.</summary>
public class FishingBaitGuiTests
{
    private sealed class World
    {
        public readonly FakeRobloxWorld Mem = new();
        public readonly long LocalPlayer, List;
        public readonly Dictionary<string, long> Select = new();
        private float _nextY = 410;

        public World()
        {
            long dm = Mem.NewInstance("Ugc", "DataModel");
            long players = Mem.NewInstance("Players", "Players", dm);
            LocalPlayer = Mem.NewInstance("Me", "Player", players);
            long playerGui = Mem.NewInstance("PlayerGui", "PlayerGui", LocalPlayer);
            long gui = Mem.NewInstance("FishingBaitGui", "ScreenGui", playerGui);
            long main = Gui("Main", "Frame", gui, 260, 380, 260, 220);
            Text(Gui("Title", "TextLabel", main, 260, 380, 260, 30), "Fishing Baits");
            List = Gui("List", "ScrollingFrame", main, 260, 400, 260, 200);
            Text(Gui("hint", "TextLabel", List, 260, 580, 260, 20), "Craft more bait types from Blacksmith Sen!");
        }

        public long Gui(string name, string cls, long parent, float x, float y, float w, float h, bool visible = true)
        {
            long g = Mem.NewInstance(name, cls, parent);
            Mem.WriteBytes(g + FakeRobloxWorld.GuiVisible, [(byte)(visible ? 1 : 0)]);
            Mem.WriteF32(g + FakeRobloxWorld.AbsPosition, x);
            Mem.WriteF32(g + FakeRobloxWorld.AbsPosition + 4, y);
            Mem.WriteF32(g + FakeRobloxWorld.AbsPosition + 8, w);
            Mem.WriteF32(g + FakeRobloxWorld.AbsPosition + 12, h);
            return g;
        }

        public void Text(long label, string text) => Mem.WriteStdString(label + FakeRobloxWorld.GuiText, text);

        /// <summary>One row of the list, as in the game: Item (name), ItemCount ("x17"), backGroundSelect.</summary>
        public long Bait(string name, int count, bool selected = false)
        {
            float y = _nextY;
            _nextY += 40;
            long entry = Gui(name, "Frame", List, 270, y, 240, 32);
            Text(Gui("Item", "TextLabel", entry, 270, y, 160, 32), name);
            Text(Gui("ItemCount", "TextLabel", entry, 440, y, 60, 32), $"x{count}");
            Select[name] = Gui("backGroundSelect", "Frame", entry, 270, y, 240, 32, selected);
            return entry;
        }

        public FishingBaitGui Reader() => new(new RobloxInstances(Mem), () => LocalPlayer);
    }

    private static World Screenshot(bool rareSelected = false)
    {
        var w = new World();
        w.Bait(FishingBaitGui.Legendary, 279);
        w.Bait(FishingBaitGui.Rare, 17, rareSelected);
        w.Bait(FishingBaitGui.Common, 300);
        return w;
    }

    [Theory]
    [InlineData(BaitChoice.Auto, FishingBaitGui.Legendary, 279)]
    [InlineData(BaitChoice.Legendary, FishingBaitGui.Legendary, 279)]
    [InlineData(BaitChoice.Rare, FishingBaitGui.Rare, 17)]
    [InlineData(BaitChoice.Common, FishingBaitGui.Common, 300)]
    public void Read_PicksTheChosenBait(BaitChoice choice, string name, int count)
    {
        var r = Screenshot().Reader().Read(choice);
        Assert.Null(r.Error);
        Assert.NotNull(r.Choice);
        Assert.Equal(name, r.Choice!.Name);
        Assert.Equal(count, r.Choice.Count);
        Assert.False(r.Choice.Selected);
        Assert.NotNull(r.Choice.Button);
    }

    [Fact]
    public void Read_ReportsSelectedState()
    {
        var r = Screenshot(rareSelected: true).Reader().Read(BaitChoice.Rare);
        Assert.True(r.Choice!.Selected);
    }

    [Fact]
    public void Read_FixedBaitRunOut_DoesNotFallBack()
    {
        var w = new World();
        w.Bait(FishingBaitGui.Legendary, 279);
        w.Bait(FishingBaitGui.Common, 300);   // no Rare row: the list shows the craft hint instead
        var r = w.Reader().Read(BaitChoice.Rare);
        Assert.Null(r.Choice);
        Assert.Null(r.Error);
        Assert.Equal(FishingBaitGui.Rare, r.Missing);
    }

    [Fact]
    public void Read_AutoSkipsLegendaryAtZero()
    {
        var w = new World();
        w.Bait(FishingBaitGui.Legendary, 0);
        w.Bait(FishingBaitGui.Rare, 17);
        w.Bait(FishingBaitGui.Common, 300);
        var r = w.Reader().Read(BaitChoice.Auto);
        Assert.Equal(FishingBaitGui.Common, r.Choice!.Name);
    }

    [Fact]
    public void Selector_ClicksTheChosenBait_ThenAllowsCasting()
    {
        var w = Screenshot();
        var gui = w.Reader();
        var input = new FakeInput();
        var sel = new FishingBaitSelector(() => gui.Read(BaitChoice.Rare), new GuiClicker(input, _ => { }));
        var client = new SupaGPO.Core.Visual.PixelRect(0, 0, 800, 600);

        Assert.False(sel.Ready(0, client));
        Assert.False(sel.Ready(FishingBaitSelector.StableMs, client));
        Assert.Contains("MoveCursor390,466", input.Calls);   // centre of the Rare row (270 + 120, 450 + 16)
        Assert.Single(input.Calls, "LeftDown");

        w.Mem.WriteBytes(w.Select[FishingBaitGui.Rare] + FakeRobloxWorld.GuiVisible, [1]);
        Assert.True(sel.Ready(1000, client));
        Assert.Equal("Fishing · Rare Fish Bait selected", sel.Status);
    }

    [Fact]
    public void Selector_FixedBaitRunOut_BlocksWithItsName()
    {
        var sel = new FishingBaitSelector(() => new FishingBaitRead(null, null, FishingBaitGui.Rare),
            new GuiClicker(new FakeInput(), _ => { }));
        Assert.False(sel.Ready(0, new SupaGPO.Core.Visual.PixelRect(0, 0, 800, 600)));
        Assert.Equal("Fishing · no Rare Fish Bait left", sel.Status);
    }
}
