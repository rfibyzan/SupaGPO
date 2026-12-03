using SupaGPO.Core.Input;
using SupaGPO.Core.Visual;

namespace SupaGPO.Core.Fishing;

/// <summary>
/// Aiming a cast after shift lock. Shift lock holds the cursor at the client centre, and Roblox only sees a cursor
/// move that comes from real mouse input, so a click right after SetCursorPos can land at the centre.
/// </summary>
public static class CastAim
{
    public const int SettleMs = 150;        // after aiming, before the click
    public const int MaxExtraShifts = 2;    // Shift presses to turn a lock off that stayed on
    private const int CentrePx = 3, FarPx = 12;

    /// <summary>Moves the cursor and nudges it one pixel and back so Roblox registers it (as GuiClicker.Hover).</summary>
    public static void Aim(IInput input, int x, int y)
    {
        input.MoveCursor(x, y);
        input.MoveRelative(1, 0);
        input.MoveRelative(-1, 0);
    }

    /// <summary>Aimed at (x, y) but the cursor sits at the client centre: shift lock is still on and holds it there.</summary>
    public static bool LockedAtCentre((int X, int Y)? cursor, int x, int y, PixelRect client)
    {
        if (cursor is not var (cx, cy)) return false;
        int mx = client.X + client.W / 2, my = client.Y + client.H / 2;
        bool atCentre = Math.Abs(cx - mx) <= CentrePx && Math.Abs(cy - my) <= CentrePx;
        bool aimedAway = Math.Abs(x - mx) > FarPx || Math.Abs(y - my) > FarPx;
        return atCentre && aimedAway;
    }
}
