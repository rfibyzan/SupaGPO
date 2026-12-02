using SupaGPO.Core.Fishing;
using SupaGPO.Core.Settings;
using SupaGPO.Core.Visual;
using Xunit;

namespace SupaGPO.Core.Tests;

/// <summary>
/// Buying Common bait and selling fish run as one errand: buy first when the Peli pays for the bait (the sale
/// then refills the wallet up to the cap), sell first only when it does not.
/// </summary>
public class BaitAndFishOrderTests
{
    /// <summary>
    /// The bait vendor and the Fish Buyer side by side, sharing one wallet. Reacts to the macro's keys and
    /// clicks the way GPO does: E/T open the NPC chat, the buttons open the quantity prompt, the shop, etc.
    /// </summary>
    private sealed class Game(FakeInput input) : IBaitShopGui, IFishSellerGui
    {
        public int Wallet;
        public int Common = 3;
        public readonly List<FishOffer> Stock = new();
        /// <summary>"bait" for each E at the vendor, "buyer" for each T at the Fish Buyer, in order.</summary>
        public readonly List<string> Visits = new();

        private static readonly GuiRect Go = new(100, 100, 40, 20), EndChat = new(200, 100, 40, 20),
            Count = new(100, 200, 60, 20), Buy = new(100, 240, 60, 20), Cancel = new(200, 240, 60, 20),
            Sure = new(100, 500, 60, 20), List = new(100, 100, 300, 300), Close = new(420, 80, 20, 20),
            Accept = new(200, 300, 80, 20), Decline = new(320, 300, 80, 20);

        private int _seen;
        private string? _cursor;
        private bool _baitChat, _qty, _typing, _sellChat, _shop;
        private string _typed = "";
        private string? _confirm;
        private (int Index, bool All)? _pending;

        public static FishOffer Fish(string name, int price, int count) =>
            new(name, price, count, FishRarity.Rare, new GuiRect(110, 110, 50, 20), new GuiRect(110, 140, 50, 20));

        public void Sync()
        {
            for (; _seen < input.Calls.Count; _seen++)
            {
                string c = input.Calls[_seen];
                if (c.StartsWith("MoveCursor")) { _cursor = c[10..]; continue; }
                if (c == "KeyDown69") { Visits.Add("bait"); _baitChat = true; continue; }
                if (c == $"KeyDown{(int)'T'}") { Visits.Add("buyer"); _sellChat = true; continue; }
                if (c.StartsWith("TapKey") && _typing && int.Parse(c[6..]) is >= 0x30 and <= 0x39 and var k) { _typed += (char)k; continue; }
                if (c != "LeftDown" || _cursor is null) continue;
                string at = _cursor;
                _cursor = null;                                    // a click uses up the hover
                if (at == Center(Go) && _baitChat) _qty = true;
                else if (at == Center(Count) && _qty) { _typing = true; _typed = ""; }
                else if (at == Center(Buy) && _qty)
                {
                    int n = int.Parse(_typed);
                    Common += n;
                    Wallet -= n * CommonBaitRefill.PricePeli;
                    _qty = _typing = false;
                }
                else if (at == Center(Cancel)) _qty = _typing = false;
                else if (at == Center(EndChat) && _baitChat) _baitChat = false;
                else if (at == Center(Sure) && _sellChat) { _sellChat = false; _shop = true; }
                else if (_shop && Stock.Count > 0 && at == Center(Stock[0].SellAll!.Value))
                {
                    _pending = (0, true);
                    _confirm = $"Sell ALL [{Stock[0].Count}] {Stock[0].Name} for {Stock[0].Count * Stock[0].Price} Peli?";
                }
                else if (_shop && Stock.Count > 0 && at == Center(Stock[0].Sell!.Value))
                {
                    _pending = (0, false);
                    _confirm = $"Sell [1] {Stock[0].Name} for {Stock[0].Price} Peli?";
                }
                else if (at == Center(Accept) && _pending is { } p)
                {
                    var f = Stock[p.Index];
                    int sold = p.All ? f.Count : 1;
                    Wallet = Math.Min(FishSellRunner.DefaultPeliCap, Wallet + sold * f.Price);
                    Stock[p.Index] = f with { Count = f.Count - sold };
                    _pending = null;
                    _confirm = null;
                }
                else if (at == Center(Decline)) { _pending = null; _confirm = null; }
                else if (at == Center(Close)) _shop = false;
            }
        }

        private static string Center(GuiRect r) => $"{(int)r.CenterX},{(int)r.CenterY}";

