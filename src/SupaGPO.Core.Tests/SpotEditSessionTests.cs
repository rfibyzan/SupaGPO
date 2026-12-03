using System.Numerics;
using SupaGPO.Core.Fishing;
using SupaGPO.Core.Settings;
using SupaGPO.Core.Visual;

namespace SupaGPO.Core.Tests;

public class SpotEditSessionTests
{
    private const double Deg = Math.PI / 180;
    private static readonly PixelRect Client = new(100, 50, 800, 600);
    private static readonly FishingSettings Settings = new(RodSlot: 2);

    private sealed class World
    {
        public readonly FakeInput Input = new();
        public readonly SimCamera Cam = new(0.002, -0.002) { Yaw = 100 * Deg, Pitch = -5 * Deg, Distance = 13.4 };
        public Vector3? Position = Vector3.Zero;
        public FishingUiReading? Ui = FishingUiReading.Inactive;
        public readonly FacingAlignerTests.SimBody Body;
        public readonly SpotEditSession Session;
        public readonly FishingSetup Spot = new(0, 0, 0, 0, 1, Math.Sin(-117.5 * Deg), Math.Cos(-117.5 * Deg),
            0.5, 0.5, DateTime.UtcNow, Math.Sin(-32.7 * Deg), 13.4);

        public World(double bodyDeg = 90)
        {
            Body = new FacingAlignerTests.SimBody(Input, bodyDeg);
            var walker = new RouteWalker(Input, () => Position, () => (0, 1));
            Session = new SpotEditSession(Input, walker, () => Position, () => null,
                new CameraAligner(Cam, () => Cam.Pose()), new FacingAligner(Input, Body.Body, Body.Camera),
                () => Client, () => Ui, () => Settings);
        }

        public long T;
        public readonly List<SpotEditState> Seen = new();

        /// <summary>Steps until the session waits for the player (Adjust) or ends.</summary>
        public SpotEditState RunUntilSettled(int max = 2000, Action<World>? each = null)
        {
            for (int i = 0; i < max; i++)
            {
                each?.Invoke(this);
                var s = Session.State;
                if (Seen.Count == 0 || Seen[^1] != s) Seen.Add(s);
                if (s is SpotEditState.Adjust or SpotEditState.Failed or SpotEditState.Cancelled) return s;
                T += Session.Step(T);
            }
            return Session.State;
        }
    }

    private static ushort RodKey => (ushort)(0x30 + Settings.RodSlot);

    [Fact]
    public void Begin_AtTheSpot_TurnsCameraFacesThenAdjust()
    {
        var w = new World();
        Assert.True(w.Session.Begin(w.Spot, 0));

        Assert.Equal(SpotEditState.Adjust, w.RunUntilSettled());
        Assert.Contains(SpotEditState.Camera, w.Seen);
        Assert.Contains(SpotEditState.Facing, w.Seen);
        Assert.DoesNotContain(w.Input.Calls, c => c.StartsWith("KeyDown"));
        Assert.InRange(Math.Abs(Math.IEEERemainder(w.Cam.Yaw + 117.5 * Deg, 2 * Math.PI)), 0, CameraAligner.AngleTolerance);
        Assert.Equal(2, w.Input.Calls.Count(c => c == $"TapKey{FacingAligner.ShiftKey}"));
    }

    [Fact]
    public void Begin_AwayFromTheSpot_WalksFirst()
    {
        var w = new World { Position = new Vector3(6, 0, 0) };
        Assert.True(w.Session.Begin(w.Spot, 0));
        Assert.Equal(SpotEditState.Walking, w.Session.State);

        int steps = 0;
        Assert.Equal(SpotEditState.Adjust, w.RunUntilSettled(each: x => { if (++steps == 5) x.Position = Vector3.Zero; }));
        Assert.Contains(w.Input.Calls, c => c.StartsWith("KeyDown"));
        Assert.Empty(w.Input.HeldKeys);
    }

    [Fact]
    public void Begin_PositionUnreadable_Fails()
    {
        var w = new World { Position = null };

        Assert.False(w.Session.Begin(w.Spot, 0));
        Assert.Equal(SpotEditState.Failed, w.Session.State);
        Assert.Equal("Cannot read character position", w.Session.Error);
    }

    [Fact]
    public void Begin_CameraFails_FailsWithTheCameraMessage()
    {
        var w = new World();
        w.Cam.Frozen = true;
        w.Session.Begin(w.Spot, 0);

        Assert.Equal(SpotEditState.Failed, w.RunUntilSettled());
        Assert.StartsWith("Could not turn the camera", w.Session.Error);
    }

