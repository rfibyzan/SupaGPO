using SupaGPO.Core.Fishing;
using SupaGPO.Core.Settings;

namespace SupaGPO.Core.Tests;

public class FacingAlignerTests
{
    private const double Deg = Math.PI / 180;

    /// <summary>
    /// A character in Roblox: while shift lock is on it turns to the camera, and it keeps that facing when the lock
    /// goes off. Each Shift press seen in <see cref="FakeInput.Calls"/> toggles the lock, unless the game ignores it.
    /// </summary>
    internal sealed class SimBody(FakeInput input, double bodyDeg, double cameraDeg = 0)
    {
        public double BodyDeg = bodyDeg, CameraDeg = cameraDeg;
        public bool IgnoresShift, Unreadable;
        private int _seen;
        private bool _lock;

        public (double X, double Z)? Body()
        {
            int taps = input.Calls.Count(c => c == $"TapKey{FacingAligner.ShiftKey}");
            for (; _seen < taps; _seen++)
            {
                if (!IgnoresShift) _lock = !_lock;
                if (_lock) BodyDeg = CameraDeg;
            }
            if (_lock) BodyDeg = CameraDeg;
            return Unreadable ? null : Dir(BodyDeg);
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
}
