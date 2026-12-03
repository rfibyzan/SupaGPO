using SupaGPO.Core.Input;

namespace SupaGPO.Core.Fishing;

public enum FacingState { Aligned, Working, Failed }

/// <summary>
/// Turns the character to the camera before a cast. After a walk it keeps facing the way the last key moved it, so
/// the line misses the pond. Shift lock on turns it to the camera and it keeps that facing when the lock goes off;
/// the facing read from memory confirms it. Call <see cref="Step"/> again after <see cref="WaitMs"/> while Working.
/// </summary>
public sealed class FacingAligner(IInput input, Func<(double X, double Z)?> characterLook,
    Func<(double X, double Z)?> cameraLook)
{
    public const double ToleranceDeg = 20;
    public const ushort ShiftKey = 0xA0;   // VK_LSHIFT: Roblox's shift lock switch
    public const int SettleMs = 250;
    public const int MaxTries = 2;

    private enum Phase { Check, ShiftOff, Done }

    private Phase _phase;
    private FacingState _result;
    private int _tries;
    private long _nextAt;

    public string Status { get; private set; } = "";
    public int WaitMs { get; private set; } = SettleMs;

    /// <summary>Shift was pressed since <see cref="Reset"/>: shift lock has parked the cursor at screen centre.</summary>
    public bool PressedShift { get; private set; }

    public void Reset()
    {
        _phase = Phase.Check;
        _tries = 0;
        _nextAt = 0;
        Status = "";
        PressedShift = false;
    }

    /// <summary>Stops mid-turn: if shift lock was left on, turns it off (a locked cursor sits at screen centre).</summary>
    public void Abort()
    {
        if (_phase == Phase.ShiftOff) input.TapKey(ShiftKey);
        Reset();
    }

    public FacingState Step(long now)
    {
        if (_phase == Phase.Done) return _result;
        if (now < _nextAt) return FacingState.Working;
        if (_phase == Phase.ShiftOff)
        {
            input.TapKey(ShiftKey);   // lock off: the character keeps the camera's facing
            return Wait(now, Phase.Check);
        }

        if (characterLook() is not { } body || cameraLook() is not { } cam)
            return Finish(FacingState.Failed, "Cannot read the character's facing");
        if (AngleDeg(body, cam) <= ToleranceDeg) return Finish(FacingState.Aligned, "");
        if (_tries >= MaxTries)
            return Finish(FacingState.Failed, "Character is not facing the water. Turn on Shift Lock Switch in Roblox settings.");
        _tries++;
        input.TapKey(ShiftKey);       // lock on: the character turns to the camera
        PressedShift = true;
        Status = "Facing the water";
        return Wait(now, Phase.ShiftOff);
    }

    /// <summary>Angle in degrees (0..180) between two horizontal directions, whatever their yaw convention.</summary>
    public static double AngleDeg((double X, double Z) a, (double X, double Z) b)
    {
        double cross = a.X * b.Z - a.Z * b.X, dot = a.X * b.X + a.Z * b.Z;
        return Math.Abs(Math.Atan2(cross, dot)) * 180 / Math.PI;
    }

    private FacingState Wait(long now, Phase next)
    {
        _phase = next;
        _nextAt = now + SettleMs;
        WaitMs = SettleMs;
        return FacingState.Working;
    }

    private FacingState Finish(FacingState result, string status)
    {
        _phase = Phase.Done;
        _result = result;
        Status = status;
        return result;
    }
}
