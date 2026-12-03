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
    public void Plan_BackFromWhereTheTripArrives_WalksClear()
    {
        var (world, sen, spot) = GeometrySnapshot.Load();
        var arrived = NavPathfinder.Plan(world, spot, sen).Waypoints![^1];
        var plan = NavPathfinder.Plan(world, arrived, spot);

        Assert.True(plan.Error is null, plan.Error);
        Assert.Empty(WalkCheck.Blocks(world, arrived, plan.Waypoints!));
        Assert.True(plan.Length <= 165 * 1.2f, $"{plan.Length:0} studs: {Describe(plan)}");
        Assert.True(Horizontal(plan.Waypoints![^1], spot) <= 3, Describe(plan));
    }

    /// <summary>
    /// The grid is laid out from the start position, so a quarter-stud shift changes which cells thin parts fall in
    /// (the review found a post crossed from one of 64 shifted spots). Out and back from 16 shifted spots.
    /// </summary>
    [Fact]
    public void Plan_FromShiftedSpots_OutAndBackWalkClear()
    {
        var (world, sen, spot) = GeometrySnapshot.Load();
        var failures = new List<string>();
        for (int i = 0; i < 4; i++)
            for (int k = 0; k < 4; k++)
            {
                var from = spot + new Vector3(i * 0.25f, 0, k * 0.25f);
                var outbound = NavPathfinder.Plan(world, from, sen);
                if (outbound.Waypoints is null) { failures.Add($"+({i * 0.25f},{k * 0.25f}) out: {outbound.Error}"); continue; }
                if (WalkCheck.Blocks(world, from, outbound.Waypoints) is { Count: > 0 } o)
                    failures.Add($"+({i * 0.25f},{k * 0.25f}) out: {string.Join("; ", o)}");
                var arrived = outbound.Waypoints[^1];
                var back = NavPathfinder.Plan(world, arrived, from);
                if (back.Waypoints is null) { failures.Add($"+({i * 0.25f},{k * 0.25f}) back: {back.Error}"); continue; }
                if (WalkCheck.Blocks(world, arrived, back.Waypoints) is { Count: > 0 } b)
                    failures.Add($"+({i * 0.25f},{k * 0.25f}) back: {string.Join("; ", b)}");
            }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void Plan_TakesUnderHalfASecond()
    {
        var (world, sen, spot) = GeometrySnapshot.Load();
        NavPathfinder.Plan(world, spot, sen);   // warm up
        var watch = System.Diagnostics.Stopwatch.StartNew();
        NavPathfinder.Plan(world, spot, sen);
        NavPathfinder.Plan(world, sen, spot);

        Assert.True(watch.ElapsedMilliseconds < 1000, $"{watch.ElapsedMilliseconds} ms for two plans");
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
