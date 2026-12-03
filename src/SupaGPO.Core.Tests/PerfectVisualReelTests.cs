using SupaGPO.Core.Fishing;
using SupaGPO.Core.Roblox;
using SupaGPO.Core.Settings;
using Xunit;

namespace SupaGPO.Core.Tests;

public class PerfectVisualReelTests
{
    private static readonly PerfectVisualReelTuning T = PerfectVisualReelTuning.Engine;

    [Fact]
    public void Tuning_DefaultsMatchOriginalConstructor()
    {
        var t = new PerfectVisualReelTuning();
        Assert.Equal(0.1, t.EdgeBoundary);
        Assert.Equal(2.7, t.Kp);
        Assert.Equal(0.08, t.Ki);
        Assert.Equal(3.6, t.Kd);
        Assert.Equal(0.23, t.FishPredT);
        Assert.Equal(0.05, t.CenterZoneRatio);
        Assert.Equal(-0.3, t.ReleaseAcceleration);
        Assert.False(t.UsePrediction);
        Assert.True(T.UsePrediction);
    }

    [Theory]
    [InlineData(0.50, 0.40, true)]   // fish above bar by more than max(0.015, size*0.04) → hold
    [InlineData(0.50, 0.49, false)]
    [InlineData(0.30, 0.50, false)]
    public void Warmup_HoldsWhenFishClearlyAbove(double fish, double bar, bool held)
    {
        var c = new PerfectVisualReelController();
        c.Reset(10);
        var d = c.Decide(new VisualReelMetrics(fish, bar, 0.2), T, 10.1);
        Assert.Equal("Warmup", d.Mode);
        Assert.Equal(held, d.Held);
    }

    [Theory]
    [InlineData(0.05, true)]
    [InlineData(0.95, false)]
    public void EdgeRecovery_PushesBarBackFromTheEdges(double bar, bool held)
    {
        var c = new PerfectVisualReelController();
        c.Reset(0);
        var d = c.Decide(new VisualReelMetrics(0.5, bar, 0.2), T, 1);
        Assert.Equal("Edge recovery", d.Mode);
        Assert.Equal(held, d.Held);
    }

    [Theory]
    [InlineData(0.7, true)]
    [InlineData(0.3, false)]
    public void HardCorrection_WhenFarAndNotClosing(double fish, bool held)
    {
        var c = new PerfectVisualReelController();
        c.Reset(0);
        var d = c.Decide(new VisualReelMetrics(fish, 0.5, 0.2), T, 1);
        Assert.Equal("Hard correction", d.Mode);
        Assert.Equal(held, d.Held);
    }

    [Fact]
    public void CloseToFish_UsesPidModes()
    {
        var c = new PerfectVisualReelController();
        c.Reset(0);
        var d = c.Decide(new VisualReelMetrics(0.502, 0.5, 0.2), T, 1);
        Assert.Contains(d.Mode, new[] { "Fine tracking", "Center pulse" });
    }

    /// <summary>
    /// Closed loop against a simple bar model (holding accelerates the bar up, releasing lets it fall):
    /// the ported controller must keep the bar near a slowly moving fish.
    /// </summary>
    [Fact]
    public void ClosedLoop_TracksMovingFish()
    {
        var c = new PerfectVisualReelController();
        double bar = 0.5, vel = 0, t = 0, dt = 0.008, sumErr = 0;
        int n = 0;
        c.Reset(t);
        for (int i = 0; i < 2500; i++)
        {
            t += dt;
            double fish = 0.5 + 0.25 * Math.Sin(t * 0.8);
            var d = c.Decide(new VisualReelMetrics(fish, bar, 0.2), T, t);
            vel += (d.Held ? 1.6 : -1.6) * dt;
            vel = Math.Clamp(vel, -0.9, 0.9);
            bar = Math.Clamp(bar + vel * dt, 0, 1);
            if (bar is 0 or 1) vel = 0;
            if (t > 3) { sumErr += Math.Abs(fish - bar); n++; }
        }
        Assert.True(sumErr / n < 0.08, $"mean |fish-bar| = {sumErr / n:F3}");
    }

