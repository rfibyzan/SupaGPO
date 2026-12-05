using System.Linq;
using SupaGPO.Core.Fishing;
using SupaGPO.Core.Visual;
using Xunit;

namespace SupaGPO.Core.Tests;

public class FishSellerTests
{
    private static List<(float, float, float, float)> Colors(params (float R, float G, float B)[] c) =>
        c.Select((k, i) => ((float)i / Math.Max(1, c.Length - 1), k.R, k.G, k.B)).ToList();

    [Fact]
    public void Classify_MatchesTheShopFrameColours()
    {
        Assert.Equal(FishRarity.Common, FishSellerGui.Classify(Colors((1, 1, 1), (1, 1, 1))));
        Assert.Equal(FishRarity.Rare, FishSellerGui.Classify(Colors((1, 1, 1), (0, 1, 1))));
        Assert.Equal(FishRarity.Epic, FishSellerGui.Classify(Colors((0.67f, 0.67f, 1), (0.67f, 0.67f, 1), (0.33f, 0.33f, 1))));
        Assert.Equal(FishRarity.Legendary, FishSellerGui.Classify(Colors((0, 0.18f, 1), (0, 1, 0.96f), (0, 1, 0.1f), (0.75f, 1, 0), (1, 0.39f, 0), (1, 0, 0.47f), (0.68f, 0, 1), (0, 0.18f, 1))));
        Assert.Equal(FishRarity.Unknown, FishSellerGui.Classify(Colors((1, 0.5f, 0), (1, 0, 0))));
    }

    private static FishOffer Fish(string name, FishRarity r, int price, int count) =>
        new(name, price, count, r, new GuiRect(100, 100, 50, 20), new GuiRect(100, 130, 50, 20));

    private static readonly IReadOnlySet<FishRarity> CommonRareEpic = FishSellPolicy.DefaultRarities;

    [Fact]
    public void Choose_NearTheCap_SellsNothingThatWouldGoOver()
    {
        var fish = new[] { Fish("Rare", FishRarity.Rare, 2500, 10), Fish("Common", FishRarity.Common, 100, 10) };
        Assert.Null(FishSellerGui.Choose(fish, 999_957, 1_000_000, CommonRareEpic));   // nothing fits 43 Peli of room
        Assert.Null(FishSellerGui.Choose(fish, 1_000_000, 1_000_000, CommonRareEpic)); // at the cap: sell nothing
    }

    [Fact]
    public void Choose_StacksThatFitFirst_ThenSinglesThatFit_NeverLegendaryByDefault()
    {
        var fish = new[]
        {
            Fish("Legend", FishRarity.Legendary, 14_000, 5),
            Fish("Rare", FishRarity.Rare, 2_000, 30),        // 60,000
            Fish("Epic", FishRarity.Epic, 10_000, 1),
            Fish("Common", FishRarity.Common, 200, 3),
        };
        var a = FishSellerGui.Choose(fish, 900_000, 1_000_000, CommonRareEpic)!.Value;      // room 100,000
        Assert.Equal(("Rare", true), (a.Fish.Name, a.All));
        var b = FishSellerGui.Choose(fish, 990_000, 1_000_000, CommonRareEpic)!.Value;      // room 10,000: Epic stack fits
        Assert.Equal("Epic", b.Fish.Name);
        var c = FishSellerGui.Choose(fish.Where(f => f.Name != "Epic"), 995_000, 1_000_000, CommonRareEpic)!.Value; // room 5,000
        Assert.Equal(("Common", true), (c.Fish.Name, c.All));             // the whole Common stack (600) fits
        var d = FishSellerGui.Choose(fish.Where(f => f.Name is "Rare" or "Legend"), 995_000, 1_000_000, CommonRareEpic)!.Value;
        Assert.Equal(("Rare", false), (d.Fish.Name, d.All));               // Rare stack too big: one Rare (2,000)
        Assert.Null(FishSellerGui.Choose(new[] { Fish("Legend", FishRarity.Legendary, 14_000, 5) }, 0, 1_000_000, CommonRareEpic));
    }

