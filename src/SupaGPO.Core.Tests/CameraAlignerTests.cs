using SupaGPO.Core.Fishing;
using SupaGPO.Core.Settings;
using Xunit;

namespace SupaGPO.Core.Tests;

public class CameraAlignerTests
{
    private const double Deg = Math.PI / 180;

    /// <summary>
    /// A Roblox camera: right-drag turns it by a sensitivity the aligner does not know (any sign), pitch
    /// is clamped like Roblox's (±80°), and each wheel notch zooms in or out by a fixed factor.
    /// </summary>
    private sealed class SimCamera(double yawPerPx, double pitchPerPx, double zoomFactor = 0.85) : ICameraMouse
    {
        public double Yaw, Pitch, Distance = 20, MinDistance = 0.5;
        public bool Frozen;
        public int Drags, Notches;
        public readonly List<(int X, int Y)> At = new();

        public void Drag(int x, int y, int dx, int dy)
        {
            Drags++;
            At.Add((x, y));
            if (Frozen) return;
            Yaw += dx * yawPerPx;
            Pitch = Math.Clamp(Pitch + dy * pitchPerPx, -80 * Deg, 80 * Deg);
        }

        public void Wheel(int x, int y, int notches)
        {
            At.Add((x, y));
            Notches += Math.Abs(notches);
            if (Frozen) return;
            for (int i = 0; i < Math.Abs(notches); i++)
                Distance = Math.Max(MinDistance, notches > 0 ? Distance * zoomFactor : Distance / zoomFactor);
        }

        public CameraPose Pose() => new(Math.Atan2(Math.Sin(Yaw), Math.Cos(Yaw)), Pitch, Distance);
    }

    private static CameraAlignState Run(CameraAligner a, CameraTarget t, int max = 200)
    {
        for (int i = 0; i < max; i++)
        {
            var s = a.Step(t, 500, 400);
            if (s != CameraAlignState.Working) return s;
        }
        return CameraAlignState.Working;
    }

    [Theory]
    [InlineData(0.0025, -0.002)]   // mouse right turns right, mouse down tilts up
    [InlineData(-0.004, 0.0015)]   // inverted, different sensitivity
    [InlineData(0.0008, -0.0008)]  // low sensitivity: several drags
    public void TurnsAndTiltsToTheSavedCamera_AnySensitivity(double yawGain, double pitchGain)
    {
        var cam = new SimCamera(yawGain, pitchGain) { Yaw = 150 * Deg, Pitch = -10 * Deg };
        var a = new CameraAligner(cam, () => cam.Pose());
        var target = new CameraTarget(-117.5 * Deg, -32.7 * Deg, null);

        Assert.Equal(CameraAlignState.Aligned, Run(a, target));
        Assert.InRange(Math.Abs(Math.IEEERemainder(cam.Yaw - target.Yaw, 2 * Math.PI)), 0, CameraAligner.AngleTolerance);
        Assert.InRange(Math.Abs(cam.Pitch - target.Pitch!.Value), 0, CameraAligner.AngleTolerance);
        Assert.All(cam.At, p => Assert.Equal((500, 400), p));   // always on the cast cursor
    }

    [Fact]
    public void TakesTheShortWayAroundForYaw()
    {
        var cam = new SimCamera(0.002, -0.002) { Yaw = 175 * Deg };
        var a = new CameraAligner(cam, () => cam.Pose());
        Assert.Equal(CameraAlignState.Aligned, Run(a, new CameraTarget(-175 * Deg, null, null)));
        Assert.InRange(cam.Yaw, 175 * Deg, 186 * Deg);   // +10° across ±180, not −350°
    }

    [Fact]
    public void AlreadyAligned_DoesNotTouchTheMouse()
    {
        var cam = new SimCamera(0.002, -0.002) { Yaw = 30 * Deg, Pitch = -20 * Deg, Distance = 13.4 };
        var a = new CameraAligner(cam, () => cam.Pose());
        Assert.Equal(CameraAlignState.Aligned, a.Step(new CameraTarget(30.5 * Deg, -20.3 * Deg, 13.43), 500, 400));
        Assert.Empty(cam.At);
    }