    // memory reader

    private sealed class FishingGui
    {
        public readonly FakeRobloxWorld Mem = new();
        public readonly long LocalPlayer, PlayerGui, Bill, Frame, Info, Player, Goal;

        public FishingGui()
        {
            long players = Mem.NewInstance("Players", "Players");
            LocalPlayer = Mem.NewInstance("Me", "Player", players);
            PlayerGui = Mem.NewInstance("PlayerGui", "PlayerGui", LocalPlayer);
            Bill = Mem.NewInstance("FishingUIBill", "BillboardGui", PlayerGui);
            Frame = Mem.NewInstance("Frame", "Frame", Bill);
            Info = Mem.NewInstance("InfoText", "TextLabel", Frame);
            Player = Mem.NewInstance("Player", "Frame", Frame);
            Goal = Mem.NewInstance("Goal", "Frame", Frame);
            Visible(Frame, true);
            Visible(Info, false);
            Set(Player, 0.6f, 0.2f);
            Set(Goal, 0.3f, 0.05f);
        }

        public void Visible(long gui, bool v) => Mem.WriteBytes(gui + FakeRobloxWorld.GuiVisible, [(byte)(v ? 1 : 0)]);

        public void Set(long gui, float y, float h, int yOffset = 0)
        {
            Mem.WriteBytes(gui + FakeRobloxWorld.GuiPosition, [.. BitConverter.GetBytes(0.5f), .. BitConverter.GetBytes(0),
                .. BitConverter.GetBytes(y), .. BitConverter.GetBytes(yOffset)]);
            Mem.WriteBytes(gui + FakeRobloxWorld.GuiSize, [.. BitConverter.GetBytes(1f), .. BitConverter.GetBytes(0),
                .. BitConverter.GetBytes(h), .. BitConverter.GetBytes(0)]);
        }

        public FishingUiReader Reader() => new(new RobloxInstances(Mem), () => LocalPlayer);
    }

    [Fact]
    public void Reader_ReadsPlayerAndGoalScales()
    {
        var g = new FishingGui();
        var r = g.Reader().Read();
        Assert.NotNull(r);
        Assert.True(r!.Active);
        Assert.Equal(0.6f, r.PlayerY);
        Assert.Equal(0.3f, r.GoalY);
        Assert.Equal(0.2f, r.PlayerHeight);
        Assert.Equal(0.7, r.Metrics.Fish, 5);
        Assert.Equal(0.4, r.Metrics.Bar, 5);
    }

    /// <summary>
    /// GPO rebuilt the minigame UI (rod put away and taken out, after an Auto Craft trip): the old Player is gone from
    /// the Frame, but its freed memory still names the Frame as parent and holds garbage.
    /// </summary>
    [Fact]
    public void Reader_UiRebuilt_StaleCachedChildIsDroppedOnTheNextRead()
    {
        var g = new FishingGui();
        var reader = g.Reader();
        Assert.True(reader.Read()!.Active);

        g.Mem.RemoveChild(g.Frame, g.Player);
        g.Set(g.Player, 1.7f, 0.2f);
        long fresh = g.Mem.NewInstance("Player", "Frame", g.Frame);
        g.Set(fresh, 0.4f, 0.2f);

        Assert.Null(reader.Read());   // the stale child is read once
        Assert.Contains("out of range", reader.LastFailure);
        var again = reader.Read();
        Assert.NotNull(again);
        Assert.Equal(0.4f, again!.PlayerY);
        Assert.Null(reader.LastFailure);
    }

