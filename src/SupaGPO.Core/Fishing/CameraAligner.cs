using SupaGPO.Core.Input;

namespace SupaGPO.Core.Fishing;

/// <summary>Camera pose read from memory: yaw/pitch of Camera.LookVector (radians) and distance to the character (studs).</summary>
public readonly record struct CameraPose(double Yaw, double Pitch, double Distance)
{
    /// <summary>Yaw = atan2(X, Z) of the look vector; pitch = asin(Y).</summary>
    public static CameraPose FromLook(double lookX, double lookY, double lookZ, double distance) =>
        new(Math.Atan2(lookX, lookZ), Math.Asin(Math.Clamp(lookY, -1, 1)), distance);
}

/// <summary>The saved fishing camera. Pitch and distance are null for spots saved before they were recorded.</summary>
public sealed record CameraTarget(double Yaw, double? Pitch, double? Distance);

public enum CameraAlignState { Aligned, Working, Failed }

/// <summary>The mouse actions that turn and zoom the Roblox camera.</summary>
public interface ICameraMouse
{
    /// <summary>Right-drag by (dx, dy) pixels starting at the screen point (x, y).</summary>
    void Drag(int x, int y, int dx, int dy);

    /// <summary>Mouse wheel at the screen point (x, y): positive notches zoom in.</summary>
    void Wheel(int x, int y, int notches);
}

/// <summary>
/// Roblox turns the camera while the right button is held and reads relative mouse moves; the wheel
/// zooms only over the 3D view, so both start on the cast cursor (open water, no GUI).
/// </summary>
public sealed class InputCameraMouse(IInput input, Action<int>? sleep = null) : ICameraMouse
{
    private readonly Action<int> _sleep = sleep ?? Thread.Sleep;
    private const int Chunk = 80;

    public void Drag(int x, int y, int dx, int dy)
    {
        input.MoveCursor(x, y);
        _sleep(15);
        input.RightDown();
        _sleep(40);
        // Small steps: Roblox reads the delta per frame and one huge jump can be dropped.
        int steps = Math.Max(1, (Math.Max(Math.Abs(dx), Math.Abs(dy)) + Chunk - 1) / Chunk);
        int sentX = 0, sentY = 0;
        for (int i = 1; i <= steps; i++)
        {
            int nx = dx * i / steps, ny = dy * i / steps;
            input.MoveRelative(nx - sentX, ny - sentY);
            sentX = nx;
            sentY = ny;
            _sleep(8);
        }
        _sleep(40);
        input.RightUp();
    }

    public void Wheel(int x, int y, int notches)
    {
        input.MoveCursor(x, y);
        input.MoveRelative(1, 0);
        _sleep(12);
        input.MoveRelative(-1, 0);
        _sleep(20);
        for (int i = 0; i < Math.Abs(notches); i++)
        {
            input.Wheel(Math.Sign(notches) * 120);
            _sleep(30);
        }
    }
}

/// <summary>
/// Port of the original RestoreFishingCamera ("Camera did not respond to mouse alignment", "Saved
/// fishing camera could not be aligned accurately"). Closed loop, one action per <see cref="Step"/>:
/// read the camera, right-drag toward the saved yaw/pitch, read again. The pixels-per-radian gain is
/// learned from the first moves, so any Roblox mouse sensitivity works. Then the wheel matches the
/// saved zoom distance. Call <see cref="Step"/> again after <see cref="SettleMs"/> while it returns Working.
/// </summary>
public sealed class CameraAligner(ICameraMouse mouse, Func<CameraPose?> read)
{
    public const double AngleTolerance = 1.0 * Math.PI / 180;
    public const int SettleMs = 90;
    public const int MaxDrags = 20;
    public const int MaxWheelNotches = 40;
    public const int ProbeYawPx = 60, ProbePitchPx = 40;
    public const int MaxDragPx = 900;
    private const int NoResponseLimit = 3;
    private const double MinGain = 1e-5; // rad/px: smaller = the camera did not move

    private double? _yawGain, _pitchGain; // rad per pixel, signed; kept between runs (sensitivity is fixed)
    private (int Dx, int Dy, CameraPose Before)? _pending;
    private int _drags, _noResponse, _notches, _zoomStalls;
    private int _lastZoomDir;
    private double? _lastDistance;

    public string Status { get; private set; } = "";

    /// <summary>Distance tolerance: zoom moves in notches, so a few percent of the saved distance.</summary>
    public static double DistanceTolerance(double target) => Math.Max(0.75, target * 0.06);

