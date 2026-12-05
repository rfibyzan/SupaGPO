using SupaGPO.Core.Fishing;
using SupaGPO.Core.Visual;
using Xunit;

namespace SupaGPO.Core.Tests;

public class CommonBaitRefillTests
{
    /// <summary>Scripted GPO shop: E opens the chat, "go" opens the quantity prompt, buy adds the bait.</summary>
    private sealed class Shop : IBaitShopGui
    {
        public int Common = 3, Legendary;
        public bool Prompt = true, ChatOpen, QtyOpen;
        public string Typed = "";
        public readonly GuiRect Go = new(100, 100, 40, 20), EndChat = new(200, 100, 40, 20),
            Count = new(100, 200, 60, 20), Buy = new(100, 240, 60, 20), Cancel = new(200, 240, 60, 20);

        public int? CommonCount() => Common;
        public int? LegendaryCount() => Legendary;
        public bool HasBaitPrompt() => Prompt;
        public NpcChat? Chat() => ChatOpen ? new NpcChat("Buy Common Fish Bait for 45 Peli?", Go, null, EndChat) : null;
        public QuantityPrompt? Quantity() => QtyOpen ? new QuantityPrompt("How many? MAX: 1,000", Count, Buy, Cancel, Typed) : null;
        public bool CountTextIs(string expected) => Typed == expected;
        public int? Wallet;
        public int? Peli() => Wallet;
    }

    private static readonly PixelRect Client = new(0, 0, 800, 600);

    private static (CommonBaitRefill Refill, Shop Shop, FakeInput Input) Make(int amount = 25, bool fillToMax = false,
        RefillTrigger trigger = RefillTrigger.CommonAtOrBelow, int threshold = 9, int every = 10, Func<int>? catches = null)
    {
        var shop = new Shop();
        var input = new FakeInput();
        var refill = new CommonBaitRefill(shop, input, new GuiClicker(input, _ => { }),
            () => new RefillPolicy(trigger, threshold, every, fillToMax, amount), catches, _ => { });
        return (refill, shop, input);
    }

    [Fact]
    public void AboveThreshold_DoesNothing()
    {
        var (r, shop, _) = Make(threshold: 50);
        shop.Common = 51;
        Assert.False(r.Tick(0, Client));
        shop.Common = 50;                         // at the threshold → due
        Assert.True(r.Tick(250, Client));
    }

    [Fact]
    public void FullBait_NeverBuys()
    {
        var (r, shop, input) = Make(trigger: RefillTrigger.EveryCatches, every: 1, catches: () => 99);
        shop.Common = CommonBaitRefill.MaxStored;
        Assert.False(r.Tick(0, Client));
        Assert.DoesNotContain("KeyDown69", input.Calls);
    }

    [Fact]
    public void EveryCatches_CountsFromLastPurchase()
    {
        int caught = 0;
        var (r, shop, input) = Make(trigger: RefillTrigger.EveryCatches, every: 3, catches: () => caught);
        shop.Common = 200;
        r.Reset();
        caught = 2;
        Assert.False(r.Tick(0, Client));
        caught = 3;
        Assert.True(r.Tick(250, Client));         // due, 500 ms debounce
        Assert.True(r.Tick(750, Client));
        Assert.Contains("KeyDown69", input.Calls);
    }

    [Fact]
    public void EveryCatches_KeepsCountingAcrossAStopAndStart()
    {
        int caught = 0;
        var (r, shop, input) = Make(trigger: RefillTrigger.EveryCatches, every: 3, catches: () => caught);
        shop.Common = 200;
        r.Reset();
        caught = 2;
        Assert.False(r.Tick(0, Client));
        r.Reset();                                // fishing stopped and started again
        caught = 3;
        Assert.True(r.Tick(250, Client));
        Assert.True(r.Tick(750, Client));
        Assert.Contains("KeyDown69", input.Calls);
    }

    [Fact]
    public void FillToMax_TypesShopMax()
    {
        var (r, shop, input) = Make(fillToMax: true);
        long t = 0;
        r.Tick(t, Client); t = 500; r.Tick(t, Client);
        shop.ChatOpen = true;
        t += 600; r.Tick(t, Client);
        shop.QtyOpen = true;                      // "MAX: 1,000"
        t += 600; r.Tick(t, Client);              // prime "1"
        shop.Typed = "1";
        t += 500; r.Tick(t, Client);              // type the max
        var typed = input.Calls.Where(c => c.StartsWith("TapKey")).Select(c => int.Parse(c[6..])).Where(k => k is >= 0x30 and <= 0x39);
        Assert.Equal("297", string.Concat(typed.Select(k => (char)k)));    // MAX 1000, capped to 300 - 3 held
        Assert.DoesNotContain("TapKey8", input.Calls);                      // click clears the box: no Backspace
    }

    [Fact]
    public void EnoughCommon_DoesNothing()
    {
        var (r, shop, _) = Make();
        shop.Common = 10;
        Assert.False(r.Tick(0, Client));
    }

    [Fact]
    public void LowCommon_NoPrompt_WaitsAtVendorMessage()
    {
        var (r, shop, input) = Make();
        shop.Prompt = false;
        Assert.True(r.Tick(0, Client));        // low since 0, 500 ms debounce
        Assert.True(r.Tick(500, Client));
        Assert.Equal("Bait low · stand by the Common Fish Bait E prompt", r.Status);
        Assert.DoesNotContain("KeyDown69", input.Calls);
    }

