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

    // ===== Auto Craft =====

    private sealed class FakeMenu : ICraftMenu
    {
        public bool Open;
        public PixelRect? FindCraftButton() => Open ? new PixelRect(900, 600, 120, 40) : null;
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

    private static (LegendaryCraftRunner Runner, Sim Sim, FakeMenu Menu) Craft()
    {
        var sim = new Sim { Pos = new Vector3(1, 0, 0) };
        var menu = new FakeMenu();
        var runner = new LegendaryCraftRunner(sim.Input, sim.Walker(), () => sim.Pos, () => sim.Character,
            () => new PixelRect(0, 0, 1920, 1080), menu);
        return (runner, sim, menu);
    }

    private static void Run(LegendaryCraftRunner runner, Sim sim, FakeMenu menu, ref long t, int maxTicks = 5000)
    {
        for (int i = 0; i < maxTicks && !runner.Finished; i++)
        {
            var (sleep, _) = runner.Step(t);
            t += Math.Max(10, sleep);
            sim.Tick();
            if (sim.Input.Calls.LastOrDefault() == $"TapKey{0x45}") menu.Open = true; // E opens Sen's menu
        }
    }

    [Fact]
    public void Craft_FullTripWalksCraftsAndReturns()
    {
        var (runner, sim, menu) = Craft();
        long t = 0;
        Assert.True(runner.Start(Route(), Setup(), new FishingSettings(RodSlot: 2, CraftClicks: 2), t));
        Run(runner, sim, menu, ref t);

        Assert.Equal(CraftState.Done, runner.State);
        Assert.True(GpoPathPlanner.HorizontalDistance(sim.Pos, new Vector3(1, 0, 0)) <= 3.5f);
        Assert.Equal(2, sim.Input.Calls.Count(c => c == "TapKey50")); // rod put away + re-equipped
        Assert.Equal(2, sim.Input.Calls.Count(c => c == "LeftDown")); // two Craft Selected clicks
        Assert.Contains("MoveCursor960,620", sim.Input.Calls);         // button centre
        Assert.Equal("MoveCursor960,378", sim.Input.Calls.Last(c => c.StartsWith("MoveCursor"))); // saved cast cursor
        Assert.False(sim.Input.LeftHeld);
    }

    [Fact]
    public void Craft_MenuNeverOpens_FailsAfterRetry()
    {
        var sim2 = new Sim { Pos = new Vector3(1, 0, 0) };
        var stuckMenu = new FakeMenu();
        var r2 = new LegendaryCraftRunner(sim2.Input, sim2.Walker(), () => sim2.Pos, () => sim2.Character,
            () => new PixelRect(0, 0, 1920, 1080), stuckMenu);
        long t2 = 0;
        r2.Start(Route(), Setup(), new FishingSettings(), t2);
        for (int i = 0; i < 5000 && !r2.Finished; i++) { var (s, _) = r2.Step(t2); t2 += Math.Max(10, s); sim2.Tick(); }
        Assert.Equal(CraftState.Failed, r2.State);
        Assert.Contains("crafting menu", r2.FailureReason);
        Assert.Equal(2, sim2.Input.Calls.Count(c => c == $"TapKey{0x45}"));
        Assert.Empty(sim2.Input.HeldKeys);
    }

    [Fact]
    public void Craft_RespawnMidTripAborts()
    {
        var (runner, sim, menu) = Craft();
        long t = 0;
        runner.Start(Route(), Setup(), new FishingSettings(), t);
        for (int i = 0; i < 40; i++) { var (s, _) = runner.Step(t); t += Math.Max(10, s); sim.Tick(); }
        sim.Character = 2;
        runner.Step(t);
        Assert.Equal(CraftState.Failed, runner.State);
        Assert.Contains("death or respawn", runner.FailureReason);
        Assert.Empty(sim.Input.HeldKeys);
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

    [Fact]
    public void Craft_RejectsSetupFarFromRoute()
    {
        var (runner, _, _) = Craft();
        var far = Setup() with { X = 30 };
        Assert.False(runner.Start(Route(), far, new FishingSettings(), 0));
        Assert.Contains("within 10 studs", runner.FailureReason);
    }

    // ===== Macro + Auto Craft integration =====

    private static (GpoFishingMacro Macro, LegendaryCraftRunner Runner, Sim Sim, FakeMenu Menu) MacroWithCraft(
        FishingSettings settings, Func<FishingSetup?> setup)
    {
        var (runner, sim, menu) = Craft();
        var screen = new GpoFishingMacroTests.FakeScreen
        {
            OnCapture = n => GpoFishingMacroTests.Frame(bars: n <= 60, cursorRow: 120),
        };
        var macro = new GpoFishingMacro(sim.Input, screen, () => settings, () => 1234, () => 0, autoThread: false,
            craft: runner, craftRoute: Route, setup: setup);
        return (macro, runner, sim, menu);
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
        var settings = new FishingSettings(AfterCatchMs: 700, AutoRefillBait: false, AutoCraft: true, CraftEvery: 1,
            RodSlot: 2);
        var (macro, runner, sim, menu) = MacroWithCraft(settings, Setup);
        long t = PlayOneMinigame(macro);
        int callsBeforeCraft = sim.Input.Calls.Count;

        macro.Step(t);
        Assert.Equal(FishingPhase.Craft, macro.Phase);

        for (int i = 0; i < 5000 && macro.Phase == FishingPhase.Craft; i++)
        {
            t += Math.Max(10, macro.Step(t));
            sim.Tick();
            if (sim.Input.Calls.LastOrDefault() == $"TapKey{0x45}") menu.Open = true;
        }

        Assert.Equal(CraftState.Done, runner.State);
        Assert.Equal(FishingPhase.CastDown, macro.Phase);
        Assert.True(macro.Running);
        var tripCalls = sim.Input.Calls.Skip(callsBeforeCraft).ToList();
        Assert.Equal(1, tripCalls.Count(c => c == "LeftDown"));                 // one Craft Selected click
        Assert.Equal(2, tripCalls.Count(c => c == "TapKey50"));                 // rod away + re-equip
        Assert.Equal("MoveCursor960,378", tripCalls.Last(c => c.StartsWith("MoveCursor")));
        Assert.True(GpoPathPlanner.HorizontalDistance(sim.Pos, new Vector3(1, 0, 0)) <= 3.5f);
        macro.Stop();
    }

    [Fact]
    public void Macro_SkipsCraftWithoutSavedSpot_AndKeepsFishing()
    {
        var settings = new FishingSettings(AfterCatchMs: 700, AutoRefillBait: false, AutoCraft: true, CraftEvery: 1);
        var (macro, runner, _, _) = MacroWithCraft(settings, () => null);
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
        var (macro, runner, sim, _) = MacroWithCraft(settings, Setup);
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
}
