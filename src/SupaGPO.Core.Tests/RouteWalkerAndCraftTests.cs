using System.Linq;
using System.Numerics;
using SupaGPO.Core.Fishing;
using SupaGPO.Core.Settings;
using SupaGPO.Core.Visual;
using Xunit;

namespace SupaGPO.Core.Tests;

public class RouteWalkerAndCraftTests
{
    /// <summary>Moves the character 1 stud per tick along the camera-relative direction of the held WASD keys.</summary>
    private sealed class Sim
    {
        public readonly FakeInput Input = new();
        public Vector3 Pos;
        public (double X, double Z) Look = (0, -1); // Roblox default: looking down -Z
        public bool Frozen;
        public long Character = 1;

        public void Tick()
        {
            if (Frozen) return;
            double f = 0, r = 0;
            if (Input.IsKeyHeld(RouteWalker.VK_W)) f += 1;
            if (Input.IsKeyHeld(RouteWalker.VK_S)) f -= 1;
            if (Input.IsKeyHeld(RouteWalker.VK_D)) r += 1;
            if (Input.IsKeyHeld(RouteWalker.VK_A)) r -= 1;
            double len = Math.Sqrt(f * f + r * r);
            if (len == 0) return;
            f /= len; r /= len;
            double dx = f * Look.X + r * -Look.Z, dz = f * Look.Z + r * Look.X;
            Pos += new Vector3((float)dx, 0, (float)dz);
        }

        public RouteWalker Walker() => new(Input, () => Pos, () => Look);
    }

    [Theory]
    [InlineData(0, -10, new ushort[] { RouteWalker.VK_W })]
    [InlineData(0, 10, new ushort[] { RouteWalker.VK_S })]
    [InlineData(10, 0, new ushort[] { RouteWalker.VK_D })]
    [InlineData(-10, 0, new ushort[] { RouteWalker.VK_A })]
    [InlineData(10, -10, new ushort[] { RouteWalker.VK_W, RouteWalker.VK_D })]
    public void KeysToward_MapsCameraRelativeOctants(float x, float z, ushort[] expected)
    {
        var keys = RouteWalker.KeysToward(Vector3.Zero, new Vector3(x, 0, z), (0, -1));
        Assert.Equal(expected.OrderBy(k => k), keys.OrderBy(k => k));
    }

    [Fact]
    public void Walker_FollowsPolylineWithoutTurningCamera()
    {
        var sim = new Sim();
        var walker = sim.Walker();
        var path = new[] { new Vector3(0, 0, -20), new Vector3(20, 0, -20), new Vector3(20, 0, 0) };
        walker.Start(path, 0);
        long t = 0;
        while (walker.Step(t += 30) == RouteWalkStatus.Walking && t < 30_000) sim.Tick();
        Assert.Equal(RouteWalkStatus.Arrived, walker.Status);
        Assert.True(GpoPathPlanner.HorizontalDistance(sim.Pos, path[^1]) <= walker.ArriveRadius);
        Assert.Empty(sim.Input.HeldKeys);
        Assert.Equal((0, -1), sim.Look);
        Assert.DoesNotContain(sim.Input.Calls, c => c == $"KeyDown{0x20}"); // never jumps
    }

    [Fact]
    public void Walker_ReportsStuckAndReleasesKeys()
    {
        var sim = new Sim { Frozen = true };
        var walker = sim.Walker();
        walker.Start([new Vector3(0, 0, -50)], 0);
        long t = 0;
        while (walker.Step(t += 100) == RouteWalkStatus.Walking && t < 10_000) { }
        Assert.Equal(RouteWalkStatus.Stuck, walker.Status);
        Assert.Empty(sim.Input.HeldKeys);
    }

    // Auto Craft at Blacksmith Sen

