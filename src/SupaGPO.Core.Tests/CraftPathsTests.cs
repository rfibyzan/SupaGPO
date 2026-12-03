using System.Numerics;
using SupaGPO.Core.Fishing;
using SupaGPO.Core.Navigation;
using SupaGPO.Core.Settings;

namespace SupaGPO.Core.Tests;

public class CraftPathsTests
{
    // fishing at (0,0,0) → crafting at (0,0,-40), one sample per 2 studs
    private static RecordedFishingRoute Route()
    {
        var samples = string.Join(",", Enumerable.Range(0, 21).Select(i => $"{{\"position\":[0,0,{-2 * i}]}}"));
        return RecordedFishingRoute.Parse($$"""
            {"checkpoints":[{"name":"fishing","index":0},{"name":"crafting","index":20}],"samples":[{{samples}}]}
            """)!;
    }

    private static FishingSetup SpotAt(float x) => new(x, 0, 0, 0, -1, 0, -1, 0.5, 0.35, DateTime.UtcNow);

    private sealed class PlannedStub : ICraftPaths
    {
        public CraftPathKind Kind => CraftPathKind.Planned;
        public string? Validate(Vector3 position) => null;
        public IReadOnlyList<Vector3>? ToSen(Vector3 from) => null;
        public IReadOnlyList<Vector3>? Back(Vector3 from, Vector3 spot) => null;
    }

    private static ICraftPaths? Choose(RecordedFishingRoute? own, FishingSetup? setup) =>
        CraftPathChooser.Choose(own, Route(), setup, Vector3.Zero, () => new PlannedStub());

    [Fact]
    public void Choose_OwnRoute_Wins()
    {
        Assert.Equal(CraftPathKind.OwnRoute, Choose(Route(), SpotAt(30))!.Kind);
    }

    [Fact]
    public void Choose_BuiltIn_WhenSpotNearIt()
    {
        Assert.Equal(CraftPathKind.BuiltInRoute, Choose(null, SpotAt(5))!.Kind);
    }

    [Fact]
    public void Choose_Planned_WhenSpotAway()
    {
        Assert.Equal(CraftPathKind.Planned, Choose(null, SpotAt(30))!.Kind);
    }

    [Fact]
    public void Choose_NoSetup_BuiltIn_SoTheTripAsksForTheSpot()
    {
        // The runner then reports "Fishing camera not saved", not "Crafting route is empty".
        Assert.Equal(CraftPathKind.BuiltInRoute, Choose(null, null)!.Kind);
    }

    [Fact]
    public void Choose_NothingAtAll_Null()
    {
        Assert.Null(CraftPathChooser.Choose(null, null, null, Vector3.Zero, () => new PlannedStub()));
    }

    [Fact]
    public void Planned_SenMissing_Explains()
    {
        var paths = new PlannedCraftPaths((_, _) => throw new InvalidOperationException("no plan without Sen"), () => null);

        Assert.Equal("Blacksmith Sen not found nearby", paths.Validate(Vector3.Zero));
    }

    [Fact]
    public void Planned_NoPath_SaysRecord()
    {
        var paths = new PlannedCraftPaths((_, _) => new NavPlan(null, NavPathfinder.UnreachableError), () => new Vector3(0, 0, -40));

        Assert.Equal("No walkable path to Blacksmith Sen from your spot. Record a route in Settings → Advanced.",
            paths.Validate(Vector3.Zero));
    }

    [Fact]
    public void Planned_ToSen_IsThePlanValidated()
    {
        int calls = 0;
        var paths = new PlannedCraftPaths((_, to) => { calls++; return new NavPlan([new(0, 0, -20), to], null, 40); },
            () => new Vector3(0, 0, -40));

        Assert.Null(paths.Validate(Vector3.Zero));
        Assert.Equal([new Vector3(0, 0, -20), new Vector3(0, 0, -40)], paths.ToSen(Vector3.Zero)!);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Planned_Back_EndsAtSpot()
    {
        var paths = new PlannedCraftPaths((_, to) => new NavPlan([new(1, 0, -20), to + new Vector3(1, 0, 1)], null, 40),
            () => new Vector3(0, 0, -40));
        var spot = new Vector3(1, 0, 0);

        var back = paths.Back(new Vector3(0, 0, -40), spot)!;

        Assert.Equal(spot, back[^1]);
        Assert.NotNull(paths.LastPlan);
    }
}