    [Fact]
    public void Choose_OnlyTheTickedRarities_LegendaryIncludedWhenTicked()
    {
        var fish = new[]
        {
            Fish("Legend", FishRarity.Legendary, 14_000, 5),
            Fish("Rare", FishRarity.Rare, 2_000, 30),
            Fish("Odd", FishRarity.Unknown, 50_000, 1),
        };
        var legendaryOnly = new HashSet<FishRarity> { FishRarity.Legendary };
        var pick = FishSellerGui.Choose(fish, 0, 1_000_000, legendaryOnly)!.Value;
        Assert.Equal(("Legend", true), (pick.Fish.Name, pick.All));
        Assert.Null(FishSellerGui.Choose(fish.Where(f => f.Name != "Legend"), 0, 1_000_000, legendaryOnly));
        // A fish whose rarity could not be read is never sold, whatever is ticked.
        var all = new HashSet<FishRarity> { FishRarity.Common, FishRarity.Rare, FishRarity.Epic, FishRarity.Legendary };
        Assert.DoesNotContain(fish, f => f.Name == "Odd" && f.Sellable(all));
    }

    [Fact]
    public void Choose_EpicStackWouldGoOverTheCap_SellsEpicOneByOneInstead()
    {
        // 990,000 Peli, 30 Epic at 2,000 (Sell All = 60,000 → 1,050,000): sell single Epic while they fit.
        var fish = new[] { Fish("Epic", FishRarity.Epic, 2_000, 30) };
        int peli = 990_000, sold = 0;
        while (FishSellerGui.Choose(fish, peli, 1_000_000, CommonRareEpic) is { } pick)
        {
            Assert.False(pick.All);
            peli += pick.Fish.Price;
            fish[0] = fish[0] with { Count = fish[0].Count - 1 };
            sold++;
        }
        Assert.Equal(5, sold);
        Assert.Equal(1_000_000, peli);
    }

    /// <summary>Scripted Fish Buyer: T opens the chat, Sure opens the shop, clicks sell.</summary>
    private sealed class Buyer : IFishSellerGui
    {
        public int Wallet = 990_000;
        public bool Prompt = true, ChatOpen, ShopOpen, BarOpen = true;
        public readonly List<FishOffer> Stock = new();
        public static readonly GuiRect List = new(100, 100, 300, 300), Close = new(420, 80, 20, 20),
            Sure = new(100, 500, 60, 20), Dots = new(200, 500, 60, 20);
        public int? Peli() => Wallet;
        public bool BuyerPromptVisible(out ushort key) { key = 'T'; return Prompt; }
        public bool LateBar;
        public NpcChat? Chat() => LateBar ? new NpcChat("Lets see what you got!", null, null, Dots) : ChatOpen
            ? new NpcChat(ShopOpen ? "Lets see what you got!" : "If you have any fishes I would be happy to take them", ShopOpen ? null : Sure, null, ShopOpen && BarOpen ? Dots : null)
            : null;
        /// <summary>
        /// Like the live game (2026-12-02): FishSellerGui/Main stays Visible while the shop is closed, so its
        /// fish list reads the same whether or not the shop is on screen.
        /// </summary>
        public bool ShopReadableWhenClosed;
        public FishShop? Shop() => ShopOpen || ShopReadableWhenClosed ? new FishShop(Stock, List, Close) : null;
        public string? ConfirmText;
        public static readonly GuiRect Accept = new(200, 300, 80, 20), Decline = new(320, 300, 80, 20);
        public SellConfirmation? Confirmation() => ConfirmText is null ? null : new SellConfirmation(ConfirmText, Accept, Decline);
    }

    private static (FishSellRunner Runner, Buyer Buyer, FakeInput Input) Make()
    {
        var buyer = new Buyer();
        var input = new FakeInput();
        var runner = new FishSellRunner(buyer, input, new GuiClicker(input, _ => { }), () => new FishSellPolicy(true, 25), null, _ => { });
        runner.Reset();
        runner.Request();
        return (runner, buyer, input);
    }

