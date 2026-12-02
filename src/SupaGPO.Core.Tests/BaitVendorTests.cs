using System.Linq;
using System.Numerics;
using SupaGPO.Core.Fishing;
using SupaGPO.Core.Roblox;
using SupaGPO.Core.Visual;
using Xunit;

namespace SupaGPO.Core.Tests;

public class BaitVendorTests
{
    private sealed class World
    {
        public readonly FakeRobloxWorld Mem = new();
        public readonly long Workspace, LocalPlayer, PlayerGui;
        private long _items;

        public World()
        {
            long dm = Mem.NewInstance("Ugc", "DataModel");
            Workspace = Mem.NewInstance("Workspace", "Workspace", dm);
            long players = Mem.NewInstance("Players", "Players", dm);
            LocalPlayer = Mem.NewInstance("Me", "Player", players);
            PlayerGui = Mem.NewInstance("PlayerGui", "PlayerGui", LocalPlayer);
        }

        public long Label(string name, long parent, string text, float x, float y)
        {
            long l = Mem.NewInstance(name, "TextLabel", parent);
            Mem.WriteStdString(l + FakeRobloxWorld.GuiText, text);
            Mem.WriteBytes(l + FakeRobloxWorld.GuiVisible, [1]);
            Mem.WriteF32(l + FakeRobloxWorld.AbsPosition, x);
            Mem.WriteF32(l + FakeRobloxWorld.AbsPosition + 4, y);
            Mem.WriteF32(l + FakeRobloxWorld.AbsPosition + 8, 50);
            Mem.WriteF32(l + FakeRobloxWorld.AbsPosition + 12, 20);
            return l;
        }

        public long Vendor(float x, float z, float range = 10)
        {
            if (_items == 0) _items = Mem.NewInstance("BuyableItems", "Folder", Workspace);
            long items = _items;
            long model = Mem.NewInstance("Common Fish Bait", "Model", items);
            long part = Mem.NewInstance("ShopPart", "Part", model);
            Mem.SetPart(part, x, 3.4f, z);
            long prompt = Mem.NewInstance("ProximityPrompt", "ProximityPrompt", part);
            Mem.WriteStdString(prompt + FakeRobloxWorld.PromptObject, "Common Fish Bait");
            Mem.WriteF32(prompt + FakeRobloxWorld.PromptRange, range);
            return part;
        }
    }

    [Fact]
    public void DialogueText_IsAssembledFromWordGroupsInScreenOrder()
    {
        var w = new World();
        long chat = w.Mem.NewInstance("NPCCHAT", "ScreenGui", w.PlayerGui);
        long frame = w.Mem.NewInstance("Frame", "Frame", chat);
        w.Mem.WriteBytes(frame + FakeRobloxWorld.GuiVisible, [1]);
        long image = w.Mem.NewInstance("ImageLabel", "ImageLabel", frame);
        long desc = w.Mem.NewInstance("desc", "TextLabel", image);
        long line1 = w.Mem.NewInstance("Line001", "Frame", desc);
        long c1 = w.Mem.NewInstance("Container", "Frame", line1);
        long line2 = w.Mem.NewInstance("Line002", "Frame", desc);
        long c2 = w.Mem.NewInstance("Container", "Frame", line2);
        // Created out of order on purpose: the reader must sort by position.
        w.Label("Group013", c1, "Common Fish", 300, 100);
        w.Label("Group001", c1, "Would you like to purchase ", 0, 100);
        w.Label("Group011", c1, "1 ", 280, 100);
        w.Label("Group005", c2, "45 Peli", 100, 127);
        w.Label("Group001", c2, "Baits", 0, 127);
        w.Label("Group002", c2, " for ", 50, 127);
        w.Label("Group008", c2, "?", 170, 127);
        long go = w.Mem.NewInstance("go", "TextButton", frame);
        w.Mem.WriteBytes(go + FakeRobloxWorld.GuiVisible, [1]);

        var inst = new RobloxInstances(w.Mem);
        var shop = new BaitShopGui(inst, () => w.LocalPlayer, new FishingBaitGui(inst, () => w.LocalPlayer));
        var c = shop.Chat();
        Assert.NotNull(c);
        Assert.Equal("Would you like to purchase 1 Common Fish Baits for 45 Peli?", c!.Text);
    }

