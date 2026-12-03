using SupaGPO.Core.Fishing;
using SupaGPO.Core.Settings;

namespace SupaGPO.Core.Tests;

public class FacingAlignerTests
{
    private const double Deg = Math.PI / 180;

    /// <summary>
    /// A character in Roblox: while shift lock is on it turns to the camera, and it keeps that facing when the lock
    /// goes off. Each Shift press seen in <see cref="FakeInput.Calls"/> toggles the lock, unless the game ignores it
    /// (all presses, or only press number <see cref="LostPress"/>). While locked, the OS cursor sits at screen centre.
    /// </summary>
    internal sealed class SimBody(FakeInput input, double bodyDeg, double cameraDeg = 0)
    {
        public double BodyDeg = bodyDeg, CameraDeg = cameraDeg;
        public bool IgnoresShift, Unreadable;
        public int LostPress;   // 1-based; 0 = none lost
        public bool StuckOn;    // once locked, Shift no longer turns it off
        private int _seen;
        private bool _lock;

        public bool Locked { get { Sync(); return _lock; } }

        public (double X, double Z)? Body()
        {
            Sync();
            return Unreadable ? null : Dir(BodyDeg);
        }

        /// <summary>The OS cursor: screen centre while locked, else where the last MoveCursor put it.</summary>
        public void ModelCursor(int centreX, int centreY) => input.Cursor = () =>
        {
            if (Locked) return (centreX, centreY);
            string? last = input.Calls.LastOrDefault(c => c.StartsWith("MoveCursor"));
            if (last is null) return (centreX, centreY);
            var xy = last["MoveCursor".Length..].Split(',');
            return (int.Parse(xy[0]), int.Parse(xy[1]));
        };

        private void Sync()
        {
            int taps = input.Calls.Count(c => c == $"TapKey{FacingAligner.ShiftKey}");
            for (; _seen < taps; _seen++)
            {
                if (!IgnoresShift && _seen + 1 != LostPress && !(StuckOn && _lock)) _lock = !_lock;
                if (_lock) BodyDeg = CameraDeg;
            }
        }

        public (double X, double Z)? Camera() => Dir(CameraDeg);

        private static (double X, double Z) Dir(double deg) => (Math.Sin(deg * Deg), Math.Cos(deg * Deg));
    }

    private static FacingState Run(FacingAligner a, int max = 50)
    {
        long now = 0;
        for (int i = 0; i < max; i++)
        {
            var s = a.Step(now);
            if (s != FacingState.Working) return s;
            now += a.WaitMs;
        }
        return FacingState.Working;
    }

    private static int ShiftTaps(FakeInput input) => input.Calls.Count(c => c == $"TapKey{FacingAligner.ShiftKey}");

    [Fact]
    public void AngleDeg_IsTheAngleBetweenDirections()
    {
        Assert.Equal(90, FacingAligner.AngleDeg((1, 0), (0, 1)), 9);
        Assert.Equal(180, FacingAligner.AngleDeg((1, 0), (-1, 0)), 9);
        Assert.Equal(0, FacingAligner.AngleDeg((1, 0), (1, 0)), 9);
    }