    private static readonly PixelRect Client = new(0, 0, 800, 600);

    [Fact]
    public void Runner_TalksOpensShop_SellsToTheCap_KeepsLegendary_AndCloses()
    {
        var (r, b, input) = Make();
        b.Stock.Add(new FishOffer("Fangfish", 2_283, 28, FishRarity.Rare, new GuiRect(110, 110, 50, 20), new GuiRect(110, 140, 50, 20)));
        b.Stock.Add(new FishOffer("Golden Tigerfin", 14_253, 1, FishRarity.Legendary, new GuiRect(250, 110, 50, 20), new GuiRect(250, 140, 50, 20)));
        long t = 0;
        Assert.True(r.Tick(t, Client));                       // press T
        Assert.Contains($"KeyDown{(int)'T'}", input.Calls);
        b.ChatOpen = true;
        t += 600; r.Tick(t, Client);                          // Sure
        Assert.Contains("MoveCursor130,510", input.Calls);
        b.ShopOpen = true;
        t += 800; r.Tick(t, Client);                          // close the dialogue bar with "..."
        Assert.Contains("MoveCursor230,510", input.Calls);
        b.BarOpen = false;
        for (int i = 0; i < 40 && r.Busy; i++)
        {
            t += 700;
            int clicksBefore = input.Calls.Count(c => c == "LeftDown");
            r.Tick(t, Client);
            string? last = input.Calls.LastOrDefault(c => c.StartsWith("MoveCursor"));
            bool clicked = input.Calls.Count(c => c == "LeftDown") > clicksBefore;
            if (clicked && last == "MoveCursor135,120") b.ConfirmText = "Sell [1] Fangfish for 2283 Peli?"; // confirmation pops up
            if (clicked && last == "MoveCursor240,310")
            {
                // Accept: the game pays out and the stack shrinks
                var f = b.Stock[0];
                b.Wallet = Math.Min(1_000_000, b.Wallet + f.Price);
                b.Stock[0] = f with { Count = f.Count - 1 };
                b.ConfirmText = null;
            }
            if (input.Calls.LastOrDefault(c => c.StartsWith("MoveCursor")) == "MoveCursor430,90") b.ShopOpen = false; // X
        }
        Assert.False(r.Busy);
        Assert.Equal(999_132, b.Wallet);                      // 4 × 2,283 fit; a fifth would go over the cap and lose Peli
        Assert.Equal(24, b.Stock[0].Count);
        Assert.DoesNotContain("MoveCursor275,120", input.Calls); // Golden Tigerfin (Legendary) never touched
        Assert.DoesNotContain("MoveCursor275,150", input.Calls);
    }

    /// <summary>
    /// Runs a whole sale against the scripted buyer: any Sell / Sell All click brings up its confirmation and Accept
    /// sells it. <paramref name="payLate"/> = the Peli shown only goes up once the shop has closed.
    /// </summary>
    private static void SellAll(FishSellRunner r, Buyer b, FakeInput input, bool payLate = false)
    {
        int owed = 0;
        (int Index, bool All)? pending = null;
        static string Center(GuiRect g) => $"MoveCursor{(int)(g.X + g.W / 2)},{(int)(g.Y + g.H / 2)}";
        long t = 0;
        b.ChatOpen = true; b.ShopOpen = true; b.BarOpen = false;
        for (int i = 0; i < 200 && (i == 0 || r.Busy); i++)
        {
            int clicksBefore = input.Calls.Count(c => c == "LeftDown");
            r.Tick(t, Client);
            t += 700;
            if (input.Calls.Count(c => c == "LeftDown") == clicksBefore) continue;
            string last = input.Calls.Last(c => c.StartsWith("MoveCursor"));
            for (int k = 0; k < b.Stock.Count; k++)
            {
                var f = b.Stock[k];
                if (f.SellAll is GuiRect all && last == Center(all)) { pending = (k, true); b.ConfirmText = $"Sell ALL [{f.Count}] {f.Name} for {f.Price * f.Count} Peli?"; }
                if (f.Sell is GuiRect one && last == Center(one)) { pending = (k, false); b.ConfirmText = $"Sell 1 {f.Name} for {f.Price} Peli?"; }
            }
            if (last == Center(Buyer.Accept) && pending is { } p)
            {
                var f = b.Stock[p.Index];
                int n = p.All ? f.Count : 1;
                if (payLate) owed += f.Price * n; else b.Wallet = Math.Min(1_000_000, b.Wallet + f.Price * n);
                b.Stock[p.Index] = f with { Count = f.Count - n };
                b.ConfirmText = null;
                pending = null;
            }
            if (last == Center(Buyer.Close)) { b.ShopOpen = false; b.ChatOpen = false; }
        }
        b.Wallet = Math.Min(1_000_000, b.Wallet + owed);
    }

