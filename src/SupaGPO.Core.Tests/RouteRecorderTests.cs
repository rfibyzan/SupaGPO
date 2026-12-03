using System.Numerics;
using SupaGPO.Core.Fishing;
using Xunit;

namespace SupaGPO.Core.Tests;

public class RouteRecorderTests
{
    [Fact]
    public void Finish_ParsesBackWithBothCheckpoints()
    {
        var rec = new RouteRecorder();
        rec.Start(new Vector3(0, 0, 0), 0);
        rec.Sample(new Vector3(2, 0, 0), 250);
        rec.Sample(new Vector3(4, 0, 0), 500);

        var route = RecordedFishingRoute.Parse(rec.Finish())!;

        Assert.Equal(3, route.Samples.Count);
        Assert.Equal(new Vector3(4, 0, 0), route.Samples[2]);
        Assert.Equal(0, route.Checkpoints["fishing"]);
        Assert.Equal(2, route.Checkpoints["crafting"]);
        Assert.False(rec.Recording);
    }

    [Fact]
    public void Sample_TooSoon_IsSkipped()
    {
        var rec = new RouteRecorder();
        rec.Start(new Vector3(0, 0, 0), 0);
        rec.Sample(new Vector3(2, 0, 0), 100);
        Assert.Equal(1, rec.Count);
    }

    [Fact]
    public void Sample_StandingStill_IsSkipped()
    {
        var rec = new RouteRecorder();
        rec.Start(new Vector3(0, 0, 0), 0);
        rec.Sample(new Vector3(0.2f, 0, 0), 250);
        Assert.Equal(1, rec.Count);
    }

    [Fact]
    public void Sample_WhenNotRecording_IsIgnored()
    {
        var rec = new RouteRecorder();
        rec.Sample(new Vector3(5, 0, 0), 250);
        Assert.Equal(0, rec.Count);
    }

    [Fact]
    public void Finish_WithOnePoint_Throws()
    {
        var rec = new RouteRecorder();
        rec.Start(new Vector3(0, 0, 0), 0);
        var ex = Assert.Throws<InvalidOperationException>(() => rec.Finish());
        Assert.Equal("Walk further: the route needs at least 2 points", ex.Message);
    }

    [Fact]
    public void BuiltIn_WhenShipped_HasBothCheckpoints()
    {
        var r = RecordedFishingRoute.LoadBuiltIn();
        Assert.NotNull(r);
        Assert.True(r.Checkpoints.ContainsKey("fishing") && r.Checkpoints.ContainsKey("crafting"));
    }

    [Fact]
    public void BuiltIn_FromFishingCheckpoint_EndsAtCrafting()
    {
        var r = RecordedFishingRoute.LoadBuiltIn()!;
        var fishing = r.Samples[r.Checkpoints["fishing"]];
        var crafting = r.Samples[r.Checkpoints["crafting"]];
        var path = r.PathToCheckpoint(fishing, "crafting")!;
        Assert.Equal(crafting, path[^1]);
        Assert.Null(r.ValidateStart(fishing));
    }
}