    [Fact]
    public void TestCast_CastsWaitsThenReelsInWithAClick()
    {
        var w = new World();
        w.Session.Begin(w.Spot, 0);
        w.RunUntilSettled();
        int from = w.Input.Calls.Count;

        Assert.True(w.Session.TestCast(0.25, 0.5));
        long castAt = -1;
        Assert.Equal(SpotEditState.Adjust, w.RunUntilSettled(each: x =>
        {
            if (castAt < 0 && x.Session.State == SpotEditState.TestWatch) castAt = x.T;
        }));

        var calls = w.Input.Calls.Skip(from).ToList();
        int move = calls.IndexOf($"MoveCursor{Client.X + 200},{Client.Y + 300}");
        Assert.True(move >= 0);
        Assert.Equal(new[] { "LeftDown", "LeftUp", "LeftDown", "LeftUp" },
            calls.Skip(move).Where(c => c is "LeftDown" or "LeftUp"));
        Assert.DoesNotContain($"TapKey{RodKey}", calls);
        Assert.True(w.T - castAt >= SpotEditSession.WatchMs);
    }

    [Fact]
    public void TestCast_FishBites_PutsTheRodAwayAndBack()
    {
        var w = new World();
        w.Session.Begin(w.Spot, 0);
        w.RunUntilSettled();
        int from = w.Input.Calls.Count;

        w.Session.TestCast(0.5, 0.5);
        Assert.Equal(SpotEditState.Adjust, w.RunUntilSettled(each: x =>
        {
            if (x.Session.State == SpotEditState.TestWatch) x.Ui = new FishingUiReading(true, 1, 0.5f, 0.5f, 0.1f);
        }));

        var calls = w.Input.Calls.Skip(from).ToList();
        Assert.Single(calls, "LeftDown");
        Assert.Equal(2, calls.Count(c => c == $"TapKey{RodKey}"));
    }

    [Fact]
    public void TestCast_OutsideAdjust_IsRefused()
    {
        var w = new World { Position = new Vector3(6, 0, 0) };
        w.Session.Begin(w.Spot, 0);

        Assert.False(w.Session.TestCast(0.5, 0.5));
        Assert.Equal(SpotEditState.Walking, w.Session.State);
    }

    [Fact]
    public void Cancel_ReleasesKeysAndButtons()
    {
        var w = new World { Position = new Vector3(6, 0, 0) };
        w.Session.Begin(w.Spot, 0);
        w.Session.Step(0);

        w.Session.Cancel();

        Assert.Equal(SpotEditState.Cancelled, w.Session.State);
        Assert.Empty(w.Input.HeldKeys);
        Assert.Contains("ReleaseAll", w.Input.Calls);
    }

    [Fact]
    public void Cancel_BetweenTheShiftPresses_TurnsShiftLockOff()
    {
        var w = new World();
        w.Session.Begin(w.Spot, 0);
        for (int i = 0; i < 2000 && w.Input.Calls.Count(c => c == $"TapKey{FacingAligner.ShiftKey}") == 0; i++)
            w.T += w.Session.Step(w.T);

        w.Session.Cancel();

        Assert.Equal(2, w.Input.Calls.Count(c => c == $"TapKey{FacingAligner.ShiftKey}"));
    }

    [Fact]
    public void TestCast_AfterShiftLock_WaitsForTheCursorBeforeTheClick()
    {
        var w = new World();
        w.Session.Begin(w.Spot, 0);
        w.RunUntilSettled();
        w.Body.BodyDeg = 90;   // turned away again: the test cast presses Shift
        int from = w.Input.Calls.Count;
        var callsAt = new List<long>();

        w.Session.TestCast(0.25, 0.5);
        for (int i = 0; i < 2000 && !w.Input.Calls.Skip(from).Contains("LeftDown"); i++)
        {
            w.T += w.Session.Step(w.T);
            while (callsAt.Count < w.Input.Calls.Count - from) callsAt.Add(w.T);
        }

        var calls = w.Input.Calls.Skip(from).ToList();
        int lastShift = calls.LastIndexOf($"TapKey{FacingAligner.ShiftKey}");
        int aim = calls.IndexOf($"MoveCursor{Client.X + 200},{Client.Y + 300}");
        int click = calls.IndexOf("LeftDown");
        Assert.InRange(aim, lastShift + 1, click - 1);
        Assert.True(callsAt[click] - callsAt[aim] >= GpoFishingMacro.AimSettleMs, "clicked before Roblox saw the cursor move");
    }

    [Fact]
    public void TestCast_ShiftLockStillOn_PressesShiftAgainBeforeTheClick()
    {
        var w = new World();
        w.Session.Begin(w.Spot, 0);
        w.RunUntilSettled();                       // two presses while getting ready
        w.Body.BodyDeg = 90;
        w.Body.LostPress = 4;                      // the test cast's lock-off press does not register
        w.Body.ModelCursor(Client.X + Client.W / 2, Client.Y + Client.H / 2);
        int from = w.Input.Calls.Count;

        w.Session.TestCast(0.25, 0.2);
        for (int i = 0; i < 2000 && !w.Input.Calls.Skip(from).Contains("LeftDown"); i++) w.T += w.Session.Step(w.T);

        Assert.Contains("LeftDown", w.Input.Calls.Skip(from));
        Assert.False(w.Body.Locked, "test cast with shift lock on: the click lands at screen centre");
        Assert.Equal(5, w.Input.Calls.Count(c => c == $"TapKey{FacingAligner.ShiftKey}"));
        Assert.Contains("MoveRelative1,0", w.Input.Calls.Skip(from));
    }
}
