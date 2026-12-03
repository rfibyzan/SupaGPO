using System.Numerics;
using SupaGPO.Core.Roblox;

namespace SupaGPO.Core.Navigation;

/// <summary>
/// Reads Workspace's collidable parts as <see cref="WorldBox"/>es for <see cref="NavPathfinder"/>. Characters, the
/// camera, terrain and short-lived effects are skipped. One memory read per part (rotation through size).
/// Layout verified live 2026-12-03: Primitive.Rotation 176, Position 212, Flags 446 (CanCollide bit 8), Size 452.
/// </summary>
public sealed class WorldGeometryReader(RobloxInstances inst, Func<long> workspace)
{
    public const int MaxInstances = 600_000;
    private const float MaxHalf = 2048f;

    private static readonly HashSet<string> Skipped = ["Camera", "PlayerCharacters", "Terrain", "Effects", "Projectiles", "Ragdolls"];
    private static readonly HashSet<string> PartClasses = ["Part", "MeshPart", "UnionOperation", "WedgePart",
        "CornerWedgePart", "TrussPart", "SpawnLocation", "Seat", "VehicleSeat", "PartOperation", "IntersectOperation",
        "NegateOperation"];

    /// <summary>
    /// Collidable parts whose XZ footprint overlaps [<paramref name="min"/>, <paramref name="max"/>] (X, Z), with
    /// paths relative to Workspace. Parts under <paramref name="excludePathPrefix"/> (a model path) are left out.
    /// Empty when the offsets are missing.
    /// </summary>
    public IReadOnlyList<WorldBox> Read(Vector2 min, Vector2 max, string? excludePathPrefix = null)
    {
        var result = new List<WorldBox>();
        var off = inst.Memory.Offsets;
        if (!off.TryResolve("BasePart.Primitive", out long primOff) || !off.TryResolve("Primitive.Rotation", out long rotOff)
            || !off.TryResolve("Primitive.Position", out long posOff) || !off.TryResolve("Primitive.Size", out long sizeOff)
            || !off.TryResolve("Primitive.Flags", out long flagsOff) || !off.TryResolve("PrimitiveFlags.CanCollide", out long collideBit))
            return result;
        long first = Math.Min(Math.Min(rotOff, posOff), Math.Min(sizeOff, flagsOff));
        int length = (int)(Math.Max(Math.Max(rotOff + 36, posOff + 12), Math.Max(sizeOff + 12, flagsOff + 1)) - first);

        long ws = workspace();
        var stack = new Stack<(long Node, string Path)>();
        foreach (long c in inst.GetChildren(ws))
        {
            string name = inst.GetName(c);
            if (!Skipped.Contains(name)) stack.Push((c, name));
        }
        int visited = 0;
        while (stack.Count > 0 && visited++ < MaxInstances)
        {
            var (node, path) = stack.Pop();
            if (excludePathPrefix is not null
                && (path == excludePathPrefix || path.StartsWith(excludePathPrefix + "/", StringComparison.Ordinal))) continue;

            if (PartClasses.Contains(inst.GetClassName(node))
                && inst.Memory.TryReadPointer(node + primOff, out long prim) && RobloxInstances.IsValid(prim)
                && inst.Memory.TryReadBytes(prim + first, length, out var b)
                && (b[flagsOff - first] & collideBit) != 0
                && ToBox(b, path) is { } box)
            {
                var (bmin, bmax) = box.FootprintXZ();
                if (bmax.X >= min.X && bmin.X <= max.X && bmax.Y >= min.Y && bmin.Y <= max.Y) result.Add(box);
            }
            foreach (long c in inst.GetChildren(node)) stack.Push((c, path + "/" + inst.GetName(c)));
        }
        return result;

        WorldBox? ToBox(byte[] b, string path)
        {
            float F(long at) => BitConverter.ToSingle(b, (int)(at - first));
            var center = new Vector3(F(posOff), F(posOff + 4), F(posOff + 8));
            var half = new Vector3(F(sizeOff), F(sizeOff + 4), F(sizeOff + 8)) / 2;
            var rotation = new float[9];
            for (int i = 0; i < 9; i++) rotation[i] = F(rotOff + i * 4);
            bool sane = float.IsFinite(center.X) && float.IsFinite(center.Y) && float.IsFinite(center.Z)
                && half.X is > 0 and < MaxHalf && half.Y is > 0 and < MaxHalf && half.Z is > 0 and < MaxHalf
                && rotation.All(float.IsFinite);
            return sane ? new WorldBox(path, center, half, rotation) : null;
        }
    }
}

/// <summary>Finds Blacksmith Sen: Workspace/NPCs/Blacksmith Sen (verified live 2026-12-03).</summary>
public sealed class SenLocator(RobloxInstances inst, Func<long> workspace)
{
    public const string ModelPath = "NPCs/Blacksmith Sen";

    /// <summary>Sen's HumanoidRootPart position; null when he is not in Workspace.</summary>
    public Vector3? Find()
    {
        long sen = inst.FindChild(inst.FindChild(workspace(), "NPCs"), "Blacksmith Sen");
        if (sen == 0) return null;
        long hrp = inst.FindChild(sen, "HumanoidRootPart");
        if (hrp == 0 || !inst.TryGetPartPosition(hrp, out var p)) return null;
        return new Vector3(p.X, p.Y, p.Z);
    }
}