        public int? CommonCount() => Common;
        public int? LegendaryCount() => 0;
        public bool HasBaitPrompt() => true;
        public NpcChat? Chat() =>
            _baitChat ? new NpcChat("Would you like to purchase Common Fish Baits for 45 Peli?", Go, null, EndChat)
            : _sellChat ? new NpcChat("If you have any fishes I would be happy to take them", Sure, null, null)
            : null;
        public QuantityPrompt? Quantity() => _qty ? new QuantityPrompt("How many? MAX: 1,000", Count, Buy, Cancel, _typed) : null;
        public bool CountTextIs(string expected) => _typed == expected;
        public int? Peli() => Wallet;
        public bool BuyerPromptVisible(out ushort key) { key = 'T'; return true; }
        public FishShop? Shop() => _shop ? new FishShop(Stock.Where(f => f.Count > 0).ToList(), List, Close) : null;
        public SellConfirmation? Confirmation() => _confirm is null ? null : new SellConfirmation(_confirm, Accept, Decline);
    }

    private sealed class Run
    {
        public readonly FakeInput Input = new();
        public readonly Game Game;
        public readonly GpoFishingMacro Macro;
        private long _t;

        public Run(int wallet, int common, params FishOffer[] stock)
        {
            Game = new Game(Input) { Wallet = wallet, Common = common };
            Game.Stock.AddRange(stock);
            var settings = new FishingSettings() with
            {
                AutoRefillBait = true, AutoSellFish = true, EquipOnStart = false,
                RefillWhen = RefillTrigger.CommonAtOrBelow, RefillThreshold = 9, RefillFillToMax = true, SellEveryCatches = 25,
            };
            GpoFishingMacro? macro = null;
            var clicker = new GuiClicker(Input, _ => { });
            var refill = new CommonBaitRefill(Game, Input, clicker,
                () => new RefillPolicy(settings.RefillWhen, settings.RefillThreshold, settings.RefillEvery, settings.RefillFillToMax, settings.RefillAmount),
                () => macro!.Minigames, _ => { });
            var sell = new FishSellRunner(Game, Input, clicker,
                () => new FishSellPolicy(settings.AutoSellFish, settings.SellEveryCatches), () => macro!.Minigames, _ => { });
            macro = new GpoFishingMacro(Input, new GpoFishingMacroTests.FakeScreen(), () => settings, () => 1234, () => _t,
                autoThread: false, fishingUi: () => FishingUiReading.Missing, commonRefill: refill, fishSell: sell);
            Macro = macro;
            Macro.Start();
        }

        public void For(int ms)
        {
            for (long end = _t + ms; _t < end; _t += 50)
            {
                Macro.Step(_t);
                Game.Sync();
            }
        }
    }

    private const int Price = 2_283, Fish = 28;     // one Rare stack: 63,924 Peli
    private const int FullCost = 297 * CommonBaitRefill.PricePeli; // 3 held → 297 to the 300 cap: 13,365 Peli

    [Fact]
    public void EnoughPeli_BuysBaitFirst_ThenSellsFish()
    {
        var run = new Run(wallet: 100_000, common: 3, Game.Fish("Fangfish", Price, Fish));
        run.For(30_000);
        Assert.Equal(["bait", "buyer"], run.Game.Visits);
        Assert.Equal(CommonBaitRefill.MaxStored, run.Game.Common);
        Assert.Equal(100_000 - FullCost + Fish * Price, run.Game.Wallet);
        run.Macro.Stop();
    }

    [Fact]
    public void NotEnoughPeli_SellsFishFirst_ThenBuysBait_WithoutASecondSale()
    {
        var run = new Run(wallet: 1_000, common: 3, Game.Fish("Fangfish", Price, Fish));
        run.For(30_000);
        Assert.Equal(["buyer", "bait"], run.Game.Visits);
        Assert.Equal(CommonBaitRefill.MaxStored, run.Game.Common);
        Assert.Equal(1_000 + Fish * Price - FullCost, run.Game.Wallet);
        run.Macro.Stop();
    }

    [Fact]
    public void BaitPurchaseBetweenCasts_IsFollowedByASale()
    {
        var run = new Run(wallet: 100_000, common: 300);
        run.For(10_000);                                   // the start-up sale: nothing to sell
        Assert.Equal(["buyer"], run.Game.Visits);
        run.Game.Common = 3;                               // bait used up while fishing
        run.Game.Stock.Add(Game.Fish("Fangfish", Price, Fish));
        run.For(30_000);
        Assert.Equal(["buyer", "bait", "buyer"], run.Game.Visits);
        Assert.Equal(100_000 - FullCost + Fish * Price, run.Game.Wallet);
        run.Macro.Stop();
    }

    [Fact]
    public void NotEnoughPeli_AndNothingToSell_DoesNotKeepWalkingToTheBuyer()
    {
        var run = new Run(wallet: 20, common: 3);
        run.For(80_000);                                   // past the 60 s "not enough Peli" back-off
        Assert.Equal(["buyer"], run.Game.Visits);
        Assert.Equal(3, run.Game.Common);
        run.Macro.Stop();
    }
}
