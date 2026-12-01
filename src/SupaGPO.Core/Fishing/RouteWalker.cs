using System.Numerics;
using SupaGPO.Core.Input;

namespace SupaGPO.Core.Fishing;

public enum RouteWalkStatus { Idle, Walking, Arrived, Stuck, NoPosition }

/// <summary>
/// Follows a waypoint list with the camera left untouched, like the original's "fixed-camera WASD":
/// each tick the direction to the next waypoint is projected onto the camera's forward/right axes
/// and the matching W/A/S/D combination (8 directions) is held. No camera turning, no jumping
/// ("Route test stuck … stopped; no camera turning or jumping") — a stall fails the walk instead.
/// </summary>
public sealed class RouteWalker
{
    public const ushort VK_W = 0x57, VK_A = 0x41, VK_S = 0x53, VK_D = 0x44;
    private static readonly ushort[] MoveKeys = [VK_W, VK_A, VK_S, VK_D];
    private const double AxisThreshold = 0.38; // sin(22.5°): 8-way octants

    private readonly IInput _input;
    private readonly Func<Vector3?> _position;
    private readonly Func<(double X, double Z)?> _cameraLook;
    private readonly HashSet<ushort> _held = new();

    private IReadOnlyList<Vector3> _path = Array.Empty<Vector3>();
    private int _index;
    private long _progressSince, _noPositionSince;
    private Vector3 _progressPos;

    public float WaypointRadius { get; set; } = 3.5f;
    public float ArriveRadius { get; set; } = 3.0f;
    public float MinProgressStuds { get; set; } = 1.0f;
    public long StuckMs { get; set; } = 3000;
    public long NoPositionMs { get; set; } = 3000;

    public RouteWalkStatus Status { get; private set; } = RouteWalkStatus.Idle;
    public int WaypointIndex => _index;
    public int WaypointCount => _path.Count;

    public RouteWalker(IInput input, Func<Vector3?> position, Func<(double X, double Z)?> cameraLook)
    {
        _input = input;
        _position = position;
        _cameraLook = cameraLook;
    }

    public void Start(IReadOnlyList<Vector3> path, long now)
    {
        _path = path;
        _index = 0;
        _progressSince = now;
        _noPositionSince = 0;
        _progressPos = _position() ?? default;
        Status = path.Count == 0 ? RouteWalkStatus.Arrived : RouteWalkStatus.Walking;
    }

    public RouteWalkStatus Step(long now)
    {
        if (Status != RouteWalkStatus.Walking) return Status;

        var pos = _position();
        var look = _cameraLook();
        if (pos is null || look is null)
        {
            Release();
            if (_noPositionSince == 0) _noPositionSince = now;
            if (now - _noPositionSince >= NoPositionMs) Status = RouteWalkStatus.NoPosition;
            return Status;
        }
        _noPositionSince = 0;
        var p = pos.Value;

        // Advance past every waypoint already reached (samples can bunch up).
        while (_index < _path.Count - 1 && Horizontal(p, _path[_index]) <= WaypointRadius) _index++;
        var target = _path[_index];
        bool last = _index == _path.Count - 1;
        if (last && Horizontal(p, target) <= ArriveRadius)
        {
            Release();
            Status = RouteWalkStatus.Arrived;
            return Status;
        }

        if (Horizontal(p, _progressPos) >= MinProgressStuds) { _progressPos = p; _progressSince = now; }
        else if (now - _progressSince >= StuckMs)
        {
            Release();
            Status = RouteWalkStatus.Stuck;
            return Status;
        }

        Hold(KeysToward(p, target, look.Value));
        return Status;
    }

    /// <summary>Movement keys that drive from <paramref name="from"/> toward <paramref name="to"/> for a camera looking along <paramref name="look"/>.</summary>
    public static IReadOnlyList<ushort> KeysToward(Vector3 from, Vector3 to, (double X, double Z) look)
    {
        double dx = to.X - from.X, dz = to.Z - from.Z;
        double len = Math.Sqrt(dx * dx + dz * dz);
        if (len < 1e-6) return Array.Empty<ushort>();
        dx /= len; dz /= len;
        double forward = dx * look.X + dz * look.Z;
        double right = dx * -look.Z + dz * look.X; // RightVector = Look × Up = (-lz, lx)
        var keys = new List<ushort>(2);
        if (forward > AxisThreshold) keys.Add(VK_W);
        else if (forward < -AxisThreshold) keys.Add(VK_S);
        if (right > AxisThreshold) keys.Add(VK_D);
        else if (right < -AxisThreshold) keys.Add(VK_A);
        return keys;
    }

    private void Hold(IReadOnlyList<ushort> keys)
    {
        foreach (var k in MoveKeys)
        {
            bool want = keys.Contains(k);
            if (want && _held.Add(k)) _input.KeyDown(k);
            else if (!want && _held.Remove(k)) _input.KeyUp(k);
        }
    }

    public void Release()
    {
        foreach (var k in _held) _input.KeyUp(k);
        _held.Clear();
    }

    public void Cancel()
    {
        Release();
        Status = RouteWalkStatus.Idle;
    }

    private static float Horizontal(Vector3 a, Vector3 b) => GpoPathPlanner.HorizontalDistance(a, b);
}
