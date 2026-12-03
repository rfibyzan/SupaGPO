using System.Globalization;
using System.Numerics;
using System.Text;

namespace SupaGPO.Core.Fishing;

/// <summary>
/// Records the walk from the fishing spot to Blacksmith Sen in the <c>fishing-crafting-route.json</c> format
/// <see cref="RecordedFishingRoute"/> reads: the first sample is the "fishing" checkpoint, the last "crafting".
/// </summary>
public sealed class RouteRecorder
{
    public const long SampleMs = 250;
    public const float MinStepStuds = 0.5f;

    private readonly List<Vector3> _samples = new();
    private long _lastAt;

    public bool Recording { get; private set; }
    public int Count => _samples.Count;

    public void Start(Vector3 at, long nowMs)
    {
        _samples.Clear();
        _samples.Add(at);
        _lastAt = nowMs;
        Recording = true;
    }

    /// <summary>Keeps the position when 250 ms have passed since the last kept one and the character moved 0.5 studs.</summary>
    public void Sample(Vector3 at, long nowMs)
    {
        if (!Recording || nowMs - _lastAt < SampleMs || Vector3.Distance(at, _samples[^1]) < MinStepStuds) return;
        _samples.Add(at);
        _lastAt = nowMs;
    }

    public void Cancel()
    {
        Recording = false;
        _samples.Clear();
    }

    /// <summary>Stops recording and returns the route JSON.</summary>
    /// <exception cref="InvalidOperationException">Fewer than 2 points were recorded.</exception>
    public string Finish()
    {
        Recording = false;
        if (_samples.Count < 2) throw new InvalidOperationException("Walk further: the route needs at least 2 points");

        var sb = new StringBuilder("{\"samples\":[");
        for (int i = 0; i < _samples.Count; i++)
        {
            var p = _samples[i];
            if (i > 0) sb.Append(',');
            sb.Append(CultureInfo.InvariantCulture, $"{{\"position\":[{p.X:R},{p.Y:R},{p.Z:R}]}}");
        }
        sb.Append(CultureInfo.InvariantCulture,
            $"],\"checkpoints\":[{{\"name\":\"fishing\",\"index\":0}},{{\"name\":\"crafting\",\"index\":{_samples.Count - 1}}}]}}");
        return sb.ToString();
    }
}