    /// <summary>Starts a new alignment (the learned gain is kept).</summary>
    public void Reset()
    {
        _pending = null;
        _drags = _noResponse = _notches = _zoomStalls = _lastZoomDir = 0;
        _lastDistance = null;
    }

    public CameraAlignState Step(CameraTarget target, int cursorX, int cursorY)
    {
        if (read() is not CameraPose pose)
        {
            Status = "Cannot read the camera";
            return Finish(CameraAlignState.Failed);
        }

        if (_pending is { } p)
        {
            _pending = null;
            bool? movedYaw = Learn(p.Dx, Wrap(pose.Yaw - p.Before.Yaw), ref _yawGain);
            bool? movedPitch = Learn(p.Dy, pose.Pitch - p.Before.Pitch, ref _pitchGain);
            bool measured = movedYaw is not null || movedPitch is not null;
            if (measured && movedYaw != true && movedPitch != true && ++_noResponse >= NoResponseLimit)
            {
                _yawGain = _pitchGain = null; // relearn next time (e.g. sensitivity changed)
                Status = "Camera did not respond to mouse alignment";
                return Finish(CameraAlignState.Failed);
            }
        }

        double eYaw = Wrap(target.Yaw - pose.Yaw);
        double ePitch = target.Pitch is double tp ? tp - pose.Pitch : 0;
        bool yawOk = Math.Abs(eYaw) <= AngleTolerance, pitchOk = Math.Abs(ePitch) <= AngleTolerance;
        if (!yawOk || !pitchOk)
        {
            if (_drags >= MaxDrags)
            {
                Status = "Saved fishing camera could not be aligned accurately";
                return Finish(CameraAlignState.Failed);
            }
            int dx = yawOk ? 0 : PixelsFor(eYaw, _yawGain, ProbeYawPx);
            int dy = pitchOk ? 0 : PixelsFor(ePitch, _pitchGain, ProbePitchPx);
            mouse.Drag(cursorX, cursorY, dx, dy);
            _drags++;
            _pending = (dx, dy, pose);
            Status = $"Restoring fishing camera · {Deg(eYaw):0.0}° / {Deg(ePitch):0.0}° off";
            return CameraAlignState.Working;
        }

        if (target.Distance is not double want) return Done();
        double err = pose.Distance - want;
        if (Math.Abs(err) <= DistanceTolerance(want)) return Done();
        int dir = err > 0 ? 1 : -1; // too far → zoom in (wheel up)
        // Overshot by one notch: the closer of the two sides is as good as the notches allow.
        if (_lastZoomDir != 0 && dir != _lastZoomDir) return Done();
        if (_lastDistance is double prev && Math.Abs(prev - pose.Distance) < 0.05)
        {
            // Wheel had no effect: zoom limit, or the camera is pushed in by an obstacle.
            if (++_zoomStalls >= 2) return Done($"Fishing camera restored · zoom stays at {pose.Distance:0.0} studs (saved {want:0.0})");
        }
        else _zoomStalls = 0;
        if (_notches >= MaxWheelNotches) return Done($"Fishing camera restored · zoom {pose.Distance:0.0} studs (saved {want:0.0})");
        mouse.Wheel(cursorX, cursorY, dir);
        _notches++;
        _lastZoomDir = dir;
        _lastDistance = pose.Distance;
        Status = $"Restoring fishing camera · zoom {pose.Distance:0.0} → {want:0.0} studs";
        return CameraAlignState.Working;
    }

    private CameraAlignState Done(string? status = null)
    {
        Status = status ?? "Fishing camera restored";
        return Finish(CameraAlignState.Aligned);
    }

    private CameraAlignState Finish(CameraAlignState state)
    {
        Reset();
        return state;
    }

    /// <summary>
    /// Updates the gain from a move: true = the camera turned, false = it did not, null = the move was
    /// too small to tell.
    /// </summary>
    private static bool? Learn(int px, double delta, ref double? gain)
    {
        if (Math.Abs(px) < 5) return null;
        double g = delta / px;
        if (Math.Abs(g) < MinGain) return false;
        gain = g;
        return true;
    }

    private static int PixelsFor(double error, double? gain, int probe)
    {
        if (gain is not double g) return probe * Math.Sign(error);
        double px = error / g;
        int n = (int)Math.Clamp(Math.Round(px), -MaxDragPx, MaxDragPx);
        return n != 0 ? n : Math.Sign(px);
    }

    private static double Wrap(double a)
    {
        a %= 2 * Math.PI;
        if (a > Math.PI) a -= 2 * Math.PI;
        if (a < -Math.PI) a += 2 * Math.PI;
        return a;
    }

    private static double Deg(double rad) => rad * 180 / Math.PI;
}