    [Fact]
    public void Reader_InactiveWhenHiddenOrCompleted_MissingWithoutBill()
    {
        var g = new FishingGui();
        var reader = g.Reader();
        g.Visible(g.Frame, false);
        Assert.False(reader.Read()!.Active);

        g.Visible(g.Frame, true);
        g.Visible(g.Info, true);
        g.Mem.WriteStdString(g.Info + FakeRobloxWorld.GuiText, "Fishing completed!");
        Assert.False(reader.Read()!.Active);

        g.Mem.WriteStdString(g.Info + FakeRobloxWorld.GuiText, "Hold to reel");
        Assert.True(reader.Read()!.Active);

        g.Mem.RemoveChild(g.PlayerGui, g.Bill);              // Destroy(): unparented
        g.Mem.WritePtr(g.Bill + FakeRobloxWorld.Parent, 0);
        var missing = reader.Read()!;
        Assert.False(missing.Active);
        Assert.False(missing.HasUi);
    }

    [Fact]
    public void Reader_RejectsPixelOffsets()
    {
        var g = new FishingGui();
        g.Set(g.Player, 0.6f, 0.2f, yOffset: 12);
        Assert.Null(g.Reader().Read());
    }

    [Theory]
    [InlineData("Fishing completed", true)]
    [InlineData("  FISHING COMPLETE…  ", true)]
    [InlineData("fishing completed!!", true)]
    [InlineData("Fishing", false)]
    public void CompletedText(string text, bool done) => Assert.Equal(done, FishingUiReader.IsCompletedText(text));

    // macro

    private static readonly FishingUiReading Active = new(true, 0x5000, 0.6f, 0.3f, 0.2f); // fish above bar

    private static (GpoFishingMacro Macro, FakeInput Input, GpoFishingMacroTests.FakeScreen Screen) Macro(
        Func<FishingUiReading?> ui, FishingBaitSelector? bait = null)
    {
        var input = new FakeInput();
        var screen = new GpoFishingMacroTests.FakeScreen();
        var settings = new FishingSettings(AutoRefillBait: false);
        var macro = new GpoFishingMacro(input, screen, () => settings, () => 1234, () => 0, autoThread: false,
            fishingUi: ui, baitSelector: bait);
        return (macro, input, screen);
    }

    [Fact]
    public void Macro_Casts350ms_TracksFromMemory_RecastsThreeSecondsAfterCatch()
    {
        FishingUiReading ui = FishingUiReading.Inactive;
        var (macro, input, screen) = Macro(() => ui);
        macro.Start();
        Assert.Equal(350, macro.Step(1000));             // Idle → cast: hold 350 ms
        macro.Step(1350);                                // release, 17 s watchdog armed
        macro.Step(1600);                                // waiting for bite (memory UI seen)
        Assert.Equal(FishingPhase.WaitBite, macro.Phase);
        Assert.Equal(0, screen.Captures);                // no screen capture with the memory UI

        ui = Active;
        Assert.Equal(GpoFishingMacro.TrackPollMs, macro.Step(1700));
        Assert.Equal(FishingPhase.Reel, macro.Phase);
        Assert.Equal(1, macro.Minigames);
        Assert.True(input.LeftHeld);                      // warmup: fish clearly above → hold

        ui = FishingUiReading.Inactive;                   // "Fishing completed"
        macro.Step(2000);
        Assert.False(input.LeftHeld);
        Assert.Equal(FishingPhase.WaitBite, macro.Phase);  // 300 ms debounce
        macro.Step(2299);
        Assert.Equal(FishingPhase.WaitBite, macro.Phase);
        macro.Step(2300);                                 // debounce passed → next cast at 2000 + 3000
        Assert.Equal(FishingPhase.WaitBite, macro.Phase);
        macro.Step(4999);
        Assert.Equal(FishingPhase.WaitBite, macro.Phase);
        macro.Step(5000);
        Assert.Equal(FishingPhase.Cooldown, macro.Phase);
        macro.Step(5001);                                 // Cooldown → CastDown
        macro.Step(5002);
        Assert.Equal(FishingPhase.CastUp, macro.Phase);   // recast
        macro.Stop();
    }

