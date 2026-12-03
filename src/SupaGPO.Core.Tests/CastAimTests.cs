using SupaGPO.Core.Fishing;
using SupaGPO.Core.Visual;

namespace SupaGPO.Core.Tests;

public class CastAimTests
{
    private static readonly PixelRect Client = new(100, 50, 800, 600);   // centre (500, 350)

    [Theory]
    [InlineData(500, 350, 300, 100, true)]    // aimed far away, cursor pulled back to centre: shift lock is on
    [InlineData(501, 348, 300, 100, true)]    // a pixel or two off centre still counts
    [InlineData(300, 100, 300, 100, false)]   // cursor where it was aimed
    [InlineData(500, 350, 505, 352, false)]   // aimed at the centre itself: cannot tell
    [InlineData(420, 330, 300, 100, false)]   // somewhere else (the player moved the mouse): not the lock
    public void LockedAtCentre(int cx, int cy, int x, int y, bool locked)
    {
        Assert.Equal(locked, CastAim.LockedAtCentre((cx, cy), x, y, Client));
    }

    [Fact]
    public void UnknownCursor_IsNotLocked()
    {
        Assert.False(CastAim.LockedAtCentre(null, 300, 100, Client));
    }
}