    [Fact]
    public void AlreadyFacingTheCamera_PressesNothing()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 10);
        var a = new FacingAligner(input, body.Body, body.Camera);

        Assert.Equal(FacingState.Aligned, a.Step(0));
        Assert.Equal(0, ShiftTaps(input));
    }

    [Fact]
    public void FacingSideways_ShiftOnThenOff_ThenAligned()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 90);
        var a = new FacingAligner(input, body.Body, body.Camera);

        Assert.Equal(FacingState.Aligned, Run(a));
        Assert.Equal(2, ShiftTaps(input));
    }

    [Fact]
    public void ShiftLockOff_FailsAfterTwoTries()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 180) { IgnoresShift = true };
        var a = new FacingAligner(input, body.Body, body.Camera);

        Assert.Equal(FacingState.Failed, Run(a));
        Assert.Equal(4, ShiftTaps(input));
        Assert.Equal("Character is not facing the water. Turn on Shift Lock Switch in Roblox settings.", a.Status);
    }

    [Fact]
    public void UnreadableFacing_Fails()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 90) { Unreadable = true };
        var a = new FacingAligner(input, body.Body, body.Camera);

        Assert.Equal(FacingState.Failed, Run(a));
        Assert.Equal("Cannot read the character's facing", a.Status);
        Assert.Equal(0, ShiftTaps(input));
    }

    [Fact]
    public void Reset_StartsOver()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 180) { IgnoresShift = true };
        var a = new FacingAligner(input, body.Body, body.Camera);
        Assert.Equal(FacingState.Failed, Run(a));

        body.BodyDeg = 5;
        a.Reset();
        Assert.Equal(FacingState.Aligned, Run(a));
    }

    private static (GpoFishingMacro Macro, FakeInput Input, List<string> Statuses) MacroWith(SimBody? body, FakeInput input)
    {
        var spot = new FishingSetup(0, 0, 0, 0, 1, 0, 1, 0.5, 0.5, DateTime.UtcNow);
        var settings = new FishingSettings(AutoRefillBait: false, RestoreCamera: false);
        var facing = body is null ? null : new FacingAligner(input, body.Body, body.Camera);
        var macro = new GpoFishingMacro(input, new GpoFishingMacroTests.FakeScreen(), () => settings,
            () => 1234, () => 0, autoThread: false, setup: () => spot, facing: facing);
        var statuses = new List<string>();
        macro.StatusChanged += () => statuses.Add(macro.StatusText);
        macro.Start();
        long t = 0;
        while (macro.Phase != FishingPhase.CastUp && t < 10_000) { macro.Step(t); t += 10; }
        return (macro, input, statuses);
    }

    [Fact]
    public void Macro_FacesTheCameraBeforeCasting()
    {
        var input = new FakeInput();
        var (macro, _, _) = MacroWith(new SimBody(input, bodyDeg: 90), input);

        Assert.Equal(FishingPhase.CastUp, macro.Phase);
        int firstCast = input.Calls.IndexOf("LeftDown");
        Assert.Equal(2, input.Calls.Take(firstCast).Count(c => c == $"TapKey{FacingAligner.ShiftKey}"));
        macro.Stop();
    }

    [Fact]
    public void Macro_AlreadyFacing_NoShift()
    {
        var input = new FakeInput();
        var (macro, _, _) = MacroWith(new SimBody(input, bodyDeg: 5), input);

        Assert.Equal(FishingPhase.CastUp, macro.Phase);
        Assert.Equal(0, ShiftTaps(input));
        macro.Stop();
    }

    [Fact]
    public void Macro_FacingFails_CastsAnyway()
    {
        var input = new FakeInput();
        var (macro, _, statuses) = MacroWith(new SimBody(input, bodyDeg: 180) { IgnoresShift = true }, input);

        Assert.Equal(FishingPhase.CastUp, macro.Phase);
        Assert.Contains("Character is not facing the water. Turn on Shift Lock Switch in Roblox settings. · fishing anyway",
            statuses);
        macro.Stop();
    }

    [Fact]
    public void Abort_WhileShiftLockIsOn_TurnsItOff()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 90);
        var a = new FacingAligner(input, body.Body, body.Camera);
        Assert.Equal(FacingState.Working, a.Step(0));
        Assert.Equal(1, ShiftTaps(input));

        a.Abort();

        Assert.Equal(2, ShiftTaps(input));
    }

    [Fact]
    public void Abort_WhenShiftLockIsOff_PressesNothing()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 5);
        var a = new FacingAligner(input, body.Body, body.Camera);
        a.Step(0);

        a.Abort();

        Assert.Equal(0, ShiftTaps(input));
    }

    [Fact]
    public void Macro_FacingFails_HintStaysOnScreenThenNextCastSkipsShift()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 180) { IgnoresShift = true };
        var spot = new FishingSetup(0, 0, 0, 0, 1, 0, 1, 0.5, 0.5, DateTime.UtcNow);
        var settings = new FishingSettings(AutoRefillBait: false, RestoreCamera: false, BiteTimeoutSec: 5);
        var macro = new GpoFishingMacro(input, new GpoFishingMacroTests.FakeScreen(), () => settings,
            () => 1234, () => 0, autoThread: false, setup: () => spot,
            facing: new FacingAligner(input, body.Body, body.Camera));
        long t = 0;
        var shown = new List<(long T, string Status)>();
        macro.StatusChanged += () => shown.Add((t, macro.StatusText));
        macro.Start();
        int casts = 0;
        var phase = macro.Phase;
        for (; t < 20_000 && casts < 2; t += 10)
        {
            macro.Step(t);
            if (macro.Phase == FishingPhase.CastUp && phase != FishingPhase.CastUp) casts++;
            phase = macro.Phase;
        }

        Assert.Equal(2, casts);
        const string hint = "Character is not facing the water. Turn on Shift Lock Switch in Roblox settings. · fishing anyway";
        int i = shown.FindIndex(s => s.Status == hint);
        Assert.True(i >= 0 && i + 1 < shown.Count);
        Assert.True(shown[i + 1].T - shown[i].T >= 1000, "the hint is replaced before it can be read");
        Assert.Equal(4, ShiftTaps(input));   // the second cast does not try again within the minute
        macro.Stop();
    }

    [Fact]
    public void Macro_StopBetweenTheShiftPresses_TurnsShiftLockOff()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 90);
        var macro = new GpoFishingMacro(input, new GpoFishingMacroTests.FakeScreen(),
            () => new FishingSettings(AutoRefillBait: false, RestoreCamera: false), () => 1234, () => 0,
            autoThread: false, setup: () => new FishingSetup(0, 0, 0, 0, 1, 0, 1, 0.5, 0.5, DateTime.UtcNow),
            facing: new FacingAligner(input, body.Body, body.Camera));
        macro.Start();
        for (long t = 0; t < 10_000 && ShiftTaps(input) == 0; t += 10) macro.Step(t);
        Assert.Equal(1, ShiftTaps(input));

        macro.Stop();

        Assert.Equal(2, ShiftTaps(input));
    }

    /// <summary>Shift lock parks the cursor at screen centre; a click before Roblox sees the move lands there.</summary>
    [Fact]
    public void Macro_AfterShiftLock_AimsTheCursorAndWaitsBeforeTheClick()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 90);
        var macro = new GpoFishingMacro(input, new GpoFishingMacroTests.FakeScreen(),
            () => new FishingSettings(AutoRefillBait: false, RestoreCamera: false), () => 1234, () => 0,
            autoThread: false, setup: () => new FishingSetup(0, 0, 0, 0, 1, 0, 1, 0.5, 0.5, DateTime.UtcNow),
            facing: new FacingAligner(input, body.Body, body.Camera));
        var callsAt = new List<long>();   // time of each recorded call
        macro.Start();
        for (long t = 0; t < 10_000 && !input.Calls.Contains("LeftDown"); t += 10)
        {
            macro.Step(t);
            while (callsAt.Count < input.Calls.Count) callsAt.Add(t);
        }

        int lastShift = input.Calls.LastIndexOf($"TapKey{FacingAligner.ShiftKey}");
        int click = input.Calls.IndexOf("LeftDown");
        int aim = input.Calls.FindIndex(lastShift, c => c.StartsWith("MoveCursor"));
        Assert.InRange(aim, lastShift + 1, click - 1);
        Assert.True(callsAt[click] - callsAt[aim] >= GpoFishingMacro.AimSettleMs, "clicked before Roblox saw the cursor move");
        macro.Stop();
    }

    [Fact]
    public void Macro_NoShiftPressed_CastsWithoutTheAimWait()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 5);
        var macro = new GpoFishingMacro(input, new GpoFishingMacroTests.FakeScreen(),
            () => new FishingSettings(AutoRefillBait: false, RestoreCamera: false), () => 1234, () => 0,
            autoThread: false, setup: () => new FishingSetup(0, 0, 0, 0, 1, 0, 1, 0.5, 0.5, DateTime.UtcNow),
            facing: new FacingAligner(input, body.Body, body.Camera));
        macro.Start();
        long t = 0;
        for (; t < 10_000 && !input.Calls.Contains("LeftDown"); t += 10) macro.Step(t);

        Assert.True(t < GpoFishingMacro.AimSettleMs, $"first cast took {t} ms");
        macro.Stop();
    }

    private static GpoFishingMacro AimMacro(FakeInput input, SimBody body) =>
        new(input, new GpoFishingMacroTests.FakeScreen(),
            () => new FishingSettings(AutoRefillBait: false, RestoreCamera: false), () => 1234, () => 0,
            autoThread: false, setup: () => new FishingSetup(0, 0, 0, 0, 1, 0, 1, 0.62, 0.1, DateTime.UtcNow),
            facing: new FacingAligner(input, body.Body, body.Camera));

    private static void RunToFirstClick(GpoFishingMacro macro, FakeInput input)
    {
        macro.Start();
        for (long t = 0; t < 10_000 && !input.Calls.Contains("LeftDown"); t += 10) macro.Step(t);
    }

    /// <summary>Roblox ignores SetCursorPos until the mouse really moves (see GuiClicker.Hover).</summary>
    [Fact]
    public void Macro_AfterShiftLock_NudgesTheCursorSoRobloxSeesTheMove()
    {
        var input = new FakeInput();
        var macro = AimMacro(input, new SimBody(input, bodyDeg: 90));
        RunToFirstClick(macro, input);

        int lastShift = input.Calls.LastIndexOf($"TapKey{FacingAligner.ShiftKey}");
        int aim = input.Calls.FindIndex(lastShift, c => c == "MoveCursor496,60");
        int click = input.Calls.IndexOf("LeftDown");
        Assert.True(aim > lastShift && aim < click);
        Assert.Contains("MoveRelative1,0", input.Calls.Skip(aim).Take(click - aim));
        macro.Stop();
    }

    [Fact]
    public void Macro_ShiftLockStillOn_PressesShiftAgainBeforeTheClick()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 90) { LostPress = 2 };   // the lock-off press did not register
        body.ModelCursor(400, 300);
        var macro = AimMacro(input, body);
        RunToFirstClick(macro, input);

        Assert.Contains("LeftDown", input.Calls);
        Assert.False(body.Locked, "cast with shift lock on: the click lands at screen centre");
        Assert.Equal(3, ShiftTaps(input));
        Assert.Equal((496, 60), input.GetCursorPosition());
        macro.Stop();
    }

    [Fact]
    public void Macro_ShiftLockStuckOn_GivesUpAfterTwoMorePressesAndCasts()
    {
        var input = new FakeInput();
        var body = new SimBody(input, bodyDeg: 90) { StuckOn = true };
        body.ModelCursor(400, 300);
        var macro = AimMacro(input, body);
        RunToFirstClick(macro, input);

        Assert.Contains("LeftDown", input.Calls);
        Assert.Equal(2 + 2, ShiftTaps(input));
        macro.Stop();
    }
}
