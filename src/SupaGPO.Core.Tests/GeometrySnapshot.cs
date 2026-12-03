using System.Numerics;
using System.Text.Json;
using SupaGPO.Core.Navigation;

namespace SupaGPO.Core.Tests;

/// <summary>
/// The Fishing Hub's collidable parts read live on 2026-12-03
/// (docs/superpowers/specs/sen-pathfinding/fishing-hub-geometry.json), plus Blacksmith Sen and the saved spot.
/// Sen's own body is left out, as the live reader leaves out the target model.
/// </summary>
public static class GeometrySnapshot
{
    private static readonly Lazy<(IReadOnlyList<WorldBox>, Vector3, Vector3)> Cached = new(Read);

    public static (IReadOnlyList<WorldBox> World, Vector3 Sen, Vector3 Spot) Load() => Cached.Value;

    private static (IReadOnlyList<WorldBox>, Vector3, Vector3) Read()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "fishing-hub-geometry.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        static float[] Floats(JsonElement e) => e.EnumerateArray().Select(x => x.GetSingle()).ToArray();
        static Vector3 Vec(JsonElement e) { var f = Floats(e); return new Vector3(f[0], f[1], f[2]); }

        var world = new List<WorldBox>();
        foreach (var p in root.GetProperty("parts").EnumerateArray())
        {
            string name = p.GetProperty("path").GetString()!;
            if (name.StartsWith("NPCs/Blacksmith Sen/", StringComparison.Ordinal)) continue;
            world.Add(new WorldBox(name, Vec(p.GetProperty("c")), Vec(p.GetProperty("size")) / 2, Floats(p.GetProperty("r"))));
        }
        return (world, Vec(root.GetProperty("sen")), Vec(root.GetProperty("spot")));
    }
}