    /// <summary>Scripted Blacksmith Sen: T → chat → Yes → menu (+ "Take a look!" bar) → select → + → fish → CRAFT → X.</summary>
    private sealed class FakeSen(Sim sim) : ISenCraftGui
    {
        public static readonly GuiRect Go = new(100, 900, 100, 30), Dots = new(300, 900, 100, 30), Bait = new(700, 600, 200, 20),
            List = new(690, 340, 240, 380), Slot = new(1080, 320, 60, 60), Craft = new(1056, 714, 112, 28), Close = new(1232, 222, 42, 42);
        public bool ChatOpen, MenuOpen, BarOpen, Selected, ListOpen;
        /// <summary>The menu still reads as open after X (the Crafting ScreenGui disabled behind an unknown offset).</summary>
        public bool MenuSticks;
        /// <summary>The + of a filled slot opens no fish list (not seen live; the fallback must still craft).</summary>
        public bool ListBlockedWhileFilled;
        /// <summary>Live 2026-12-05: after a whole stack is crafted the slot still reads "1/1" though it is empty.</summary>
        public bool StaleFullSlot;
        private bool _staleFull;
        /// <summary>CRAFT, Craft Selected and Craft 1 do nothing (a craft that fails).</summary>
        public bool CraftIgnored;
        /// <summary>
        /// Live 2026-12-05: with fish caught since the last visit, + opens nothing until Legendary Fish Bait is
        /// clicked again (even while it is already selected).
        /// </summary>
        public bool StaleList, StaleAfterCraft;
        /// <summary>T does nothing (the prompt stays up and no dialogue opens).</summary>
        public bool IgnoresT;
        /// <summary>
        /// Live 2026-12-05: T at the prompt opened nothing, twice. Stands for a text box holding the keyboard (the
        /// Roblox chat bar): T is swallowed until a click in the game takes the focus away.
        /// </summary>
        public bool KeyboardTaken;
        /// <summary>
        /// Live 2026-12-05 (both accounts): Yes was clicked but the dialogue stayed open with Yes still showing and
        /// the menu never opened. The first clicks on Yes are lost.
        /// </summary>
        public int YesClicksLost;
        public int YesClicks;
        /// <summary>
        /// Live 2026-12-05 (RDP account): after X the character did not move for the walker's 3 s and the trip
        /// stopped at Sen. Frozen for this many steps after the menu closes.
        /// </summary>
        public int FrozenStepsAfterClose;
        private int _frozenLeft;
        public static readonly GuiRect Prompt = new(900, 600, 120, 60);
        public GuiRect? SenPromptRect() => Prompt;
        /// <summary>Sen opens with other words than the Blueprints question.</summary>
        public string? OtherGreeting;
        public int CloseClicks;
        public string? InSlot;
        public readonly List<(string Name, int Count)> Fish = new() { ("Jack-O'-Bite", 1), ("Golden Tigerfin", 1) };
        public int LegendaryBait = 279;
        private int _seen;

        // craftCountSelector: opens on CRAFT when the fish in the slot is a stack of more than one.
        public static readonly GuiRect AmountBox = new(714, 470, 172, 46), AmountLabel = new(906, 470, 300, 46),
            CraftSelected = new(812, 569, 121, 34), CraftOne = new(987, 569, 121, 34);
        public bool SelectorOpen, AmountReadable = true;
        public string Typed = "";
        private bool _typing, _ctrl, _allSelected;
        public readonly List<int> CraftedBatches = new();
        public CraftCountSelector? CountSelector() => SelectorOpen ? new CraftCountSelector(AmountBox, AmountLabel, CraftSelected, CraftOne) : null;
        public bool AmountTextIs(string expected) => AmountReadable && Typed == expected;

        private void CraftFromSlot(int amount)
        {
            if (CraftIgnored) return;
            int i = Fish.FindIndex(f => f.Name == InSlot);
            if (i < 0) return;
            amount = Math.Min(amount, Fish[i].Count);
            Fish[i] = (Fish[i].Name, Fish[i].Count - amount);
            if (StaleAfterCraft) StaleList = true;
            // Live 2026-12-05: the rest of a stack stays in the slot ("1/1"); only an empty stack frees it.
            if (Fish[i].Count == 0) { Fish.RemoveAt(i); InSlot = null; _staleFull = StaleFullSlot; }
            LegendaryBait += amount;
            CraftedBatches.Add(amount);
        }

        public static GuiRect FishRect(int i) => new(1280, 270 + i * 35, 270, 25);
        public bool SenPromptVisible(out ushort key) { key = 'T'; return GpoPathPlanner.HorizontalDistance(sim.Pos, new Vector3(0, 0, -40)) <= 6; }
        public NpcChat? Chat() => ChatOpen ? new NpcChat(MenuOpen ? "Take a look!"
                : OtherGreeting ?? "If you have Blueprints i can craft you items, are you interested?",
            MenuOpen || OtherGreeting is not null ? null : Go, null, MenuOpen && BarOpen || OtherGreeting is not null ? Dots : null) : null;
        public SenMenu? Menu() => MenuOpen
            ? new SenMenu(Close, Bait, Selected, List, Slot, InSlot is null && !_staleFull ? "0/1" : "1/1",
                ListOpen ? Fish.Select((f, i) => new SenFishChoice(f.Name, f.Count, FishRect(i))).ToList() : new List<SenFishChoice>(), Craft)
            : null;
        public SellConfirmation? Confirmation() => null;
        public int? LegendaryBaitCount() => LegendaryBait;

