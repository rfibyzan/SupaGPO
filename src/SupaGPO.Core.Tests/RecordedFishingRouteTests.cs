using System.Linq;
using System.Numerics;
using SupaGPO.Core.Fishing;
using Xunit;

namespace SupaGPO.Core.Tests;

public class RecordedFishingRouteTests
{
    // Straight route along +Z from (0,0,0) to (0,0,40), one sample per stud, checkpoints at both ends.
    private static string RouteJson()
    {
        var samples = string.Join(",", Enumerable.Range(0, 41)
            .Select(z => $"{{\"kind\":\"sample\",\"position\":[0.0,5.0,{z}.0],\"t\":{z}}}"));
        return $$"""
        {"version":1,"placeId":116480749200627.0,
         "checkpoints":[{"name":"fishing","index":0,"position":[0,5,0]},{"name":"crafting","index":40,"position":[0,5,40]}],
         "samples":[{{samples}}],"closedLoop":false}
        """;
    }

    [Fact]
    public void Parse_ReadsSamplesCheckpointsAndPlace()
    {
        var route = RecordedFishingRoute.Parse(RouteJson())!;
        Assert.Equal(41, route.Samples.Count);
        Assert.Equal(0, route.Checkpoints["fishing"]);
        Assert.Equal(40, route.Checkpoints["Crafting"]);
        Assert.Equal(116480749200627.0, route.PlaceId);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("{\"samples\":[{\"position\":[1,2,3]}]}")]
    [InlineData("{\"samples\":[{\"position\":[1,2]},{\"position\":[1,2,3]}]}")]
    [InlineData("{\"samples\":[{\"position\":[0,0,0]},{\"position\":[0,0,1]}],\"checkpoints\":[{\"name\":\"crafting\",\"index\":9}]}")]
    public void Parse_RejectsInvalidRoutes(string json) => Assert.Null(RecordedFishingRoute.Parse(json));

    [Fact]
    public void ValidateFishingSpot_EnforcesTenStudLimit()
    {
        var route = RecordedFishingRoute.Parse(RouteJson())!;
        Assert.Null(route.ValidateFishingSpot(new Vector3(9.5f, 0, 20)));
        Assert.Contains("within 10 studs", route.ValidateFishingSpot(new Vector3(10.5f, 0, 20)));
    }

    [Fact]
    public void ValidateStart_EnforcesHundredFiftyStudLimit()
    {
        var route = RecordedFishingRoute.Parse(RouteJson())!;
        Assert.Null(route.ValidateStart(new Vector3(149f, 0, 20)));
        Assert.Contains("within 150 studs", route.ValidateStart(new Vector3(151f, 0, 20)));
    }

    [Fact]
    public void PathToCheckpoint_WalksForwardAndThinsSamples()
    {
        var route = RecordedFishingRoute.Parse(RouteJson())!;
        var path = route.PathToCheckpoint(new Vector3(1, 0, 0.2f), "crafting", minSpacing: 4f)!;
        Assert.Equal(new Vector3(0, 5, 40), path[^1]);
        Assert.True(path.Count <= 11);
        Assert.True(path.Zip(path.Skip(1)).All(p => p.Second.Z > p.First.Z));
    }

    [Fact]
    public void PathToCheckpoint_WalksBackwardForReturnTrip()
    {
        var route = RecordedFishingRoute.Parse(RouteJson())!;
        var path = route.PathToCheckpoint(new Vector3(0, 0, 39.6f), "fishing", minSpacing: 1f)!;
        Assert.Equal(new Vector3(0, 5, 0), path[^1]);
        Assert.True(path.Zip(path.Skip(1)).All(p => p.Second.Z < p.First.Z));
    }

