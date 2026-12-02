using System.Numerics;

namespace SupaGPO.Core.Fishing;

/// <summary>
/// Plans the walk from the character to the saved fishing spot before the first cast
/// (SupaGPO addition; the original only walks back to the spot after Auto Craft).
/// Close spots are walked in a straight line; farther ones follow the recorded fishing route
/// when both ends are near it, using the original route limits (spot ≤ 10 studs, start ≤ 150 studs).
/// </summary>
public static class FishingSpotApproach
{
    /// <summary>Already this close: no walk.</summary>
    public const float ArriveStuds = 3f;

    /// <summary>Up to this distance a straight line is used even when a route exists.</summary>
    public const float StraightLineStuds = 20f;

    /// <summary>Longest straight walk without a route.</summary>
    public const float MaxStraightStuds = 150f;

    /// <summary>Waypoints to walk (empty = already there), or an error when the spot is out of reach.</summary>
    public static (IReadOnlyList<Vector3>? Path, string? Error) Plan(Vector3 from, Vector3 spot, RecordedFishingRoute? route)
    {
        float distance = GpoPathPlanner.HorizontalDistance(from, spot);
        if (distance <= ArriveStuds) return (Array.Empty<Vector3>(), null);
        if (distance <= StraightLineStuds) return (new[] { spot }, null);

        if (route is { Samples.Count: > 0 }
            && route.DistanceToRoute(spot) <= RecordedFishingRoute.MaxFishingSpotOffsetStuds
            && route.DistanceToRoute(from) <= RecordedFishingRoute.MaxStartOffsetStuds)
        {
            var path = new List<Vector3>(route.PathTo(from, route.NearestSampleIndex(spot))) { spot };
            return (path, null);
        }

        if (distance > MaxStraightStuds)
            return (null, $"Saved fishing spot is {distance:0} studs away; move within {MaxStraightStuds:0} studs");
        return (new[] { spot }, null);
    }
}