    private static FishOffer Offer(string name, FishRarity rarity, int price, int count, int column) =>
        new(name, price, count, rarity, new GuiRect(110 + column * 100, 110, 50, 20), new GuiRect(110 + column * 100, 140, 50, 20));

    [Fact]
    public void Runner_SellsLegendary_WhenItIsTicked()
    {
        var buyer = new Buyer { Wallet = 0 };
        var input = new FakeInput();
        var policy = new FishSellPolicy(true, 25, Rarities: new HashSet<FishRarity> { FishRarity.Legendary });
        var r = new FishSellRunner(buyer, input, new GuiClicker(input, _ => { }), () => policy, null, _ => { });
        r.Reset(); r.Request();
        buyer.Stock.Add(Offer("Golden Tigerfin", FishRarity.Legendary, 14_253, 3, 0));
        buyer.Stock.Add(Offer("Fangfish", FishRarity.Rare, 2_283, 5, 1));

        SellAll(r, buyer, input);

        Assert.Equal(0, buyer.Stock[0].Count);                 // Legendary sold
        Assert.Equal(5, buyer.Stock[1].Count);                 // Rare not ticked: kept
        Assert.Equal(3 * 14_253, buyer.Wallet);
    }

    [Fact]
    public void Runner_NeverGoesOverTheCap_EvenWhenThePeliShownLagsBehind()
    {
        var buyer = new Buyer { Wallet = 900_000 };
        var input = new FakeInput();
        var r = new FishSellRunner(buyer, input, new GuiClicker(input, _ => { }), () => new FishSellPolicy(true, 25), null, _ => { });
        r.Reset(); r.Request();
        buyer.Stock.Add(Offer("Fangfish", FishRarity.Rare, 2_000, 30, 0));     // 60,000
        buyer.Stock.Add(Offer("Skeletal Shark", FishRarity.Epic, 2_000, 30, 1)); // 60,000

        SellAll(r, buyer, input, payLate: true);

        // One stack (60,000) and then singles up to 1,000,000; not both stacks (1,020,000).
        Assert.Equal(1_000_000, buyer.Wallet);
        Assert.Equal(10, buyer.Stock.Sum(f => f.Count));
    }

    [Theory]
    [InlineData("Sell ALL [36] Crimson Snappers for 69984 Peli?", "Crimson Snapper", true, true)]
    [InlineData("Sell [1] Crimson Snapper for 1944 Peli?", "Crimson Snapper", false, true)]
    [InlineData("Sell ALL [1] Golden Tigerfin for 14253 Peli?", "Tigerfin", true, false)]
    [InlineData("Sell [1] Crimson Snapper for 1944 Peli?", "Crimson Snapper", true, false)]
    // Live 2026-12-03: a single sale has no brackets, and every one of them was declined.
    [InlineData("Sell 1 Crimson Snapper for 2976 Peli?", "Crimson Snapper", false, true)]
    [InlineData("Sell 1 Skeletal Shark for 13989 Peli?", "Skeletal Shark", false, true)]
    [InlineData("Sell 1 Golden Tigerfin for 14253 Peli?", "Tigerfin", false, false)]
    [InlineData("Sell 1 Crimson Snapper for 2976 Peli?", "Crimson Snapper", true, false)]
    public void IsOurSale_MatchesNameAndKindExactly(string text, string fish, bool all, bool ok) =>
        Assert.Equal(ok, FishSellRunner.IsOurSale(text, fish, all));