    /// <summary>One sample per stud along the polyline through <paramref name="corners"/> (x, z); fishing first, crafting last.</summary>
    private static RecordedFishingRoute Walked(params (float X, float Z)[] corners)
    {
        var pts = new List<(float X, float Z)> { corners[0] };
        for (int c = 1; c < corners.Length; c++)
        {
            var (ax, az) = corners[c - 1];
            var (bx, bz) = corners[c];
            int steps = (int)MathF.Ceiling(MathF.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az)));
            for (int s = 1; s <= steps; s++) pts.Add((ax + (bx - ax) * s / steps, az + (bz - az) * s / steps));
        }
        var samples = string.Join(",", pts.Select(p => FormattableString.Invariant($"{{\"position\":[{p.X},5,{p.Z}]}}")));
        return RecordedFishingRoute.Parse($$"""
            {"checkpoints":[{"name":"fishing","index":0},{"name":"crafting","index":{{pts.Count - 1}}}],"samples":[{{samples}}]}
            """)!;
    }

    private static float Walk(Vector3 from, IReadOnlyList<Vector3> path) =>
        path.Aggregate((Len: 0f, At: from), (a, p) => (a.Len + GpoPathPlanner.HorizontalDistance(a.At, p), p)).Len;

    [Fact]
    public void PathToCheckpoint_ReturnTrip_SkipsALoopRecordedAroundThePond()
    {
        // Live 2026-12-03: the recording circles the pond (~376 studs) before heading to Sen, and the return
        // trip retraced all of it (130 waypoints) though Sen is 112 studs from the fishing spot.
        var route = Walked((0, 0), (-30, 0), (-30, 30), (0, 30), (0, -50));
        var path = route.PathToCheckpoint(new Vector3(0, 5, -50), "fishing")!;
        Assert.Equal(new Vector3(0, 5, 0), path[^1]);
        Assert.True(Walk(new Vector3(0, 5, -50), path) <= 55, $"walked {Walk(new Vector3(0, 5, -50), path):0} studs");
    }

    [Fact]
    public void PathToCheckpoint_SkipsAnOutAndBackDetour()
    {
        // The recording strays 20 studs east and comes back before going on: the trip to Sen should not.
        var route = Walked((0, 0), (0, -20), (20, -20), (0, -20.5f), (0, -50));
        var path = route.PathToCheckpoint(new Vector3(0, 5, 0), "crafting")!;
        Assert.Equal(new Vector3(0, 5, -50), path[^1]);
        Assert.All(path, p => Assert.True(p.X < 3, $"waypoint ({p.X:0.0}, {p.Z:0.0}) is on the detour"));
        Assert.True(Walk(new Vector3(0, 5, 0), path) <= 55);
    }

    [Fact]
    public void PathToCheckpoint_DoesNotJumpBetweenLevels()
    {
        // A path passing under a bridge it later crosses: same x/z, 10 studs apart in height.
        var samples = string.Join(",",
            Enumerable.Range(0, 21).Select(z => $"{{\"position\":[0,5,{z}]}}")              // 0..20 low, along +Z
            .Concat(Enumerable.Range(1, 10).Select(x => $"{{\"position\":[{x},5,20]}}"))   // east
            .Concat(Enumerable.Range(1, 10).Select(i => $"{{\"position\":[10,{5 + i},20]}}"))  // ramp up
            .Concat(Enumerable.Range(1, 10).Select(i => $"{{\"position\":[{10 - i},15,20]}}"))  // back west, high
            .Concat(Enumerable.Range(1, 20).Select(i => $"{{\"position\":[0,15,{20 - i}]}}"))); // bridge over the start
        var route = RecordedFishingRoute.Parse($$"""
            {"checkpoints":[{"name":"fishing","index":0},{"name":"crafting","index":70}],"samples":[{{samples}}]}
            """)!;
        var path = route.PathToCheckpoint(new Vector3(0, 5, 0), "crafting")!;
        Assert.Contains(path, p => p.Y >= 14);                                           // went up the ramp
        Assert.Contains(path, p => p.X >= 7 && p.Y <= 8);                                  // via the low path east, not up through the bridge
    }

    [Fact]
    public void PathToCheckpoint_UnknownCheckpointReturnsNull()
    {
        var route = RecordedFishingRoute.Parse(RouteJson())!;
        Assert.Null(route.PathToCheckpoint(Vector3.Zero, "sell"));
    }
}
