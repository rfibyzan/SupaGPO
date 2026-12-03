using System.Numerics;

namespace SupaGPO.Core.Navigation;

/// <summary>
/// A collidable part as an oriented box. <paramref name="Rotation"/> is row-major 3×3 as
/// <c>Primitive.Rotation</c> stores it: its columns are the box's local axes in world space.
/// </summary>
public sealed record WorldBox(string Path, Vector3 Center, Vector3 HalfSize, float[] Rotation)
{
    private static readonly float[] Identity = [1, 0, 0, 0, 1, 0, 0, 0, 1];

    public static WorldBox Axis(string path, Vector3 min, Vector3 max) =>
        new(path, (min + max) / 2, (max - min) / 2, Identity);

    /// <summary>World-space bounds in XZ (Min.Y / Max.Y hold Z).</summary>
    public (Vector2 Min, Vector2 Max) FootprintXZ()
    {
        var r = Rotation;
        float ex = MathF.Abs(r[0]) * HalfSize.X + MathF.Abs(r[1]) * HalfSize.Y + MathF.Abs(r[2]) * HalfSize.Z;
        float ez = MathF.Abs(r[6]) * HalfSize.X + MathF.Abs(r[7]) * HalfSize.Y + MathF.Abs(r[8]) * HalfSize.Z;
        return (new Vector2(Center.X - ex, Center.Z - ez), new Vector2(Center.X + ex, Center.Z + ez));
    }

    /// <summary>Where the vertical line at (<paramref name="x"/>, <paramref name="z"/>) passes through the box.</summary>
    public bool VerticalSpan(float x, float z, out float bottom, out float top)
    {
        bottom = top = 0;
        var (min, max) = FootprintXZ();
        if (x < min.X || x > max.X || z < min.Y || z > max.Y) return false;

        // Line p(t) = (x, t, z). In local axis j: local_j(t) = o_j + d_j * t, with o = Rᵀ(p(0) - C), d = Rᵀ(0,1,0).
        float dx = x - Center.X, dy = -Center.Y, dz = z - Center.Z;
        float lo = float.NegativeInfinity, hi = float.PositiveInfinity;
        for (int j = 0; j < 3; j++)
        {
            float o = Rotation[j] * dx + Rotation[3 + j] * dy + Rotation[6 + j] * dz;
            float d = Rotation[3 + j];
            float h = j == 0 ? HalfSize.X : j == 1 ? HalfSize.Y : HalfSize.Z;
            if (MathF.Abs(d) < 1e-6f)
            {
                if (MathF.Abs(o) > h) return false;
                continue;
            }
            float t1 = (-h - o) / d, t2 = (h - o) / d;
            if (t1 > t2) (t1, t2) = (t2, t1);
            lo = MathF.Max(lo, t1);
            hi = MathF.Min(hi, t2);
            if (lo > hi) return false;
        }
        bottom = lo;
        top = hi;
        return true;
    }
}