    [Fact]
    public void FullPurchase_PressesE_TypesAmount_Buys_AndCloses()
    {
        var (r, shop, input) = Make(amount: 25);
        long t = 0;
        r.Tick(t, Client);                     // low detected
        t = 500; r.Tick(t, Client);            // press E
        Assert.Contains("KeyDown69", input.Calls);
        shop.ChatOpen = true;

        t += 600; r.Tick(t, Client);           // dialogue: Common Fish / 45 Peli → click go
        Assert.Contains("MoveCursor120,110", input.Calls);
        shop.QtyOpen = true;

        t += 600; r.Tick(t, Client);           // prime the box with "1"
        shop.Typed = "1";
        t += 500; r.Tick(t, Client);           // type 25
        Assert.Contains($"TapKey{(int)'2'}", input.Calls);
        Assert.Contains($"TapKey{(int)'5'}", input.Calls);
        shop.Typed = "25";
        t += 500; r.Tick(t, Client);           // verified
        t += 250; r.Tick(t, Client);           // click buy
        Assert.Contains("MoveCursor130,250", input.Calls);
        shop.Common += 25;
        shop.QtyOpen = false;

        t += 750; r.Tick(t, Client);           // count rose → click endChat
        Assert.Contains("MoveCursor220,110", input.Calls);
        shop.ChatOpen = false;
        t += 600; r.Tick(t, Client);           // dialogue gone → idle
        Assert.False(r.Busy);
        Assert.False(r.Tick(t + 1000, Client)); // 28 common bait: no refill
    }

    [Fact]
    public void WrongAmountInBox_IsRetyped_ThenCancelledWithoutBuying()
    {
        var (r, shop, input) = Make(amount: 19);
        long t = 0;
        r.Tick(t, Client); t = 500; r.Tick(t, Client);
        shop.ChatOpen = true;
        t += 600; r.Tick(t, Client);
        shop.QtyOpen = true;
        t += 600; r.Tick(t, Client);              // amount chosen
        for (int i = 0; i < 3; i++)
        {
            t += 500; r.Tick(t, Client);          // type
            shop.Typed = "1919";                  // the game kept the old text
            t += 500; r.Tick(t, Client);          // check fails
        }
        Assert.Equal(3, input.Calls.Count(c => c == $"TapKey{(int)'9'}"));
        Assert.DoesNotContain("MoveCursor130,250", input.Calls);          // Buy never pressed
        Assert.Contains("MoveCursor230,250", input.Calls);                // Cancel pressed
        Assert.Contains("cancelled", r.Status);
    }

    [Theory]
    [InlineData(": 12,663", 12663)]
    [InlineData("12663", 12663)]
    [InlineData(": ", null)]
    public void ParsePeli(string text, int? peli) => Assert.Equal(peli, BaitShopGui.ParsePeli(text));

    [Fact]
    public void NotEnoughPeli_SkipsWithoutBlockingFishing()
    {
        var (r, shop, input) = Make();
        shop.Wallet = 44;
        Assert.False(r.Tick(0, Client));
        Assert.Contains("Not enough Peli", r.Status);
        Assert.DoesNotContain("KeyDown69", input.Calls);
    }

    [Fact]
    public void DueButShort_WhenThePeliDoesNotPayForTheWholePurchase()
    {
        var (r, shop, _) = Make(fillToMax: true);       // 3 held → 297 to the cap: 13,365 Peli
        shop.Wallet = 13_364;
        Assert.True(r.DueButShort(0));
        shop.Wallet = 13_365;
        Assert.False(r.DueButShort(0));
        shop.Wallet = null;                              // unreadable: buy as usual
        Assert.False(r.DueButShort(0));
        shop.Common = 10; shop.Wallet = 0;               // above the threshold: nothing due
        Assert.False(r.DueButShort(0));
    }

    [Fact]
    public void DueButShort_FixedAmount_CostsThatAmount()
    {
        var (r, shop, _) = Make(amount: 25);            // 25 × 45 = 1,125 Peli
        shop.Wallet = 1_124;
        Assert.True(r.DueButShort(0));
        shop.Wallet = 1_125;
        Assert.False(r.DueButShort(0));
    }

    [Fact]
    public void Amount_IsCappedByPeli()
    {
        var (r, shop, input) = Make(fillToMax: true);
        shop.Wallet = 450;                               // 10 baits
        long t = 0;
        r.Tick(t, Client); t = 500; r.Tick(t, Client);
        shop.ChatOpen = true;
        t += 600; r.Tick(t, Client);
        shop.QtyOpen = true;
        t += 600; r.Tick(t, Client);
        t += 500; r.Tick(t, Client);
        var typed = input.Calls.Where(c => c.StartsWith("TapKey")).Select(c => int.Parse(c[6..])).Where(k => k is >= 0x30 and <= 0x39);
        Assert.Equal("10", string.Concat(typed.Select(k => (char)k)));
    }

    [Theory]
    [InlineData(25, "MAX: 1,000", 25)]
    [InlineData(25, "max:12", 12)]
    [InlineData(0, "MAX: 50", 1)]
    [InlineData(20000, "MAX: 99999", 9999)]
    [InlineData(25, "no limit", 0)]
    public void Quantity_IsCappedByMax(int amount, string text, int qty) => Assert.Equal(qty, CommonBaitRefill.Quantity(amount, text));
}
