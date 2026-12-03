using System.Numerics;
using SupaGPO.Core.Input;
using SupaGPO.Core.Settings;
using SupaGPO.Core.Visual;

namespace SupaGPO.Core.Fishing;

public enum SpotEditState
{
    Idle, Walking, Camera, Facing, Adjust, TestCamera, TestFacing, TestAim, TestCast, TestWatch, TestReelIn, TestPutAway,
    Failed, Cancelled
}

/// <summary>
/// The Edit fishing spot session: walk back to the saved spot, restore its camera, face the water, then wait while
/// the player moves the click point (<see cref="SpotEditState.Adjust"/>). A test cast casts at that point, watches
/// the line, and takes it back without playing a minigame. Call <see cref="Step"/> again after the returned ms.
/// </summary>
public sealed class SpotEditSession(IInput input, RouteWalker walker, Func<Vector3?> position,
    Func<RecordedFishingRoute?> route, CameraAligner camera, FacingAligner facing, Func<PixelRect?> client,
    Func<FishingUiReading?> fishingUi, Func<FishingSettings> settings, Action? refresh = null)
{
    public const int WatchMs = 2000;         // time to see where the line lands
    public const int PutAwayGapMs = 400;     // between the two rod slot presses
    public const int ClickMs = 60;           // the reel-in click
    public const int SettleMs = 600;         // line back before the circle shows again

    private FishingSetup? _setup;
    private double _u, _v;
    private long _castAt;
    private bool _secondHalf;
    private bool _reaim;
    private int _aimShifts;

    public SpotEditState State { get; private set; }
    public string Status { get; private set; } = "";
    public string? Error { get; private set; }

    public bool Begin(FishingSetup setup, long now)
    {
        _setup = setup;
        (_u, _v) = (setup.CursorU, setup.CursorV);
        Error = null;
        refresh?.Invoke();
        if (position() is not { } from) return Fail("Cannot read character position");
        var spot = new Vector3((float)setup.X, (float)setup.Y, (float)setup.Z);
        var (path, error) = FishingSpotApproach.Plan(from, spot, route());
        if (error is not null) return Fail(error);
        if (path!.Count == 0) EnterCamera(SpotEditState.Camera);
        else
        {
            walker.Start(path, now);
            Enter(SpotEditState.Walking, "Walking to the fishing spot");
        }
        return true;
    }

    /// <summary>Casts at (u, v) of the Roblox client area; only while the player adjusts the point.</summary>
    public bool TestCast(double u, double v)
    {
        if (State != SpotEditState.Adjust) return false;
        (_u, _v) = (u, v);
        EnterCamera(SpotEditState.TestCamera);
        return true;
    }

    public void Cancel()
    {
        walker.Cancel();
        facing.Abort();
        input.ReleaseAllButtons();
        Enter(SpotEditState.Cancelled, "");
    }

    public int Step(long now)
    {
        switch (State)
        {
            case SpotEditState.Walking:
                return StepWalk(now);

            case SpotEditState.Camera or SpotEditState.TestCamera:
                if (Cursor() is not var (x, y)) return FailStep("Roblox window not found");
                switch (camera.Step(_setup!.CameraTarget(), x, y))
                {
                    case CameraAlignState.Working:
                        return CameraAligner.SettleMs;
                    case CameraAlignState.Failed:
                        return FailStep($"Could not turn the camera: {camera.Status}");
                }
                facing.Reset();
                Enter(State == SpotEditState.Camera ? SpotEditState.Facing : SpotEditState.TestFacing, "Facing the water");
                return 10;

            case SpotEditState.Facing or SpotEditState.TestFacing:
                var faced = facing.Step(now);
                if (faced == FacingState.Working) return facing.WaitMs;
                if (State == SpotEditState.Facing)
                {
                    // A facing failure does not stop the session: the message tells the player what to change.
                    Enter(SpotEditState.Adjust, faced == FacingState.Failed ? facing.Status : "At your spot · camera and facing restored");
                    return 10;
                }
                if (Cursor() is not var (cx, cy)) return FailStep("Roblox window not found");
                _aimShifts = 0;
                Enter(SpotEditState.TestAim, "Casting");
                if (!facing.PressedShift)
                {
                    input.MoveCursor(cx, cy);
                    return 0;
                }
                // Shift lock parked the cursor at screen centre: aim so Roblox sees the move, then wait.
                CastAim.Aim(input, cx, cy);
                return CastAim.SettleMs;

            case SpotEditState.TestAim:
                if (Cursor() is not var (ax, ay) || client() is not { } area) return FailStep("Roblox window not found");
                if (_reaim)
                {
                    _reaim = false;
                    CastAim.Aim(input, ax, ay);
                    return CastAim.SettleMs;
                }
                if (facing.PressedShift && _aimShifts < CastAim.MaxExtraShifts
                    && CastAim.LockedAtCentre(input.GetCursorPosition(), ax, ay, area))
                {
                    // Shift lock stayed on (a Shift press was lost): turn it off, then aim again.
                    _aimShifts++;
                    input.TapKey(FacingAligner.ShiftKey);
                    _reaim = true;
                    return FacingAligner.SettleMs;
                }
                input.LeftDown();
                Enter(SpotEditState.TestCast, "Casting");
                return Math.Max(10, settings().CastClickMs);

            case SpotEditState.TestCast:
                input.LeftUp();
                _castAt = now;
                Enter(SpotEditState.TestWatch, "Watching the line");
                return 100;

            case SpotEditState.TestWatch:
                if (fishingUi()?.Active == true)
                {
                    // A fish bit: the rod slot takes the line back at once, so no minigame starts.
                    input.TapKey(RodKey());
                    _secondHalf = false;
                    Enter(SpotEditState.TestPutAway, "Putting the rod away");
                    return PutAwayGapMs;
                }
                if (now - _castAt < WatchMs) return 100;
                input.LeftDown();
                _secondHalf = false;
                Enter(SpotEditState.TestReelIn, "Reeling in");
                return ClickMs;

            case SpotEditState.TestReelIn or SpotEditState.TestPutAway:
                if (_secondHalf)
                {
                    Enter(SpotEditState.Adjust, "At your spot · camera and facing restored");
                    return 10;
                }
                if (State == SpotEditState.TestReelIn) input.LeftUp();
                else input.TapKey(RodKey());
                _secondHalf = true;
                return SettleMs;

            default:
                return 100;
        }
    }

    private int StepWalk(long now)
    {
        refresh?.Invoke();
        switch (walker.Step(now))
        {
            case RouteWalkStatus.Walking:
                return 30;
            case RouteWalkStatus.Arrived:
                walker.Release();
                EnterCamera(SpotEditState.Camera);
                return 10;
            case RouteWalkStatus.NoPosition:
                walker.Cancel();
                return FailStep("Cannot read character position");
            default:
                walker.Cancel();
                return FailStep("Could not walk to the fishing spot");
        }
    }

    private (int X, int Y)? Cursor() =>
        client() is { W: > 0, H: > 0 } c ? (c.X + (int)Math.Round(_u * c.W), c.Y + (int)Math.Round(_v * c.H)) : null;

    private ushort RodKey() => (ushort)(0x30 + Math.Clamp(settings().RodSlot, 1, 9));

    private void EnterCamera(SpotEditState state)
    {
        camera.Reset();
        Enter(state, "Turning the camera");
    }

    private void Enter(SpotEditState state, string status)
    {
        State = state;
        Status = status;
    }

    private bool Fail(string error)
    {
        input.ReleaseAllButtons();
        Error = error;
        Enter(SpotEditState.Failed, error);
        return false;
    }

    private int FailStep(string error)
    {
        Fail(error);
        return 100;
    }
}
