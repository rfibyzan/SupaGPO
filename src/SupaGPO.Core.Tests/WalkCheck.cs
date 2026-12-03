using System.Numerics;
using SupaGPO.Core.Navigation;

namespace SupaGPO.Core.Tests;

/// <summary>
/// An independent walk simulator (the probe that found the Fishing Hub building in the way, 2026-12-03), used as
/// the oracle for planned paths. Walks straight segments in 0.5-stud steps: the feet follow the highest solid
/// point at most 2.5 studs above them; the body (a circle of radius 0.8 at feet + 2.75 … feet + 5) must be free.
/// Also reports steps with no ground below and waypoints whose height is not the floor actually walked on.
/// </summary>
public static class WalkCheck
{
    private static readonly (float X, float Z)[] Body =
        [(0, 0), (0.8f, 0), (-0.8f, 0), (0, 0.8f), (0, -0.8f), (0.566f, 0.566f), (0.566f, -0.566f), (-0.566f, 0.566f), (-0.566f, -0.566f)];

    /// <summary>What is wrong with the walk: blocking part paths, "no ground …", "floor …"; empty when it is clear.</summary>
    public static IReadOnlyList<string> Blocks(IReadOnlyList<WorldBox> world, Vector3 from, IEnumerable<Vector3> waypoints)
    {
        var blocks = new List<string>();
        void Add(string s) { if (!blocks.Contains(s)) blocks.Add(s); }
        float feet = from.Y - 3f;
        float? hrpOffset = null;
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
                bool ground = false;
                for (float h = feet + 2.5f; h >= feet - 12; h -= 0.25f)
                    if (Solid(world, x, h, z) is not null) { feet = h + 0.25f; ground = true; break; }
                if (!ground) Add($"no ground at ({x:0.0},{z:0.0})");
                hrpOffset ??= from.Y - feet;
                foreach (var (ox, oz) in Body)
                    for (float h = feet + 2.75f; h <= feet + 5f; h += 0.5f)
                        if (Solid(world, x + ox, h, z + oz) is { } hit) Add(hit);
            }
            if (hrpOffset is { } off && MathF.Abs(feet + off - w.Y) > 2)
                Add($"floor at ({w.X:0.0},{w.Z:0.0}): walked {feet + off:0.0}, planned {w.Y:0.0}");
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