    [Fact]
    public void QuantityPrompt_LetterLabelsUnderWordsAreNotReadTwice()
    {
        var w = new World();
        long shop = w.Mem.NewInstance("Shop", "ScreenGui", w.PlayerGui);
        long frame = w.Mem.NewInstance("Frame", "Frame", shop);
        w.Mem.WriteBytes(frame + FakeRobloxWorld.GuiVisible, [1]);
        long desc = w.Mem.NewInstance("desc", "TextLabel", w.Mem.NewInstance("ImageLabel", "ImageLabel", frame));
        long c = w.Mem.NewInstance("Container", "Frame", w.Mem.NewInstance("Line001", "Frame", desc));
        foreach (var (text, x) in new[] { ("How many do you want? ", 0f), ("MAX: ", 220f), ("19", 270f) })
        {
            long group = w.Label("Group", c, text, x, 100);
            for (int i = 0; i < text.Length; i++)          // GPO's typing animation: one label per letter
                w.Label($"Char{i + 1:000}", group, text[i].ToString(), x + i * 10, 100);
        }
        w.Mem.NewInstance("count", "TextBox", frame);
        w.Mem.NewInstance("buy", "TextButton", frame);
        w.Mem.NewInstance("cancel", "TextButton", frame);
        var inst = new RobloxInstances(w.Mem);
        var q = new BaitShopGui(inst, () => w.LocalPlayer, new FishingBaitGui(inst, () => w.LocalPlayer)).Quantity();
        Assert.Equal("How many do you want? MAX: 19", q!.Text);
        Assert.Equal(19, CommonBaitRefill.Quantity(int.MaxValue, q.Text));
    }

    [Fact]
    public void Locator_FindsNearestVendor_AndStandsInsideItsRange()
    {
        var w = new World();
        w.Vendor(72, -1404);
        w.Vendor(-4.4f, -1404);
        var loc = new BaitVendorLocator(new RobloxInstances(w.Mem), () => w.Workspace, () => 0);
        Assert.Equal(2, loc.Vendors().Count);
        var near = loc.Nearest(new Vector3(80, 4.5f, -1413))!.Value;
        Assert.Equal(72, near.Position.X, 1);
        var stand = BaitVendorLocator.ApproachPoint(near, new Vector3(80, 4.5f, -1413));
        Assert.Equal(5, GpoPathPlanner.HorizontalDistance(stand, near.Position), 1); // half of the 10-stud range
    }

    [Fact]
    public void Locator_RescansWhenTheKnownVendorsAreFar_StreamedInVendorIsFound()
    {
        var w = new World();
        w.Vendor(-4.4f, -1404);                                 // the only vendor loaded at first
        long t = 0;
        var loc = new BaitVendorLocator(new RobloxInstances(w.Mem), () => w.Workspace, () => t);
        var me = new Vector3(80, 4.5f, -1430);
        Assert.Equal(-4.4f, loc.Nearest(me)!.Value.Position.X, 1);
        w.Vendor(80.9f, -1431.8f);                              // streamed in after walking over
        t = 1_000;
        Assert.Equal(-4.4f, loc.Nearest(me)!.Value.Position.X, 1); // no rescan within 2 s
        t = 2_500;
        Assert.Equal(80.9f, loc.Nearest(me)!.Value.Position.X, 1); // far → rescan → closest
    }

    /// <summary>Shop whose E prompt is visible only near the vendor; purchase completes immediately.</summary>
    private sealed class NearShop(Func<bool> nearVendor) : IBaitShopGui
    {
        public int Common = 5;
        public int? CommonCount() => Common;
        public int? LegendaryCount() => 0;
        public bool HasBaitPrompt() => nearVendor();
        public NpcChat? Chat() => null;
        public QuantityPrompt? Quantity() => null;
        public bool CountTextIs(string expected) => false;
    }

    [Fact]
    public void Macro_BaitLow_WalksToNearestVendor_ThenPressesE() => VendorWalk(promptRange: 10);

    [Fact]
    public void Macro_ShortPromptRange_KeepsWalkingUntilThePromptShows() => VendorWalk(promptRange: 2.5f);