    [Fact]
    public void Runner_DeclinesAPromptForAnotherFish()
    {
        var (r, b, input) = Make();
        b.Stock.Add(new FishOffer("Tigerfin", 228, 3, FishRarity.Common, new GuiRect(110, 110, 50, 20), new GuiRect(110, 140, 50, 20)));
        b.ChatOpen = true; b.ShopOpen = true; b.BarOpen = false;
        long t = 0;
        r.Tick(t, Client);                                    // T
        t += 600; r.Tick(t, Client);                          // shop open
        t += 800; r.Tick(t, Client);                          // shop ready
        t += 700; r.Tick(t, Client);                          // click Sell All Tigerfin
        Assert.Contains("MoveCursor135,150", input.Calls);
        b.ConfirmText = "Sell ALL [1] Golden Tigerfin for 14253 Peli?"; // not what we clicked
        t += 700; r.Tick(t, Client);
        Assert.Contains("MoveCursor360,310", input.Calls);    // Decline
        Assert.DoesNotContain("MoveCursor240,310", input.Calls); // never Accept
    }

    [Fact]
    public void Runner_ClosesTheDialogueBarThatReappearsAfterTheShopCloses()
    {
        var (r, b, input) = Make();
        b.ChatOpen = true; b.ShopOpen = true; b.BarOpen = false;   // nothing sellable: straight to closing
        long t = 0;
        r.Tick(t, Client); t += 600; r.Tick(t, Client); t += 800; r.Tick(t, Client); t += 700; r.Tick(t, Client);
        t += 300; r.Tick(t, Client);                               // X
        Assert.Contains("MoveCursor430,90", input.Calls);
        b.ShopOpen = false; b.ChatOpen = false;
        t += 600; r.Tick(t, Client);                               // no dialogue yet: keep waiting
        Assert.True(r.Busy);
        b.LateBar = true;                                          // "Lets see what you got!" shows up
        t += 400; r.Tick(t, Client);
        Assert.Contains("MoveCursor230,510", input.Calls);          // "..." clicked
        b.LateBar = false;
        for (int i = 0; i < 6 && r.Busy; i++) { t += 300; r.Tick(t, Client); }
        Assert.False(r.Busy);
    }

    [Fact]
    public void Runner_KeepsClickingDotsUntilTheBarCloses_ThenSells()
    {
        var (r, b, input) = Make();
        b.Stock.Add(new FishOffer("Tigerfin", 228, 3, FishRarity.Common, new GuiRect(110, 110, 50, 20), new GuiRect(110, 140, 50, 20)));
        b.ChatOpen = true; b.ShopOpen = true; b.BarOpen = true;
        long t = 0;
        r.Tick(t, Client); t += 600; r.Tick(t, Client);           // T, shop open
        for (int i = 0; i < 2; i++) { t += 600; r.Tick(t, Client); } // first click only finishes the typing
        Assert.Equal(2, input.Calls.Count(c => c == "MoveCursor230,510"));
        Assert.DoesNotContain("MoveCursor135,150", input.Calls); // no selling while the bar is up
        b.BarOpen = false;
        for (int i = 0; i < 3; i++) { t += 700; r.Tick(t, Client); }
        Assert.Contains("MoveCursor135,150", input.Calls);       // Sell All Tigerfin
    }

