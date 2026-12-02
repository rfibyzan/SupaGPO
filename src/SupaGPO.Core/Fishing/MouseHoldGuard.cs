namespace SupaGPO.Core.Fishing;

public enum HoldAction { None, Press, Release }

/// <summary>
/// Sits between the reel controller and the mouse button during the minigame.
/// <list type="bullet">
/// <item>Presses and releases are at least <see cref="MinEdgeMs"/> apart: the controller can flip every 8–15 ms,
/// faster than a Roblox frame, and a press and release within one frame can be lost (live 2026-12-03).</item>
/// <item>A press the game did not get is sent again: held for <see cref="StuckAfterMs"/> while the bar moves
/// faster downwards than when it was pressed (or sits on the floor), the button is released so the next step presses
/// it afresh. A release the game did not get (bar speeding upwards, or pinned at the top) is sent again.</item>
/// </list>
/// Bar positions are the flipped metrics (1 = top); the bar centre runs from size/2 to 1 − size/2.
/// </summary>
public sealed class MouseHoldGuard
{
    public const long MinEdgeMs = 34, StuckAfterMs = 300, StuckWindowMs = 100;
    private const double EdgeEps = 0.005, SpeedEps = 0.005;

    private long _lastEdgeAt = long.MinValue / 2, _stateSince;
    private bool _seenDown;
    private readonly List<(long T, double Bar)> _history = new();

    public void Reset()
    {
        _lastEdgeAt = long.MinValue / 2;
        _stateSince = 0;
        _seenDown = false;
        _history.Clear();
    }

    /// <param name="want">What the controller asks for.</param>
    /// <param name="isDown">What was last sent to the mouse.</param>
    public HoldAction Step(long now, bool want, bool isDown, double bar, double size)
    {
        if (isDown != _seenDown || _history.Count == 0) { _seenDown = isDown; _stateSince = now; }
        _history.Add((now, bar));
        _history.RemoveAll(h => now - h.T > 2000);

        if (now - _lastEdgeAt < MinEdgeMs) return HoldAction.None;
        if (want != isDown) return Edge(now, want);
        if (now - _stateSince < StuckAfterMs || Velocity(now) is not double vNow)
            return HoldAction.None;
        double vThen = Velocity(_stateSince) ?? 0;   // the bar starts each minigame at rest

        // The bar has momentum (live: still rising ~375 ms after a release), so its direction says little. What a
        // press or release changes is the velocity: a lost press keeps the bar speeding downwards, a lost release
        // keeps it speeding upwards. Against a wall it cannot move at all: held on the floor or released at the top.
        double floor = size / 2, top = 1 - size / 2;
        bool atTop = bar >= top - EdgeEps, atFloor = bar <= floor + EdgeEps;
        bool stuck = isDown
            ? !atTop && (atFloor || vNow < vThen - SpeedEps)
            : !atFloor && (atTop || vNow > vThen + SpeedEps);
        return stuck ? Edge(now, false) : HoldAction.None;
    }

    /// <summary>Bar movement over the <see cref="StuckWindowMs"/> up to <paramref name="t"/>.</summary>
    private double? Velocity(long t) =>
        BarAt(t) is double b && BarAt(t - StuckWindowMs) is double a ? b - a : null;

    private HoldAction Edge(long now, bool down)
    {
        _lastEdgeAt = now;
        _stateSince = now;
        _seenDown = down;
        return down ? HoldAction.Press : HoldAction.Release;
    }

    private double? BarAt(long t)
    {
        double? v = null;
        foreach (var (ht, b) in _history)
        {
            if (ht > t) break;
            v = b;
        }
        return v;
    }
}
