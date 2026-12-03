using System.Numerics;
using SupaGPO.Core.Fishing;
using SupaGPO.Core.Navigation;

namespace SupaGPO.Core.Tests;

/// <summary>The pathfinder on the Fishing Hub as read live on 2026-12-03.</summary>
public class NavSnapshotTests
{
    private static float Horizontal(Vector3 a, Vector3 b) => GpoPathPlanner.HorizontalDistance(a, b);

    private static string Describe(NavPlan plan) =>
        plan.Error ?? string.Join(" ", plan.Waypoints!.Select(w => $"({w.X:0.0},{w.Y:0.0},{w.Z:0.0})"));

    [Fact]
    public void WalkCheck_BuiltInRoute_IsClear()
    {
        var (world, _, spot) = GeometrySnapshot.Load();
        var route = RecordedFishingRoute.LoadBuiltIn()!;

        Assert.Empty(WalkCheck.Blocks(world, spot, route.PathToCheckpoint(spot, "crafting")!));
    }

    [Fact]
    public void WalkCheck_StraightLine_IsBlocked()
    {
        var (world, sen, spot) = GeometrySnapshot.Load();

        Assert.Contains("Islands/Fishing Hub/Buildings/Building/Part", WalkCheck.Blocks(world, spot, [sen]));
    }

    [Fact]
    public void Plan_SpotToSen_WalksClear()
    {
        var (world, sen, spot) = GeometrySnapshot.Load();
        var plan = NavPathfinder.Plan(world, spot, sen);

        Assert.True(plan.Error is null, plan.Error);
        Assert.Empty(WalkCheck.Blocks(world, spot, plan.Waypoints!));
        Assert.True(plan.Length <= 165 * 1.2f, $"{plan.Length:0} studs: {Describe(plan)}");
        Assert.True(Horizontal(plan.Waypoints![^1], sen) <= 3, Describe(plan));
    }

    [Fact]
    public void Plan_SenToSpot_WalksClear()
    {
        var (world, sen, spot) = GeometrySnapshot.Load();
        var plan = NavPathfinder.Plan(world, sen, spot);

        Assert.True(plan.Error is null, plan.Error);
        Assert.Empty(WalkCheck.Blocks(world, sen, plan.Waypoints!));
        Assert.True(plan.Length <= 165 * 1.2f, $"{plan.Length:0} studs: {Describe(plan)}");
        Assert.True(Horizontal(plan.Waypoints![^1], spot) <= 3, Describe(plan));
    }

    [Fact]
    public void Plan_FarSideOfPond_ReachesSen()
    {
        var (world, sen, spot) = GeometrySnapshot.Load();
        var route = RecordedFishingRoute.LoadBuiltIn()!;
        // The recording circles the pond before heading to Sen: its sample farthest from both ends is across the pond.
        var far = route.Samples.MaxBy(s => MathF.Min(Horizontal(s, spot), Horizontal(s, sen)));
        var plan = NavPathfinder.Plan(world, far, sen);

        Assert.True(plan.Error is null, $"from ({far.X:0.0},{far.Y:0.0},{far.Z:0.0}): {plan.Error}");
        Assert.Empty(WalkCheck.Blocks(world, far, plan.Waypoints!));
        Assert.True(Horizontal(plan.Waypoints![^1], sen) <= 3, Describe(plan));
    }
}
