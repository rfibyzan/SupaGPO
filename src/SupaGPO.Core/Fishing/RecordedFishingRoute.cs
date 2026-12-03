using System.Numerics;
using System.Text.Json;

namespace SupaGPO.Core.Fishing;

/// <summary>
/// Recorded walking route in the original macro's <c>fishing-crafting-route.json</c> format
/// (shipped in its runtime <c>map/</c> folder): <c>samples[].position</c> = [x,y,z] recorded while
/// walking, <c>checkpoints[]</c> = named sample indices ("fishing", "crafting").
/// Validation thresholds mirror the original's messages:
/// "Fishing spot must be within 10 studs of the recorded route" and
/// "Move within 150 studs of the recorded fishing route".
/// </summary>
public sealed class RecordedFishingRoute
{
    public const float MaxFishingSpotOffsetStuds = 10f;
    public const float MaxStartOffsetStuds = 150f;

    public IReadOnlyList<Vector3> Samples { get; }
    public IReadOnlyDictionary<string, int> Checkpoints { get; }
    public double? PlaceId { get; }

    private RecordedFishingRoute(List<Vector3> samples, Dictionary<string, int> checkpoints, double? placeId)
    {
        Samples = samples;
        Checkpoints = checkpoints;
        PlaceId = placeId;
    }

    /// <summary>Manifest name of the route to Blacksmith Sen that ships with the app.</summary>
    public const string BuiltInResource = "SupaGPO.Core.Fishing.Routes.sen-route.json";

    /// <summary>The built-in route to Blacksmith Sen; null when this build does not carry one or it is invalid.</summary>
    public static RecordedFishingRoute? LoadBuiltIn()
    {
        using var stream = typeof(RecordedFishingRoute).Assembly.GetManifestResourceStream(BuiltInResource);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    public static RecordedFishingRoute? LoadFromFile(string path)
    {
        try { return File.Exists(path) ? Parse(File.ReadAllText(path)) : null; }
        catch (IOException) { return null; }
    }

    /// <summary>Parses the route; returns null when the document is invalid or has fewer than 2 samples.</summary>
    public static RecordedFishingRoute? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("samples", out var samplesEl) || samplesEl.ValueKind != JsonValueKind.Array)
                return null;

            var samples = new List<Vector3>();
            foreach (var s in samplesEl.EnumerateArray())
            {
                if (TryReadPosition(s, out var p)) samples.Add(p);
                else return null; // "Invalid recorded position"
            }
            if (samples.Count < 2) return null;