    [Fact]
    public void Macro_BillAppearsOnlyOnBite_StillUsesMemoryPath()
    {
        FishingUiReading ui = FishingUiReading.Missing;   // no FishingUIBill until the bite
        var (macro, _, screen) = Macro(() => ui);
        macro.Start();
        macro.Step(0); macro.Step(350); macro.Step(600); macro.Step(700);
        Assert.Equal(0, screen.Captures);                 // never falls back to screen detection
        ui = Active;
        macro.Step(800);
        Assert.Equal(FishingPhase.Reel, macro.Phase);
        Assert.Equal("Fishing · tracking", macro.StatusText);
        macro.Stop();
    }

    [Fact]
    public void Macro_EquipsRodOnlyWhenNotHeld_ThreeTries()
    {
        var input = new FakeInput();
        bool held = false;
        var settings = new FishingSettings(AutoRefillBait: false, RodSlot: 5, EquipOnStart: true);
        var macro = new GpoFishingMacro(input, new GpoFishingMacroTests.FakeScreen(), () => settings, () => 1234, () => 0,
            autoThread: false, fishingUi: () => FishingUiReading.Missing, rodEquipped: () => held);
        macro.Start();
        macro.Step(0);                                    // Idle → CastDown: no blind toggle
        macro.Step(1);                                    // not held → press 5
        Assert.Single(input.Calls, $"TapKey{0x35}");
        macro.Step(500);                                  // waits for the retry window
        Assert.Single(input.Calls, $"TapKey{0x35}");
        held = true;
        macro.Step(1001);
        Assert.Equal(FishingPhase.CastUp, macro.Phase);   // rod held → cast
        Assert.Single(input.Calls, $"TapKey{0x35}");
        macro.Stop();

        held = false;
        macro.Start();
        long t = 10_000;
        for (int i = 0; i < 6; i++, t += 1001) macro.Step(t);
        Assert.False(macro.Running);                      // "Equip failed after 3 attempts"
        Assert.Contains("Equip failed after 3 attempts", macro.StatusText);
    }

    [Fact]
    public void Macro_UiFlickerUnder300ms_IsTheSameMinigame()
    {
        FishingUiReading ui = FishingUiReading.Inactive;
        var (macro, _, _) = Macro(() => ui);
        macro.Start();
        macro.Step(0); macro.Step(350); macro.Step(400);
        ui = Active; macro.Step(500);
        ui = FishingUiReading.Inactive; macro.Step(600);  // flicker
        ui = Active; macro.Step(800);                     // back within 300 ms
        Assert.Equal(FishingPhase.Reel, macro.Phase);
        Assert.Equal(1, macro.Minigames);
        macro.Stop();
    }

    [Fact]
    public void Macro_NoBiteWithin17s_Recasts()
    {
        var (macro, _, _) = Macro(() => FishingUiReading.Inactive);
        macro.Start();
        macro.Step(0);
        macro.Step(350);                                  // watchdog: next cast at 350 + 17000
        macro.Step(600);
        macro.Step(17_349);
        Assert.Equal(FishingPhase.WaitBite, macro.Phase);
        macro.Step(17_350);
        Assert.Equal(FishingPhase.Cooldown, macro.Phase);
        macro.Step(17_351);
        macro.Step(17_352);
        Assert.Equal(FishingPhase.CastUp, macro.Phase);
        macro.Stop();
    }

    [Fact]
    public void Macro_FrozenUi_ReleasesAndRecovers()
    {
        var (macro, input, _) = Macro(() => Active);
        macro.Start();
        macro.Step(0);
        macro.Step(350);
        macro.Step(600);
        Assert.Equal(FishingPhase.Reel, macro.Phase);
        Assert.Equal(GpoFishingMacro.RecoverPollMs, macro.Step(600 + GpoFishingMacro.FrozenUiMs));
        Assert.False(input.LeftHeld);
        Assert.Equal("Fishing · recovering tracker", macro.StatusText);
        Assert.Equal(GpoFishingMacro.TrackPollMs, macro.Step(600 + GpoFishingMacro.FrozenUiMs + GpoFishingMacro.FrozenRecoverMs));
        macro.Stop();
    }

