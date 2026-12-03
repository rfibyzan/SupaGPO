using System.Numerics;
using SupaGPO.Core.Navigation;

namespace SupaGPO.Core.Tests;

/// <summary>
/// An independent walk simulator (the probe that found the Fishing Hub building in the way, 2026-12-03), used as
/// the oracle for planned paths. Walks straight segments in 0.5-stud steps: the feet follow the highest solid
/// point at most 2.5 studs above them; the body (centre ± 0.8 at feet + 2.75 … feet + 5) must be free.
/// </summary>
public static class WalkCheck
{
    /// <summary>Paths of the parts that block the walk; empty when it is clear.</summary>
    public static IReadOnlyList<string> Blocks(IReadOnlyList<WorldBox> world, Vector3 from, IEnumerable<Vector3> waypoints)
    {
        var blocks = new List<string>();
        float feet = from.Y - 3f;
        var cur = from;
        foreach (var w in waypoints)
        {
            var d = new Vector2(w.X - cur.X, w.Z - cur.Z);
            float len = d.Length();
            if (len < 1e-3f) continue;
            d /= len;
            for (float t = 0.5f; t <= len; t += 0.5f)
            {
                float x = cur.X + d.X * t, z = cur.Z + d.Y * t;
                for (float h = feet + 2.5f; h >= feet - 12; h -= 0.25f)
                    if (Solid(world, x, h, z) is not null) { feet = h + 0.25f; break; }
                foreach (var (ox, oz) in new[] { (0f, 0f), (0.8f, 0f), (-0.8f, 0f), (0f, 0.8f), (0f, -0.8f) })
                    for (float h = feet + 2.75f; h <= feet + 5f; h += 0.5f)
                        if (Solid(world, x + ox, h, z + oz) is { } hit && !blocks.Contains(hit)) blocks.Add(hit);
            }
            cur = w;
        }
        return blocks;
    }

    private static string? Solid(IReadOnlyList<WorldBox> world, float x, float y, float z)
    {
        foreach (var b in world)
            if (b.VerticalSpan(x, z, out float lo, out float hi) && y >= lo && y <= hi) return b.Path;
        return null;
    }
}