            var checkpoints = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("checkpoints", out var cpEl) && cpEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var cp in cpEl.EnumerateArray())
                {
                    if (!cp.TryGetProperty("name", out var n) || n.ValueKind != JsonValueKind.String) continue;
                    if (!cp.TryGetProperty("index", out var i) || !i.TryGetInt32(out int idx)) continue;
                    if (idx < 0 || idx >= samples.Count) return null; // "Invalid crafting checkpoint"
                    checkpoints[n.GetString()!] = idx;
                }
            }

            double? placeId = root.TryGetProperty("placeId", out var pl) && pl.TryGetDouble(out double v) ? v : null;
            return new RecordedFishingRoute(samples, checkpoints, placeId);
        }
        catch (JsonException) { return null; }
    }

    private static bool TryReadPosition(JsonElement sample, out Vector3 p)
    {
        p = default;
        if (!sample.TryGetProperty("position", out var pos) || pos.ValueKind != JsonValueKind.Array
            || pos.GetArrayLength() < 3) return false;
        var x = pos[0].GetDouble(); var y = pos[1].GetDouble(); var z = pos[2].GetDouble();
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z)) return false;
        p = new Vector3((float)x, (float)y, (float)z);
        return true;
    }

    /// <summary>Index of the sample nearest (horizontally) to <paramref name="pos"/>.</summary>
    public int NearestSampleIndex(Vector3 pos)
    {
        int best = 0; float bestD = float.MaxValue;
        for (int i = 0; i < Samples.Count; i++)
        {
            float d = GpoPathPlanner.HorizontalDistance(Samples[i], pos);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    /// <summary>Horizontal distance from <paramref name="pos"/> to the polyline of samples.</summary>
    public float DistanceToRoute(Vector3 pos)
    {
        float best = float.MaxValue;
        for (int i = 0; i + 1 < Samples.Count; i++)
            best = MathF.Min(best, SegmentDistance(pos, Samples[i], Samples[i + 1]));
        return best;
    }

    private static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b)
    {
        var ap = new Vector2(p.X - a.X, p.Z - a.Z);
        var ab = new Vector2(b.X - a.X, b.Z - a.Z);
        float len2 = ab.LengthSquared();
        float t = len2 < 1e-6f ? 0f : Math.Clamp(Vector2.Dot(ap, ab) / len2, 0f, 1f);
        return (ap - ab * t).Length();
    }

    /// <summary>Null when valid, otherwise the reason (wording follows the original macro).</summary>
    public string? ValidateFishingSpot(Vector3 fishingSpot) =>
        DistanceToRoute(fishingSpot) <= MaxFishingSpotOffsetStuds
            ? null
            : $"Fishing spot must be within {MaxFishingSpotOffsetStuds:0} studs of the recorded route";

    /// <summary>Null when the character is close enough to start following the route.</summary>
    public string? ValidateStart(Vector3 current) =>
        DistanceToRoute(current) <= MaxStartOffsetStuds
            ? null
            : $"Move within {MaxStartOffsetStuds:0} studs of the recorded fishing route";

    /// <summary>
    /// Waypoints along the recorded samples from the sample nearest <paramref name="from"/> to
    /// sample <paramref name="toIndex"/>, walked in whichever direction the indices require.
    /// Samples closer than <paramref name="minSpacing"/> studs are thinned out; the final sample is always kept.
    /// </summary>
    public IReadOnlyList<Vector3> PathTo(Vector3 from, int toIndex, float minSpacing = 4f)
    {
        if (toIndex < 0 || toIndex >= Samples.Count) throw new ArgumentOutOfRangeException(nameof(toIndex));
        var path = new List<Vector3>();
        Vector3 last = from;
        foreach (int i in ShortestChain(NearestSampleIndex(from), toIndex))
        {
            bool isLast = i == toIndex;
            if (isLast || GpoPathPlanner.HorizontalDistance(Samples[i], last) >= minSpacing)
            {
                path.Add(Samples[i]);
                last = Samples[i];
            }
        }
        return path;
    }

    /// <summary>Samples this close (horizontally, at about the same height) count as joined: both were walked.</summary>
    public const float JoinStuds = 3f, JoinMaxRise = 2f;

    private List<int>[]? _joins;

    /// <summary>
    /// Shortest chain of sample indices from <paramref name="from"/> to <paramref name="to"/>, moving between
    /// consecutive samples or between joined ones (Dijkstra on horizontal distance). The recording itself may
    /// wander: live 2026-12-03 it circles the pond and strays out and back before heading to Sen, 616 studs for a
    /// 112-stud trip. Where it passes its own track the chain cuts across instead of retracing the detour.
    /// </summary>
    private List<int> ShortestChain(int from, int to)
    {
        int n = Samples.Count;
        _joins ??= BuildJoins();
        var dist = new float[n];
        var prev = new int[n];
        Array.Fill(dist, float.MaxValue);
        Array.Fill(prev, -1);
        dist[from] = 0;
        var queue = new PriorityQueue<int, float>();
        queue.Enqueue(from, 0);
        while (queue.TryDequeue(out int u, out float d))
        {
            if (d > dist[u]) continue;
            if (u == to) break;
            void Relax(int v)
            {
                float nd = d + GpoPathPlanner.HorizontalDistance(Samples[u], Samples[v]);
                if (nd >= dist[v]) return;
                dist[v] = nd;
                prev[v] = u;
                queue.Enqueue(v, nd);
            }
            if (u > 0) Relax(u - 1);
            if (u + 1 < n) Relax(u + 1);
            foreach (int v in _joins[u]) Relax(v);
        }
        var chain = new List<int>();
        for (int i = to; i != -1; i = prev[i]) chain.Add(i);
        chain.Reverse();
        return chain;
    }

    private List<int>[] BuildJoins()
    {
        int n = Samples.Count;
        var joins = new List<int>[n];
        for (int i = 0; i < n; i++) joins[i] = new();
        for (int i = 0; i < n; i++)
            for (int j = i + 2; j < n; j++)
                if (MathF.Abs(Samples[i].Y - Samples[j].Y) <= JoinMaxRise
                    && GpoPathPlanner.HorizontalDistance(Samples[i], Samples[j]) <= JoinStuds)
                {
                    joins[i].Add(j);
                    joins[j].Add(i);
                }
        return joins;
    }

    public IReadOnlyList<Vector3>? PathToCheckpoint(Vector3 from, string checkpoint, float minSpacing = 4f) =>
        Checkpoints.TryGetValue(checkpoint, out int idx) ? PathTo(from, idx, minSpacing) : null;
}