    [Fact]
    public void Runner_ScrollsTheListToAButtonBelowIt()
    {
        var (r, b, input) = Make();
        b.Stock.Add(new FishOffer("Tigerfin", 228, 3, FishRarity.Common, new GuiRect(110, 600, 50, 20), new GuiRect(110, 630, 50, 20)));
        b.ChatOpen = true; b.ShopOpen = true; b.BarOpen = false;
        long t = 0;
        r.Tick(t, Client);                                    // T
        t += 600; r.Tick(t, Client);                          // shop already open
        t += 800; r.Tick(t, Client);                          // selling: button below the list
        t += 700; r.Tick(t, Client);
        Assert.Contains("Wheel-120", input.Calls);
        int wheel = input.Calls.IndexOf("Wheel-120");
        Assert.Equal("MoveCursor250,250", input.Calls.Take(wheel).Last(c => c.StartsWith("MoveCursor")));   // hovered over the list right before the wheel

        // The button never moves (wheel went to the camera): stop wheeling after a few tries.
        for (int i = 0; i < 20; i++) { t += 700; r.Tick(t, Client); }
        Assert.True(input.Calls.Count(c => c == "Wheel-120") <= 4, $"wheeled {input.Calls.Count(c => c == "Wheel-120")} times");
    }

    [Fact]
    public void Runner_ClicksSureFirst_EvenThoughTheClosedShopIsReadable()
    {
        var (r, b, input) = Make();
        b.ShopReadableWhenClosed = true;
        b.Stock.Add(new FishOffer("Fangfish", 2_283, 3, FishRarity.Rare, new GuiRect(110, 110, 50, 20), new GuiRect(110, 140, 50, 20)));
        long t = 0;
        r.Tick(t, Client);                                    // T
        b.ChatOpen = true;                                    // "If you have any fishes…" Sure / No thanks
        for (int i = 0; i < 3; i++) { t += 700; r.Tick(t, Client); }
        Assert.Contains("MoveCursor130,510", input.Calls);    // Sure clicked
        Assert.DoesNotContain("MoveCursor135,150", input.Calls); // no Sell click before the shop opened
    }

    [Fact]
    public void Runner_SureDidNotOpenTheShop_ClicksItAgain_NeverSellsBlind()
    {
        var (r, b, input) = Make();
        b.ShopReadableWhenClosed = true;
        b.Stock.Add(new FishOffer("Fangfish", 2_283, 3, FishRarity.Rare, new GuiRect(110, 110, 50, 20), new GuiRect(110, 140, 50, 20)));
        long t = 0;
        r.Tick(t, Client);
        b.ChatOpen = true;                                    // Sure stays on screen: the click did not land
        for (int i = 0; i < 8; i++) { t += 700; r.Tick(t, Client); }
        Assert.True(input.Calls.Count(c => c == "MoveCursor130,510") >= 2, "Sure clicked again");
        Assert.DoesNotContain("MoveCursor135,150", input.Calls);
        Assert.DoesNotContain("MoveCursor135,120", input.Calls);
    }

    [Fact]
    public void Runner_ClosingAReadableShop_ClicksXOnlyOnce_AndFinishes()
    {
        var (r, b, input) = Make();
        b.ShopReadableWhenClosed = true;                      // nothing sellable: straight to closing
        long t = 0;
        r.Tick(t, Client);
        b.ChatOpen = true;
        t += 700; r.Tick(t, Client);                          // Sure
        b.ShopOpen = true; b.BarOpen = false;
        for (int i = 0; i < 4; i++) { t += 700; r.Tick(t, Client); }
        Assert.Contains("MoveCursor430,90", input.Calls);     // X
        b.ShopOpen = false; b.ChatOpen = false;               // closed, yet Shop() still reads
        for (int i = 0; i < 30 && r.Busy; i++) { t += 600; r.Tick(t, Client); }
        Assert.False(r.Busy);
        Assert.InRange(input.Calls.Count(c => c == "MoveCursor430,90"), 1, 2);
    }

    [Fact]
    public void Runner_AtTheCap_DoesNotGoToTheBuyer()
    {
        var (r, b, input) = Make();
        b.Wallet = 1_000_000;
        Assert.False(r.Tick(0, Client));
        Assert.DoesNotContain($"KeyDown{(int)'T'}", input.Calls);
    }
}