        /// <summary>Applies the clicks and key presses the runner sent since the last call.</summary>
        public void Apply()
        {
            if (_frozenLeft > 0 && --_frozenLeft == 0) sim.Frozen = false;
            var calls = sim.Input.Calls;
            for (; _seen < calls.Count; _seen++)
            {
                if (calls[_seen] == $"TapKey{(int)'T'}" && !IgnoresT && !KeyboardTaken) ChatOpen = true;
                if (calls[_seen] == "LeftDown") KeyboardTaken = false;
                if (calls[_seen] == "KeyDown17") _ctrl = true;
                if (calls[_seen] == "KeyUp17") _ctrl = false;
                if (_typing && _ctrl && calls[_seen] == "TapKey65") _allSelected = true;   // Ctrl+A
                if (_typing && calls[_seen].StartsWith("TapKey") && int.Parse(calls[_seen][6..]) is >= 0x30 and <= 0x39 and var k)
                {
                    Typed = (_allSelected ? "" : Typed) + (char)k;                        // typing replaces a selection
                    _allSelected = false;
                }
                if (calls[_seen] != "LeftDown") continue;
                string? move = calls.Take(_seen).LastOrDefault(c => c.StartsWith("MoveCursor"));
                if (move is null) continue;
                var xy = move[10..].Split(',').Select(int.Parse).ToArray();
                bool At(GuiRect r) => r.Contains(xy[0], xy[1]);
                _typing = false;
                _allSelected = false;
                if (SelectorOpen)
                {
                    if (At(AmountBox)) _typing = true;                       // live 2026-12-03: the box keeps its text on focus
                    else if (At(CraftSelected)) { CraftFromSlot(int.TryParse(Typed, out int n) && n > 0 ? n : 1); SelectorOpen = false; }
                    else if (At(CraftOne)) { CraftFromSlot(1); SelectorOpen = false; }
                    continue;
                }
                if (ChatOpen && !MenuOpen && At(Go)) { if (++YesClicks > YesClicksLost) { MenuOpen = true; BarOpen = true; } }
                else if (MenuOpen && BarOpen && At(Dots)) BarOpen = false;
                else if (MenuOpen && At(Close))
                {
                    CloseClicks++; MenuOpen = MenuSticks; ChatOpen = false;
                    if (FrozenStepsAfterClose > 0 && CloseClicks == 1) { sim.Frozen = true; _frozenLeft = FrozenStepsAfterClose; }
                }
                else if (MenuOpen && At(Bait)) { Selected = true; StaleList = false; }
                else if (MenuOpen && Selected && At(Slot)) ListOpen = Fish.Any(f => f.Count > 0) && !StaleList && !(ListBlockedWhileFilled && InSlot is not null);
                else if (MenuOpen && At(Craft) && InSlot is not null)
                {
                    if (Fish.First(f => f.Name == InSlot).Count > 1) { SelectorOpen = true; Typed = "1"; }   // the window opens at 1
                    else CraftFromSlot(1);
                }
                else if (MenuOpen && ListOpen)
                {
                    for (int i = 0; i < Fish.Count; i++)
                        if (At(FishRect(i))) { InSlot = Fish[i].Name; _staleFull = false; ListOpen = false; break; }
                }
            }
        }
    }

    private static RecordedFishingRoute Route()
    {
        // fishing at (0,0,0) → crafting at (0,0,-40), one sample per 2 studs
        var samples = string.Join(",", Enumerable.Range(0, 21).Select(i => $"{{\"position\":[0,0,{-2 * i}]}}"));
        return RecordedFishingRoute.Parse($$"""
            {"checkpoints":[{"name":"fishing","index":0},{"name":"crafting","index":20}],"samples":[{{samples}}]}
            """)!;
    }

    private static FishingSetup Setup() => new(1, 0, 0, 0, -1, 0, -1, 0.5, 0.35, DateTime.UtcNow);

    private static (LegendaryCraftRunner Runner, Sim Sim, FakeSen Sen) Craft()
    {
        var sim = new Sim { Pos = new Vector3(1, 0, 0) };
        var sen = new FakeSen(sim);
        var runner = new LegendaryCraftRunner(sim.Input, sim.Walker(), () => sim.Pos, () => sim.Character,
            () => new PixelRect(0, 0, 1920, 1080), sen, new GuiClicker(sim.Input, _ => { }));
        return (runner, sim, sen);
    }

    private static void Run(LegendaryCraftRunner runner, Sim sim, FakeSen sen, ref long t, int maxTicks = 5000)
    {
        for (int i = 0; i < maxTicks && !runner.Finished; i++)
        {
            var (sleep, _) = runner.Step(t);
            t += Math.Max(10, sleep);
            sim.Tick();
            sen.Apply();
        }
    }

    [Fact]
    public void Craft_FullTrip_WalksToSen_CraftsEveryLegendaryFish_AndReturns()
    {
        var (runner, sim, sen) = Craft();
        long t = 0;
        Assert.True(runner.Start(Route(), Setup(), new FishingSettings(RodSlot: 2), t));
        Run(runner, sim, sen, ref t);

        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal(2, runner.Crafted);                                   // Jack-O'-Bite + Golden Tigerfin
        Assert.Equal(281, sen.LegendaryBait);
        Assert.Empty(sen.Fish);
        Assert.False(sen.MenuOpen);                                        // closed with X
        Assert.False(sen.BarOpen);                                         // "Take a look!" closed with "..."
        Assert.True(GpoPathPlanner.HorizontalDistance(sim.Pos, new Vector3(1, 0, 0)) <= 3.5f);
        Assert.Equal(2, sim.Input.Calls.Count(c => c == "TapKey50"));      // rod away + re-equipped
        Assert.Equal("MoveCursor960,378", sim.Input.Calls.Last(c => c.StartsWith("MoveCursor"))); // saved cast cursor
        Assert.False(sim.Input.LeftHeld);
    }