    // bait

    [Theory]
    [InlineData("x12", 12)]
    [InlineData(" X 1,234 ", 1234)]
    [InlineData("7", 7)]
    [InlineData("x-1", null)]
    [InlineData("abc", null)]
    public void ParseBaitCount(string text, int? count) => Assert.Equal(count, FishingBaitGui.ParseBaitCount(text));

    [Theory]
    [InlineData(3, 10, FishingBaitGui.Legendary)]
    [InlineData(0, 10, FishingBaitGui.Common)]
    [InlineData(0, 0, null)]
    public void Preferred_LegendaryFirst(int leg, int common, string? name) => Assert.Equal(name, FishingBaitGui.Preferred(leg, common));

    [Fact]
    public void BaitSelector_ClicksStableButtonOnce_ThenCastsWhenSelected()
    {
        var input = new FakeInput();
        var rect = new GuiRect(100, 200, 80, 40);
        var read = new FishingBaitRead(new FishingBaitChoice(FishingBaitGui.Legendary, rect, 5, false), null);
        var sel = new FishingBaitSelector(() => read, new GuiClicker(input, _ => { }));
        var client = new SupaGPO.Core.Visual.PixelRect(10, 20, 800, 600);

        Assert.False(sel.Ready(0, client));               // first sighting
        Assert.False(sel.Ready(249, client));             // not stable for 250 ms yet
        Assert.DoesNotContain("LeftDown", input.Calls);
        Assert.False(sel.Ready(250, client));             // click
        Assert.Contains("MoveCursor150,240", input.Calls); // client origin + rect center
        Assert.Single(input.Calls, "LeftDown");
        Assert.False(sel.Ready(300, client));             // 600 ms click cooldown
        Assert.Single(input.Calls, "LeftDown");

        read = read with { Choice = read.Choice! with { Selected = true } };
        Assert.True(sel.Ready(400, client));
        Assert.Equal("Fishing · Legendary Fish Bait selected", sel.Status);
    }

    [Fact]
    public void BaitSelector_NoBait_BlocksCasting()
    {
        var sel = new FishingBaitSelector(() => new FishingBaitRead(null, null), new GuiClicker(new FakeInput(), _ => { }));
        Assert.False(sel.Ready(0, new SupaGPO.Core.Visual.PixelRect(0, 0, 800, 600)));
        Assert.Equal("Fishing · no Legendary or Common bait available", sel.Status);
    }

    [Fact]
    public void Macro_WaitsForBaitSelection_BeforeCasting()
    {
        var input = new FakeInput();
        bool selected = false;
        var sel = new FishingBaitSelector(() => new FishingBaitRead(
            new FishingBaitChoice(FishingBaitGui.Common, new GuiRect(0, 0, 50, 50), 20, selected), null),
            new GuiClicker(input, _ => { }));
        var (macro, mInput, _) = Macro(() => FishingUiReading.Inactive, sel);
        macro.Start();
        macro.Step(0); macro.Step(350); macro.Step(600); // first cast (memory UI not known yet: no bait gate)
        macro.Step(17_350); macro.Step(17_351);           // watchdog → Cooldown → CastDown
        macro.Step(17_352);                               // cast blocked: bait not selected
        Assert.Equal(FishingPhase.CastDown, macro.Phase);
        Assert.Equal("Fishing · selecting Common Fish Bait", macro.StatusText);
        selected = true;
        macro.Step(17_500);
        Assert.Equal(FishingPhase.CastUp, macro.Phase);
        macro.Stop();
    }
}
