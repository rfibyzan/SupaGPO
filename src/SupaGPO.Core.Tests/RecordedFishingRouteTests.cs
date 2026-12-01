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

    [Fact]
    public void PathToCheckpoint_UnknownCheckpointReturnsNull()
    {
        var route = RecordedFishingRoute.Parse(RouteJson())!;
        Assert.Null(route.PathToCheckpoint(Vector3.Zero, "sell"));
    }
}
