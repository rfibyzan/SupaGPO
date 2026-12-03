using SupaGPO.Core.Fishing;
using SupaGPO.Core.Settings;
using SupaGPO.Core.Visual;

namespace SupaGPO.Core.Tests;

/// <summary>A GPO dialogue the macro did not open (a stray click on a proximity prompt) is closed before casting.</summary>
public class StrayDialogTests
{
    private static readonly PixelRect Client = new(0, 0, 800, 600);

    /// <summary>The bait vendor's "Would you like to purchase…?" dialogue; a click on No closes it.</summary>
    private sealed class Vendor(FakeInput input) : IBaitShopGui
    {
        public static readonly GuiRect Yes = new(150, 470, 120, 30), No = new(530, 470, 120, 30),
            Count = new(300, 300, 80, 20), Buy = new(300, 340, 60, 20), Cancel = new(400, 340, 60, 20);

        public bool ChatOpen = true, QtyOpen;
        public int Common = 200;

        public int? CommonCount() => Common;
        public int? LegendaryCount() => 0;
        public bool HasBaitPrompt() => true;
        public bool CountTextIs(string expected) => false;

        public NpcChat? Chat()
        {
            if (ChatOpen && ClickedAt(No)) ChatOpen = false;
            return ChatOpen ? new NpcChat("Would you like to purchase 1 Common Fish Baits for 45 Peli?", Yes, No, null) : null;
        }

        public QuantityPrompt? Quantity()
        {
            if (QtyOpen && ClickedAt(Cancel)) QtyOpen = false;
            return QtyOpen ? new QuantityPrompt("How many? MAX: 300", Count, Buy, Cancel, "") : null;
        }

        private bool ClickedAt(GuiRect r)
        {
            int move = input.Calls.LastIndexOf($"MoveCursor{(int)r.CenterX},{(int)r.CenterY}");
            return move >= 0 && input.Calls.Skip(move).Contains("LeftDown");
        }
    }

    private static (CommonBaitRefill Refill, Vendor Vendor, FakeInput Input) Make(int threshold = 9)
    {
        var input = new FakeInput();
        var vendor = new Vendor(input);
        var refill = new CommonBaitRefill(vendor, input, new GuiClicker(input, _ => { }),
            () => new RefillPolicy(RefillTrigger.CommonAtOrBelow, threshold, 10, false, 25), null, _ => { });
        return (refill, vendor, input);
    }

    [Fact]
    public void ChatOpen_ClicksNo()
    {
        var (refill, vendor, input) = Make();

        Assert.Equal("Would you like to purchase 1 Common Fish Baits for 45 Peli?", refill.CloseStrayDialog(Client));
        Assert.Contains($"MoveCursor{(int)Vendor.No.CenterX},{(int)Vendor.No.CenterY}", input.Calls);
        Assert.Null(vendor.Chat());
    }

    [Fact]
    public void QuantityOpen_ClicksCancel()
    {
        var (refill, vendor, _) = Make();
        vendor.ChatOpen = false;
        vendor.QtyOpen = true;

        Assert.NotNull(refill.CloseStrayDialog(Client));
        Assert.Null(vendor.Quantity());
    }

    [Fact]
    public void NothingOpen_ClicksNothing()
    {
        var (refill, vendor, input) = Make();
        vendor.ChatOpen = false;

        Assert.Null(refill.CloseStrayDialog(Client));
        Assert.DoesNotContain("LeftDown", input.Calls);
    }

    [Fact]
    public void WhileBuyingBait_LeavesTheDialogueAlone()
    {
        var (refill, vendor, input) = Make(threshold: 250);
        vendor.ChatOpen = false;
        for (long t = 0; t < 5000 && !refill.Busy; t += 250) refill.Tick(t, Client);
        Assert.True(refill.Busy);
        vendor.ChatOpen = true;
        int before = input.Calls.Count;

        Assert.Null(refill.CloseStrayDialog(Client));
        Assert.DoesNotContain("LeftDown", input.Calls.Skip(before));
    }

    [Fact]
    public void Macro_StrayDialogueBeforeCasting_ClosesItThenCasts()
    {
        var (refill, vendor, input) = Make();
        var settings = new FishingSettings(AutoRefillBait: false, RestoreCamera: false);
        var macro = new GpoFishingMacro(input, new GpoFishingMacroTests.FakeScreen(), () => settings, () => 1234, () => 0,
            autoThread: false, setup: () => new FishingSetup(0, 0, 0, 0, 1, 0, 1, 0.62, 0.1, DateTime.UtcNow),
            commonRefill: refill);
        macro.Start();
        for (long t = 0; t < 10_000 && macro.Phase != FishingPhase.CastUp; t += 10) macro.Step(t);

        Assert.Equal(FishingPhase.CastUp, macro.Phase);
        Assert.Null(vendor.Chat());
        int no = input.Calls.IndexOf($"MoveCursor{(int)Vendor.No.CenterX},{(int)Vendor.No.CenterY}");
        int cast = input.Calls.LastIndexOf("LeftDown");
        Assert.True(no >= 0 && no < input.Calls.LastIndexOf("MoveCursor496,60") && cast > no);
        macro.Stop();
    }
}