    [Fact]
    public void Craft_SenIgnoresT_FailureSaysThePromptIsStillUp()
    {
        var (runner, sim, sen) = Craft();
        sen.IgnoresT = true;
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Failed, runner.State);
        Assert.Contains("did not answer", runner.FailureReason);
        Assert.Contains("no dialogue", runner.FailureReason);
        Assert.Contains("Interact prompt still showing", runner.FailureReason);
    }

    [Fact]
    public void Craft_TSwallowed_ClicksThePromptAndPressesTAgain()
    {
        var (runner, sim, sen) = Craft();
        sen.KeyboardTaken = true;
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal(2, runner.Crafted);
        var calls = sim.Input.Calls;
        int firstT = calls.IndexOf($"TapKey{(int)'T'}");
        int click = calls.FindIndex(firstT, c => c == "LeftDown");
        Assert.Equal("MoveCursor960,630", calls.Take(click).Last(c => c.StartsWith("MoveCursor")));   // the prompt's centre
        Assert.Contains($"TapKey{(int)'T'}", calls.Skip(click));
    }

    [Fact]
    public void Craft_YesClickLost_ClicksYesAgain()
    {
        var (runner, sim, sen) = Craft();
        sen.YesClicksLost = 2;
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal(2, runner.Crafted);
        Assert.Equal(3, sen.YesClicks);
    }

    [Fact]
    public void Craft_FrozenAfterTheMenuCloses_WaitsAndWalksBackAnyway()
    {
        var (runner, sim, sen) = Craft();
        sen.FrozenStepsAfterClose = 150;                                   // longer than the walker's 3 s
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.True(GpoPathPlanner.HorizontalDistance(sim.Pos, new Vector3(1, 0, 0)) <= 3.5f);
    }

    [Fact]
    public void Craft_NeverMovesAgain_StillStopsAsStuck()
    {
        var (runner, sim, sen) = Craft();
        sen.FrozenStepsAfterClose = int.MaxValue;
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Failed, runner.State);
        Assert.Contains("stuck walking back", runner.FailureReason);
    }

    [Fact]
    public void Craft_YesNeverTakes_FailsInsteadOfClickingForever()
    {
        var (runner, sim, sen) = Craft();
        sen.YesClicksLost = int.MaxValue;
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Failed, runner.State);
        Assert.InRange(sen.YesClicks, 2, 5);
    }

    [Fact]
    public void Craft_SenAnswersQuickly_ThePromptIsNeverClicked()
    {
        var (runner, sim, sen) = Craft();
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(1, sim.Input.Calls.Count(c => c == $"TapKey{(int)'T'}"));
        Assert.DoesNotContain(sim.Input.Calls, c => c == "MoveCursor960,630");
    }

    [Fact]
    public void Craft_SenSaysSomethingElse_FailureQuotesWhatHeSaid()
    {
        var (runner, sim, sen) = Craft();
        sen.OtherGreeting = "Come back later.";
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Failed, runner.State);
        Assert.Contains("\"Come back later.\"", runner.FailureReason);
    }

    [Fact]
    public void Craft_NoLegendaryFish_ClosesAndReturns()
    {
        var (runner, sim, sen) = Craft();
        sen.Fish.Clear();
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.True(runner.NothingToCraft);
        Assert.False(sen.MenuOpen);
    }

    [Fact]
    public void Craft_MenuThatStillReadsOpen_StopsClickingX_AndReturnsToFish()
    {
        var (runner, sim, sen) = Craft();
        sen.MenuSticks = true;
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal(2, runner.Crafted);
        Assert.InRange(sen.CloseClicks, 1, 5);
        Assert.True(GpoPathPlanner.HorizontalDistance(sim.Pos, new Vector3(1, 0, 0)) <= 3.5f);
    }

    [Fact]
    public void Craft_StopsAtThe300BaitCap()
    {
        var (runner, sim, sen) = Craft();
        sen.LegendaryBait = 299;                                           // room for one
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(1, runner.Crafted);
        Assert.Single(sen.Fish);
    }

    [Fact]
    public void Craft_Stack_TypesTheAmount_AndCraftsTheWholeStackAtOnce()
    {
        var (runner, sim, sen) = Craft();
        sen.Fish.Clear();
        sen.Fish.Add(("Golden Tigerfin", 4));
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal([4], sen.CraftedBatches);                            // one "Craft Selected" of 4
        Assert.Equal(4, runner.Crafted);
        Assert.Equal(283, sen.LegendaryBait);
        Assert.Empty(sen.Fish);
    }

    [Fact]
    public void Craft_Stack_AmountIsCappedByTheBaitRoom()
    {
        var (runner, sim, sen) = Craft();
        sen.Fish.Clear();
        sen.Fish.Add(("Golden Tigerfin", 4));
        sen.LegendaryBait = 298;                                           // room for two
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal([2], sen.CraftedBatches);
        Assert.Equal(300, sen.LegendaryBait);
        Assert.Equal(("Golden Tigerfin", 2), Assert.Single(sen.Fish));
    }

    [Fact]
    public void Craft_Stack_AmountNotVerified_CraftsOneAtATime()
    {
        var (runner, sim, sen) = Craft();
        sen.Fish.Clear();
        sen.Fish.Add(("Swordfish", 3));
        sen.AmountReadable = false;                                        // the typed amount cannot be confirmed
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal([1, 1, 1], sen.CraftedBatches);                      // "Craft 1" each time, never an unchecked amount
        Assert.Equal(3, runner.Crafted);
        Assert.Empty(sen.Fish);
    }

    [Fact]
    public void Craft_SlotAlreadyFilledFromTheLastTrip_PicksTheFishAgain_AndCraftsEveryStack()
    {
        // Live 2026-12-05: the menu opened with "1/1" in the slot, so the stack size was unknown, only "Craft 1"
        // was sent, the rest stayed in the slot and the trip stopped with "craft did not complete".
        var (runner, sim, sen) = Craft();
        sen.Fish.Clear();
        sen.Fish.Add(("Golden Tigerfin", 4));
        sen.Fish.Add(("Swordfish", 3));
        sen.InSlot = "Golden Tigerfin";
        sen.LegendaryBait = 100;
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal(7, sen.CraftedBatches.Sum());
        Assert.Equal(7, runner.Crafted);
        Assert.Empty(sen.Fish);
        Assert.Null(sen.InSlot);
    }

    [Fact]
    public void Craft_SlotStillReadsFullAfterAWholeStack_OpensThePlusAgain_AndCraftsTheNextFish()
    {
        // Live 2026-12-05: "Craft Selected (7 Golden Polka Puffer)" worked, the slot still read "1/1", and the trip
        // stopped with "craft did not complete" instead of picking the next Legendary fish.
        var (runner, sim, sen) = Craft();
        sen.Fish.Clear();
        sen.Fish.Add(("Golden Polka Puffer", 7));
        sen.Fish.Add(("Golden Tigerfin", 3));
        sen.Fish.Add(("Jack-O'-Bite", 1));
        sen.StaleFullSlot = true;
        sen.LegendaryBait = 100;
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal(11, sen.CraftedBatches.Sum());
        Assert.Equal(11, runner.Crafted);
        Assert.Empty(sen.Fish);
    }

    [Fact]
    public void Craft_BaitAlreadySelected_ListStale_ClicksLegendaryFishBaitAgainFirst()
    {
        // Live 2026-12-05: Legendary Fish Bait stayed selected from the last visit, + opened nothing four times
        // and the trip ended "no Legendary fish to craft" with fish in the bag.
        var (runner, sim, sen) = Craft();
        sen.Fish.Clear();
        sen.Fish.Add(("Golden Tigerfin", 2));
        sen.Selected = true;
        sen.StaleList = true;
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal([2], sen.CraftedBatches);
        Assert.False(runner.NothingToCraft);
    }

    [Fact]
    public void Craft_ListGoesStaleMidTrip_RefreshesAndCraftsTheRest()
    {
        var (runner, sim, sen) = Craft();
        sen.Fish.Clear();
        sen.Fish.Add(("Golden Polka Puffer", 7));
        sen.Fish.Add(("Golden Tigerfin", 3));
        sen.StaleFullSlot = true;
        sen.StaleAfterCraft = true;
        sen.LegendaryBait = 100;
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal(10, runner.Crafted);
        Assert.Empty(sen.Fish);
    }

    [Fact]
    public void Craft_WholeStackDidNotGoThrough_StopsWithoutCountingIt()
    {
        var (runner, sim, sen) = Craft();
        sen.Fish.Clear();
        sen.Fish.Add(("Golden Polka Puffer", 7));
        sen.CraftIgnored = true;
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.Empty(sen.CraftedBatches);
        Assert.Equal(0, runner.Crafted);
        Assert.Equal(("Golden Polka Puffer", 7), Assert.Single(sen.Fish));
    }

    [Fact]
    public void Craft_SlotAlreadyFilled_ListWillNotOpen_StillCraftsWhatIsInTheSlot()
    {
        var (runner, sim, sen) = Craft();
        sen.Fish.Clear();
        sen.Fish.Add(("Golden Tigerfin", 1));
        sen.InSlot = "Golden Tigerfin";
        sen.ListBlockedWhileFilled = true;
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal([1], sen.CraftedBatches);
        Assert.False(runner.NothingToCraft);
    }

    [Fact]
    public void Craft_OneOfAStackLeavesTheRestInTheSlot_KeepsCrafting()
    {
        var (runner, sim, sen) = Craft();
        sen.Fish.Clear();
        sen.Fish.Add(("Swordfish", 3));
        sen.Fish.Add(("Jack-O'-Bite", 2));
        sen.AmountReadable = false;                                        // "Craft 1" only
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);
        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal([1, 1, 1, 1, 1], sen.CraftedBatches);
        Assert.Equal(5, runner.Crafted);
        Assert.Empty(sen.Fish);
    }

    [Fact]
    public void Craft_RespawnMidTripAborts()
    {
        var (runner, sim, _) = Craft();
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        for (int i = 0; i < 40; i++) { var (s, _) = runner.Step(t); t += Math.Max(10, s); sim.Tick(); }
        sim.Character = 2;
        runner.Step(t);
        Assert.Equal(CraftState.Failed, runner.State);
        Assert.Contains("death or respawn", runner.FailureReason);
        Assert.Empty(sim.Input.HeldKeys);
    }

    /// <summary>A planned trip: straight lines with a midpoint, Sen at the end of <see cref="Route"/>.</summary>
    private static PlannedCraftPaths Planned(bool reachable = true) => new(
        (from, to) => reachable
            ? new SupaGPO.Core.Navigation.NavPlan([(from + to) / 2, to], null, GpoPathPlanner.HorizontalDistance(from, to))
            : new SupaGPO.Core.Navigation.NavPlan(null, SupaGPO.Core.Navigation.NavPathfinder.UnreachableError),
        () => new Vector3(0, 0, -40));

    [Fact]
    public void Craft_PlannedTrip_WalksThePlanAndBack()
    {
        var (runner, sim, sen) = Craft();
        long t = 0;
        Assert.True(runner.Start(Planned(), Setup(), new FishingSettings(RodSlot: 2), t));
        Run(runner, sim, sen, ref t);

        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal(2, runner.Crafted);
        Assert.True(GpoPathPlanner.HorizontalDistance(sim.Pos, new Vector3(1, 0, 0)) <= 3.5f);
    }

    [Fact]
    public void Craft_PlannedWalkStuck_SaysRecord()
    {
        var (runner, sim, sen) = Craft();
        sim.Frozen = true;
        long t = 0;
        runner.Start(Planned(), Setup(), new FishingSettings(), t);
        Run(runner, sim, sen, ref t);

        Assert.Equal(CraftState.Failed, runner.State);
        Assert.EndsWith("Record a route in Settings → Advanced.", runner.FailureReason);
    }

    [Fact]
    public void Craft_PlannedNoPath_DoesNotStart()
    {
        var (runner, _, _) = Craft();

        Assert.False(runner.Start(Planned(reachable: false), Setup(), new FishingSettings(), 0));
        Assert.Equal("No walkable path to Blacksmith Sen from your spot. Record a route in Settings → Advanced.", runner.FailureReason);
    }

    [Theory]
    [InlineData(false, true, "Crafting route is empty")]
    [InlineData(true, false, "Fishing camera not saved")]
    public void Craft_ValidatesInputs(bool withRoute, bool withSetup, string reason)
    {
        var (runner, _, _) = Craft();
        Assert.False(runner.Start(withRoute ? Route() : null, withSetup ? Setup() : null, new FishingSettings(), 0));
        Assert.Equal(reason, runner.FailureReason);
    }

    // Macro + Auto Craft integration

    private static (GpoFishingMacro Macro, LegendaryCraftRunner Runner, Sim Sim, FakeSen Sen, GpoFishingMacroTests.FakeScreen Screen) MacroWithCraft(
        FishingSettings settings, Func<FishingSetup?> setup)
    {
        var (runner, sim, sen) = Craft();
        var screen = new GpoFishingMacroTests.FakeScreen
        {
            OnCapture = n => GpoFishingMacroTests.Frame(bars: n <= 60, cursorRow: 120),
        };
        var macro = new GpoFishingMacro(sim.Input, screen, () => settings, () => 1234, () => 0, autoThread: false,
            craft: runner, craftRoute: Route, setup: setup);
        return (macro, runner, sim, sen, screen);
    }

    /// <summary>Plays one cast + bite + reel minigame and returns the time the cooldown ends.</summary>
    private static long PlayOneMinigame(GpoFishingMacro macro)
    {
        macro.Start();
        macro.Step(1000);
        macro.Step(1050);
        macro.Step(1050 + 250);
        long last = 1050 + 250;
        for (int i = 0; i < 60; i++) { last += 15; macro.Step(last); }
        macro.Step(last + 601);
        Assert.Equal(FishingPhase.Cooldown, macro.Phase);
        return last + 601 + 701;
    }

    [Fact]
    public void Macro_RunsCraftTripAfterMinigame_ThenRecasts()
    {
        var settings = new FishingSettings(AfterCatchMs: 700, AutoRefillBait: false, AutoCraft: true, CraftEvery: 1, RodSlot: 2);
        var (macro, runner, sim, sen, _) = MacroWithCraft(settings, Setup);
        long t = PlayOneMinigame(macro);

        macro.Step(t);
        Assert.Equal(FishingPhase.Craft, macro.Phase);
        for (int i = 0; i < 5000 && macro.Phase == FishingPhase.Craft; i++)
        {
            t += Math.Max(10, macro.Step(t));
            sim.Tick();
            sen.Apply();
        }

        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal(2, runner.Crafted);
        Assert.Equal(FishingPhase.CastDown, macro.Phase);
        Assert.True(macro.Running);
        Assert.True(GpoPathPlanner.HorizontalDistance(sim.Pos, new Vector3(1, 0, 0)) <= 3.5f);
        macro.Stop();
    }

    [Fact]
    public void Macro_CraftCount_KeepsTheCatchesFromBeforeAStop()
    {
        var settings = new FishingSettings(AfterCatchMs: 700, AutoRefillBait: false, AutoCraft: true, CraftEvery: 2, RodSlot: 2);
        var (macro, _, _, _, screen) = MacroWithCraft(settings, Setup);

        long t = PlayOneMinigame(macro);
        macro.Step(t);
        Assert.Equal(FishingPhase.CastDown, macro.Phase);   // 1 of 2: no craft yet
        macro.Stop();

        screen.Captures = 0;                                 // the reel bars show again for the next minigame
        t = PlayOneMinigame(macro);
        Assert.Equal(1, macro.Minigames);                    // this run's count starts again
        Assert.Equal(2, macro.TotalCatches);                 // the craft count does not
        macro.Step(t);
        Assert.Equal(FishingPhase.Craft, macro.Phase);       // 2 of 2, counting the catch before the stop
        macro.Stop();
    }

    [Fact]
    public void Macro_SkipsCraftWithoutSavedSpot_AndKeepsFishing()
    {
        var settings = new FishingSettings(AfterCatchMs: 700, AutoRefillBait: false, AutoCraft: true, CraftEvery: 1);
        var (macro, runner, _, _, _) = MacroWithCraft(settings, () => null);
        long t = PlayOneMinigame(macro);

        macro.Step(t);
        Assert.Equal(FishingPhase.CastDown, macro.Phase);
        Assert.Equal(CraftState.Failed, runner.State);
        Assert.Equal("Fishing camera not saved", runner.FailureReason);
        macro.Stop();
    }

    [Fact]
    public void Macro_StopsWhenCraftTripFails()
    {
        var settings = new FishingSettings(AfterCatchMs: 700, AutoRefillBait: false, AutoCraft: true, CraftEvery: 1);
        var (macro, runner, sim, _, _) = MacroWithCraft(settings, Setup);
        long t = PlayOneMinigame(macro);
        macro.Step(t);
        Assert.Equal(FishingPhase.Craft, macro.Phase);

        sim.Character = 2; // respawn mid-trip
        for (int i = 0; i < 50 && macro.Phase == FishingPhase.Craft; i++)
        {
            t += Math.Max(10, macro.Step(t));
            sim.Tick();
        }

        Assert.Equal(CraftState.Failed, runner.State);
        Assert.False(macro.Running);
        Assert.Equal(FishingPhase.Idle, macro.Phase);
    }

    // Walk to the saved fishing spot on start

    [Fact]
    public void SpotApproach_PlansStraightOrRouteOrRefuses()
    {
        var spot = new Vector3(1, 0, 0);
        Assert.Empty(FishingSpotApproach.Plan(new Vector3(2, 0, 1), spot, null).Path!);        // already there
        Assert.Single(FishingSpotApproach.Plan(new Vector3(1, 0, 15), spot, null).Path!);      // short: straight
        var viaRoute = FishingSpotApproach.Plan(new Vector3(0, 0, -40), spot, Route()).Path!;  // along the route
        Assert.True(viaRoute.Count > 2);
        Assert.Equal(spot, viaRoute[^1]);
        var (path, error) = FishingSpotApproach.Plan(new Vector3(400, 0, 0), spot, null);      // too far
        Assert.Null(path);
        Assert.Contains("move within 150 studs", error);
    }

    private static (GpoFishingMacro Macro, Sim Sim) SpotMacro(FishingSetup? setup, Vector3 start)
    {
        var sim = new Sim { Pos = start };
        var settings = new FishingSettings(AutoRefillBait: false);
        var macro = new GpoFishingMacro(sim.Input, new GpoFishingMacroTests.FakeScreen(), () => settings, () => 1234, () => 0,
            autoThread: false, setup: () => setup, craftRoute: () => null,
            spotWalker: sim.Walker(), position: () => sim.Pos);
        return (macro, sim);
    }

    [Fact]
    public void Macro_WalksToSavedSpot_ThenCasts()
    {
        var (macro, sim) = SpotMacro(Setup(), new Vector3(1, 0, 15));
        macro.Start();
        long t = 0;
        macro.Step(t);
        Assert.Equal(FishingPhase.WalkToSpot, macro.Phase);
        Assert.DoesNotContain("LeftDown", sim.Input.Calls);                 // no cast while walking
        for (int i = 0; i < 200 && macro.Phase == FishingPhase.WalkToSpot; i++) { t += 30; macro.Step(t); sim.Tick(); }
        Assert.True(GpoPathPlanner.HorizontalDistance(sim.Pos, new Vector3(1, 0, 0)) <= FishingSpotApproach.ArriveStuds);
        Assert.Empty(sim.Input.HeldKeys);
        for (int i = 0; i < 3 && macro.Phase != FishingPhase.CastUp; i++) { t += 300; macro.Step(t); }
        Assert.Equal(FishingPhase.CastUp, macro.Phase);                      // cast after arriving
        macro.Stop();
    }

    [Fact]
    public void Macro_WithoutSavedSpot_CastsImmediately()
    {
        var (macro, sim) = SpotMacro(null, new Vector3(1, 0, 15));
        macro.Start();
        macro.Step(0);
        Assert.Equal(FishingPhase.CastUp, macro.Phase);
        Assert.Empty(sim.Input.HeldKeys);
        macro.Stop();
    }

    [Fact]
    public void Macro_SpotTooFar_StopsWithReason()
    {
        var (macro, _) = SpotMacro(Setup(), new Vector3(400, 0, 0));
        macro.Start();
        macro.Step(0);
        Assert.False(macro.Running);
        Assert.Contains("move within 150 studs", macro.StatusText);
    }

    [Fact]
    public void Macro_SpotWalkStuck_StopsAndReleasesKeys()
    {
        var (macro, sim) = SpotMacro(Setup(), new Vector3(1, 0, 15));
        sim.Frozen = true;
        macro.Start();
        long t = 0;
        for (int i = 0; i < 200 && macro.Running; i++) { macro.Step(t); t += 30; }
        Assert.False(macro.Running);
        Assert.Contains("stuck", macro.StatusText);
        Assert.Empty(sim.Input.HeldKeys);
    }

    private static (GpoFishingMacro Macro, Sim Sim, Func<FishingUiReading?> SetUi) DriftMacro()
    {
        var sim = new Sim { Pos = new Vector3(1, 0, 0) };      // start on the saved spot
        FishingUiReading ui = FishingUiReading.Missing;
        var settings = new FishingSettings(AutoRefillBait: false);
        var macro = new GpoFishingMacro(sim.Input, new GpoFishingMacroTests.FakeScreen(), () => settings, () => 1234, () => 0,
            autoThread: false, setup: Setup, craftRoute: () => null, fishingUi: () => ui,
            spotWalker: sim.Walker(), position: () => sim.Pos);
        return (macro, sim, () => ui);
    }

    [Fact]
    public void Macro_MovedWhileWaitingForBite_WalksBackAndRecasts()
    {
        var (macro, sim, _) = DriftMacro();
        macro.Start();
        long t = 0;
        macro.Step(t); t += 350; macro.Step(t);                 // cast from the spot
        t += 100; macro.Step(t);
        Assert.Equal(FishingPhase.WaitBite, macro.Phase);

        sim.Pos = new Vector3(1, 0, 12);                         // movement key pressed
        t += 600; macro.Step(t);
        Assert.Equal(FishingPhase.WalkToSpot, macro.Phase);      // no 17 s wait
        int casts = sim.Input.Calls.Count(c => c == "LeftDown");
        for (int i = 0; i < 200 && macro.Phase == FishingPhase.WalkToSpot; i++) { t += 30; macro.Step(t); sim.Tick(); }
        Assert.True(GpoPathPlanner.HorizontalDistance(sim.Pos, new Vector3(1, 0, 0)) <= FishingSpotApproach.ArriveStuds);
        for (int i = 0; i < 3 && macro.Phase != FishingPhase.CastUp; i++) { t += 300; macro.Step(t); }
        Assert.Equal(FishingPhase.CastUp, macro.Phase);          // recast from the spot
        Assert.Equal(casts + 1, sim.Input.Calls.Count(c => c == "LeftDown"));
        macro.Stop();
    }

    [Fact]
    public void Macro_MovedDuringMinigame_FinishesCatchFirst()
    {
        FishingUiReading ui = FishingUiReading.Missing;
        var sim = new Sim { Pos = new Vector3(1, 0, 0) };
        var settings = new FishingSettings(AutoRefillBait: false);
        var macro = new GpoFishingMacro(sim.Input, new GpoFishingMacroTests.FakeScreen(), () => settings, () => 1234, () => 0,
            autoThread: false, setup: Setup, craftRoute: () => null, fishingUi: () => ui,
            spotWalker: sim.Walker(), position: () => sim.Pos);
        macro.Start();
        macro.Step(0); macro.Step(350); macro.Step(450);
        ui = new FishingUiReading(true, 0x5000, 0.6f, 0.3f, 0.2f);
        macro.Step(500);
        Assert.Equal(FishingPhase.Reel, macro.Phase);
        sim.Pos = new Vector3(1, 0, 12);
        macro.Step(1200);
        Assert.Equal(FishingPhase.Reel, macro.Phase);            // tracking is not interrupted
        ui = FishingUiReading.Missing;                            // catch done
        macro.Step(1300); macro.Step(1600); macro.Step(4300);    // debounce + 3 s gate → Cooldown
        macro.Step(4301);                                        // Cooldown → CastDown
        macro.Step(4302);                                        // drift check before the next cast
        Assert.Equal(FishingPhase.WalkToSpot, macro.Phase);
        macro.Stop();
        Assert.Empty(sim.Input.HeldKeys);
    }
}
