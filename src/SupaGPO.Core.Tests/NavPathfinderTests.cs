using System.Diagnostics;
using System.Numerics;
using SupaGPO.Core.Navigation;

namespace SupaGPO.Core.Tests;

public class NavPathfinderTests
{
    // Ground: a 200 × 1 × 200 slab with its top at y = 0. A character standing on it has its HRP at y = 3.
    private static WorldBox Ground() => WorldBox.Axis("Ground", new(-100, -1, -100), new(100, 0, 100));

    private static float DistToRect(Vector2 p, WorldBox b)
    {
        var (min, max) = b.FootprintXZ();
        float dx = MathF.Max(MathF.Max(min.X - p.X, 0), p.X - max.X);
        float dz = MathF.Max(MathF.Max(min.Y - p.Y, 0), p.Y - max.Y);
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>Points every 0.5 studs along from → waypoints, in XZ.</summary>
    private static IEnumerable<Vector2> Samples(Vector3 from, IReadOnlyList<Vector3> waypoints)
    {
        var a = new Vector2(from.X, from.Z);
        foreach (var w in waypoints)
        {
            var b = new Vector2(w.X, w.Z);
            float len = Vector2.Distance(a, b);
            for (float t = 0; t <= len; t += 0.5f) yield return a + (b - a) * (len < 1e-4f ? 0 : t / len);
            a = b;
        }
    }

    [Fact]
    public void VerticalSpan_RotatedBox_MatchesGeometry()
    {
        float c = MathF.Cos(MathF.PI / 4), s = MathF.Sin(MathF.PI / 4);
        // 45° about Y, row-major; a 2 × 2 × 2 box reaches √2 along world X.
        var box = new WorldBox("Rotated", Vector3.Zero, Vector3.One, [c, 0, s, 0, 1, 0, -s, 0, c]);

        Assert.False(box.VerticalSpan(1.5f, 0, out _, out _));
        Assert.True(box.VerticalSpan(1.2f, 0, out float bottom, out float top));
        Assert.Equal(-1f, bottom, 3);
        Assert.Equal(1f, top, 3);
    }

    [Fact]
    public void OpenFloor_StraightLine_FewWaypoints()
    {
        var plan = NavPathfinder.Plan([Ground()], new(0, 3, 0), new(40, 3, 0));

        Assert.Null(plan.Error);
        Assert.NotNull(plan.Waypoints);
        Assert.True(plan.Waypoints!.Count <= 2, $"{plan.Waypoints.Count} waypoints");
        Assert.True(Vector2.Distance(new(plan.Waypoints[^1].X, plan.Waypoints[^1].Z), new(40, 0)) <= 3);
        Assert.InRange(plan.Length, 37, 41);
    }

    [Fact]
    public void Wall_ForcesDetour()
    {
        var wall = WorldBox.Axis("Wall", new(18, 0, -10), new(20, 8, 10));
        var from = new Vector3(0, 3, 0);
        var plan = NavPathfinder.Plan([Ground(), wall], from, new(40, 3, 0));

        Assert.Null(plan.Error);
        Assert.All(Samples(from, plan.Waypoints!), p => Assert.True(DistToRect(p, wall) >= 1, $"{p} touches the wall"));
        Assert.True(plan.Length > 40);
    }

    [Theory]
    [InlineData(2f, true)]
    [InlineData(3f, false)]
    public void Step_ClimbedOnlyUpToTwoStuds(float deckTop, bool reachable)
    {
        var deck = WorldBox.Axis("Deck", new(30, 0, -10), new(60, deckTop, 10));
        var plan = NavPathfinder.Plan([Ground(), deck], new(0, 3, 0), new(45, deckTop + 3, 0));

        if (reachable) Assert.Null(plan.Error);
        else Assert.Equal("Destination is not reachable from here", plan.Error);
    }

    [Theory]
    [InlineData(1.5f, false)]
    [InlineData(3.5f, true)]
    public void Gap_MustFitTheBody(float gap, bool reachable)
    {
        float h = gap / 2;
        var north = WorldBox.Axis("North", new(19, 0, h), new(21, 8, 100));
        var south = WorldBox.Axis("South", new(19, 0, -100), new(21, 8, -h));
        var plan = NavPathfinder.Plan([Ground(), north, south], new(0, 3, 0), new(40, 3, 0));

        if (reachable) Assert.Null(plan.Error);
        else Assert.Equal("Destination is not reachable from here", plan.Error);
    }

    [Fact]
    public void Deck_UsedAsFloor()
    {
        // A 1-stud deck with its top at y = 6, 5 studs of headroom under it.
        var deck = WorldBox.Axis("Deck", new(-10, 5, -10), new(30, 6, 10));
        var plan = NavPathfinder.Plan([Ground(), deck], new(0, 9, 0), new(20, 9, 0));

        Assert.Null(plan.Error);
        Assert.All(plan.Waypoints!, w => Assert.InRange(w.Y, 8.5f, 9.5f));
    }

    [Fact]
    public void EmptyWorld_StartError()
    {
        var plan = NavPathfinder.Plan([], new(0, 3, 0), new(40, 3, 0));

        Assert.Equal("Start is not on readable ground", plan.Error);
        Assert.Null(plan.Waypoints);
    }

    [Fact]
    public void FarGoal_TooFar()
    {
        var watch = Stopwatch.StartNew();
        var plan = NavPathfinder.Plan([Ground()], new(0, 3, 0), new(450, 3, 0));

        Assert.Equal("Too far (450 studs)", plan.Error);
        Assert.True(watch.ElapsedMilliseconds < 50, $"{watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Path_KeepsClearOfWalls()
    {
        // An L-shaped corridor 7 studs wide: east along z = 0, then north along x = 30.
        WorldBox[] walls =
        [
            WorldBox.Axis("South", new(-5, 0, -5), new(35, 8, -3.5f)),
            WorldBox.Axis("East", new(33.5f, 0, -5), new(35, 8, 55)),
            WorldBox.Axis("NorthOfLeg1", new(-5, 0, 3.5f), new(26.5f, 8, 5)),
            WorldBox.Axis("WestOfLeg2", new(25, 0, 3.5f), new(26.5f, 8, 55)),
            WorldBox.Axis("WestCap", new(-6.5f, 0, -5), new(-5, 8, 5)),
        ];
        var from = new Vector3(0, 3, 0);
        var plan = NavPathfinder.Plan([Ground(), .. walls], from, new(30, 3, 45));

        Assert.Null(plan.Error);
        foreach (var p in Samples(from, plan.Waypoints!))
            foreach (var w in walls)
                Assert.True(DistToRect(p, w) >= 2, $"{p} is {DistToRect(p, w):0.00} from {w.Path}");
    }
}