    [Fact]
    public void MatchesTheSavedZoomWithTheWheel()
    {
        var cam = new SimCamera(0.002, -0.002) { Distance = 30 };
        var a = new CameraAligner(cam, () => cam.Pose());
        Assert.Equal(CameraAlignState.Aligned, Run(a, new CameraTarget(0, 0, 13.43)));
        Assert.InRange(cam.Distance, 13.43 * 0.85, 13.43 / 0.85);   // within one notch
        Assert.Equal(0, cam.Drags);

        cam.Distance = 4;                                              // too close: zoom out
        Assert.Equal(CameraAlignState.Aligned, Run(a, new CameraTarget(0, 0, 13.43)));
        Assert.InRange(cam.Distance, 13.43 * 0.85, 13.43 / 0.85);
    }

    [Fact]
    public void ZoomThatCannotChange_StillFinishes()
    {
        var cam = new SimCamera(0.002, -0.002) { Distance = 2, MinDistance = 2 };
        var a = new CameraAligner(cam, () => cam.Pose());
        Assert.Equal(CameraAlignState.Aligned, Run(a, new CameraTarget(0, 0, 0.6)));
        Assert.Contains("zoom stays at", a.Status);
        Assert.InRange(cam.Notches, 1, 4);
    }

    [Fact]
    public void CameraThatDoesNotMove_FailsWithTheOriginalMessage()
    {
        var cam = new SimCamera(0.002, -0.002) { Yaw = 90 * Deg, Frozen = true };
        var a = new CameraAligner(cam, () => cam.Pose());
        Assert.Equal(CameraAlignState.Failed, Run(a, new CameraTarget(0, null, null)));
        Assert.Equal("Camera did not respond to mouse alignment", a.Status);
        Assert.Equal(3, cam.Drags);
    }

    [Fact]
    public void UnreadableCamera_Fails()
    {
        var a = new CameraAligner(new SimCamera(0.002, 0.002), () => null);
        Assert.Equal(CameraAlignState.Failed, a.Step(new CameraTarget(0, null, null), 0, 0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Macro_RestoresTheCameraBeforeCasting(bool restore)
    {
        var cam = new SimCamera(0.002, -0.002) { Yaw = 100 * Deg, Pitch = -5 * Deg, Distance = 13.4 };
        var aligner = new CameraAligner(cam, () => cam.Pose());
        var spot = new FishingSetup(0, 0, 0, 0, 1, Math.Sin(-117.5 * Deg), Math.Cos(-117.5 * Deg), 0.5, 0.5,
            DateTime.UtcNow, Math.Sin(-32.7 * Deg), 13.4);
        var settings = new FishingSettings(AutoRefillBait: false, RestoreCamera: restore);
        var macro = new GpoFishingMacro(new FakeInput(), new GpoFishingMacroTests.FakeScreen(), () => settings,
            () => 1234, () => 0, autoThread: false, setup: () => spot, camera: aligner);
        macro.Start();
        long t = 0;
        while (macro.Phase != FishingPhase.CastUp && t < 10_000) { macro.Step(t); t += 10; }

        Assert.Equal(FishingPhase.CastUp, macro.Phase);
        if (restore)
        {
            Assert.InRange(Math.Abs(Math.IEEERemainder(cam.Yaw + 117.5 * Deg, 2 * Math.PI)), 0, CameraAligner.AngleTolerance);
            Assert.InRange(Math.Abs(cam.Pitch + 32.7 * Deg), 0, CameraAligner.AngleTolerance);
        }
        else Assert.Equal(0, cam.Drags);
        macro.Stop();
    }

    [Fact]
    public void SavedSetup_GivesYawPitchAndZoom()
    {
        var spot = new FishingSetup(0, 0, 0, 0, 1, -0.887, -0.461, 0.71, 0.42, DateTime.UtcNow, -0.540, 13.43);
        var t = spot.CameraTarget();
        Assert.InRange(t.Yaw / Deg, -118, -117);
        Assert.InRange(t.Pitch!.Value / Deg, -33, -32.5);
        Assert.Equal(13.43, t.Distance);

        var old = new FishingSetup(0, 0, 0, 0, 1, 0, -1, 0.5, 0.5, DateTime.UtcNow);
        Assert.Null(old.CameraTarget().Pitch);
        Assert.Null(old.CameraTarget().Distance);
    }
}