    private static void VendorWalk(float promptRange)
    {
        var w = new World();
        w.Vendor(0, -20);
        var input = new FakeInput();
        var pos = new Vector3(0, 0, 0);
        (double X, double Z) look = (0, -1);
        var walker = new RouteWalker(input, () => pos, () => look);
        var shop = new NearShop(() => GpoPathPlanner.HorizontalDistance(pos, new Vector3(0, 0, -20)) <= promptRange);
        var refill = new CommonBaitRefill(shop, input, new GuiClicker(input, _ => { }),
            () => new RefillPolicy(RefillTrigger.CommonAtOrBelow, 9, 10, true, 25), sleep: _ => { });
        var settings = new SupaGPO.Core.Settings.FishingSettings();
        var macro = new GpoFishingMacro(input, new GpoFishingMacroTests.FakeScreen(), () => settings, () => 1234, () => 0,
            autoThread: false, fishingUi: () => FishingUiReading.Missing, commonRefill: refill,
            spotWalker: walker, position: () => pos,
            baitVendors: new BaitVendorLocator(new RobloxInstances(w.Mem), () => w.Workspace, () => 0));
        macro.Start();
        long t = 0;
        macro.Step(t); t += 350; macro.Step(t);                 // first cast
        for (int i = 0; i < 6 && macro.Phase != FishingPhase.WalkToSpot; i++) { t += 300; macro.Step(t); }
        Assert.Equal(FishingPhase.WalkToSpot, macro.Phase);
        Assert.Contains("vendor", macro.StatusText);

        for (int i = 0; i < 300 && macro.Phase == FishingPhase.WalkToSpot; i++)
        {
            t += 30;
            macro.Step(t);
            if (input.IsKeyHeld(RouteWalker.VK_W)) pos += new Vector3(0, 0, -1); // camera looks down -Z
        }
        float left = GpoPathPlanner.HorizontalDistance(pos, new Vector3(0, 0, -20));
        Assert.True(left <= promptRange, $"stopped {left} studs from the vendor");
        Assert.True(left > promptRange - 1.5f, $"walked past the prompt edge: {left}");   // stops when the prompt shows
        for (int i = 0; i < 6 && !input.Calls.Contains("KeyDown69"); i++) { t += 300; macro.Step(t); }
        Assert.Contains("KeyDown69", input.Calls);                // E at the vendor prompt
        macro.Stop();
    }

    [Fact]
    public void Start_BaitLow_BuysAtVendorFirst_ThenWalksToSavedSpot_ThenCasts()
    {
        var w = new World();
        w.Vendor(0, -20, range: 5);
        var input = new FakeInput();
        var pos = new Vector3(0, 0, 0);
        var walker = new RouteWalker(input, () => pos, () => (0, -1));
        var shop = new NearShop(() => GpoPathPlanner.HorizontalDistance(pos, new Vector3(0, 0, -20)) <= 5);
        var refill = new CommonBaitRefill(shop, input, new GuiClicker(input, _ => { }),
            () => new RefillPolicy(RefillTrigger.CommonAtOrBelow, 9, 10, true, 25), sleep: _ => { });
        var spot = new SupaGPO.Core.Settings.FishingSetup(0, 0, 12, 0, -1, 0, -1, 0.5, 0.5, DateTime.UtcNow);
        var settings = new SupaGPO.Core.Settings.FishingSettings();
        var macro = new GpoFishingMacro(input, new GpoFishingMacroTests.FakeScreen(), () => settings, () => 1234, () => 0,
            autoThread: false, fishingUi: () => FishingUiReading.Missing, commonRefill: refill, setup: () => spot,
            spotWalker: walker, position: () => pos,
            baitVendors: new BaitVendorLocator(new RobloxInstances(w.Mem), () => w.Workspace, () => 0));
        macro.Start();
        long t = 0;
        float closestToVendor = float.MaxValue;
        int ePressedAt = -1, castAt = -1;
        for (int i = 0; i < 3000 && castAt < 0; i++)
        {
            t += 30;
            macro.Step(t);
            if (input.IsKeyHeld(RouteWalker.VK_W)) pos += new Vector3(0, 0, -1);
            if (input.IsKeyHeld(RouteWalker.VK_S)) pos += new Vector3(0, 0, 1);
            closestToVendor = Math.Min(closestToVendor, GpoPathPlanner.HorizontalDistance(pos, new Vector3(0, 0, -20)));
            if (ePressedAt < 0 && input.Calls.Contains("KeyDown69")) { ePressedAt = i; shop.Common = 300; } // purchase lands
            if (input.Calls.Contains("LeftDown")) castAt = i;
        }
        Assert.True(closestToVendor <= 5, "went to the vendor first");
        Assert.True(ePressedAt >= 0, "pressed E at the vendor");
        Assert.True(castAt > ePressedAt, "cast only after buying");
        Assert.True(GpoPathPlanner.HorizontalDistance(pos, new Vector3(0, 0, 12)) <= FishingSpotApproach.ArriveStuds, "cast from the saved spot");
        macro.Stop();
    }
}
