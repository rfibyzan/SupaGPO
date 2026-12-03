namespace SupaGPO.Core.Overlay;

/// <summary>Where the overlay sits on the screen: the nine zones of a 3 × 3 grid, row by row.</summary>
public enum OverlayAnchor
{
    TopLeft, TopCenter, TopRight,
    MiddleLeft, Center, MiddleRight,
    BottomLeft, BottomCenter, BottomRight,
}

/// <summary>A screen rectangle in pixels (a monitor's working area).</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height);

/// <summary>
/// The overlay's saved position: an anchor zone plus an offset per axis. On a left/top axis the offset is the distance
/// from that edge, on a center axis a signed shift from centered, on a right/bottom axis the distance from that edge.
/// Kept relative to the anchor so the overlay stays in the same corner on another monitor or resolution.
/// </summary>
public sealed record OverlayPlacement(OverlayAnchor Anchor, int OffsetX, int OffsetY)
{
    public const int EdgeMargin = 24;

    /// <summary>Bottom center, 24 px from the edge.</summary>
    public static OverlayPlacement Default { get; } = For(OverlayAnchor.BottomCenter);

    /// <summary>The anchor with its standard offsets: 24 px on edge axes, 0 on center axes.</summary>
    public static OverlayPlacement For(OverlayAnchor anchor) =>
        new(anchor, Column(anchor) == 1 ? 0 : EdgeMargin, Row(anchor) == 1 ? 0 : EdgeMargin);

    /// <summary>Top-left corner of an overlay of this size in <paramref name="area"/>, kept inside the area.</summary>
    public (int X, int Y) TopLeft(PixelRect area, int width, int height) =>
        (area.X + Clamp(Place(Column(Anchor), area.Width, width, OffsetX), area.Width - width),
         area.Y + Clamp(Place(Row(Anchor), area.Height, height, OffsetY), area.Height - height));

    /// <summary>
    /// The placement for an overlay dropped at <paramref name="left"/>, <paramref name="top"/>: the zone holding its
    /// center, with the offsets that put it back exactly there.
    /// </summary>
    public static OverlayPlacement Snap(PixelRect area, int width, int height, int left, int top)
    {
        int x = Clamp(left - area.X, area.Width - width), y = Clamp(top - area.Y, area.Height - height);
        int col = Zone(x + width / 2, area.Width), row = Zone(y + height / 2, area.Height);
        return new((OverlayAnchor)(row * 3 + col),
            Offset(col, area.Width, width, x), Offset(row, area.Height, height, y));
    }

    private static int Column(OverlayAnchor a) => (int)a % 3;
    private static int Row(OverlayAnchor a) => (int)a / 3;

    private static int Place(int zone, int span, int size, int offset) => zone switch
    {
        0 => offset,
        1 => (span - size) / 2 + offset,
        _ => span - size - offset,
    };

    private static int Offset(int zone, int span, int size, int pos) => zone switch
    {
        0 => pos,
        1 => pos - (span - size) / 2,
        _ => span - size - pos,
    };

    private static int Zone(int center, int span) => span <= 0 ? 0 : Math.Clamp(center * 3 / span, 0, 2);

    private static int Clamp(int pos, int max) => Math.Clamp(pos, 0, Math.Max(0, max));
}
