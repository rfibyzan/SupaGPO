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
    public void VerticalSpan_TiltedBox_PinsTheRotationConvention()
    {
        // 30° about X, row-major with columns = local axes: local Y = (0, cos, sin), local Z = (0, -sin, cos).
        float c = MathF.Cos(MathF.PI / 6), s = MathF.Sin(MathF.PI / 6);
        var box = new WorldBox("Tilted", Vector3.Zero, new(1, 0.5f, 2), [1, 0, 0, 0, c, -s, 0, s, c]);

        Assert.True(box.VerticalSpan(0, 1, out float bottom, out float top));
        Assert.Equal(-1.155f, bottom, 2);   // the transposed rotation would give 0 … 1.155
        Assert.Equal(0f, top, 2);
    }

    [Fact]
    public void OpenFloor_StraightLine_ShortLegs()
    {
        var from = new Vector3(0, 3, 0);
        var plan = NavPathfinder.Plan([Ground()], from, new(40, 3, 0));

        Assert.Null(plan.Error);
        Assert.NotNull(plan.Waypoints);
        Assert.True(Vector2.Distance(new(plan.Waypoints![^1].X, plan.Waypoints[^1].Z), new(40, 0)) <= 3);
        Assert.InRange(plan.Length, 37, 41);
        // 8-way steering drifts about a tenth of the leg it is on: legs stay short.
        var prev = from;
        foreach (var w in plan.Waypoints)
        {
            Assert.True(Vector2.Distance(new(prev.X, prev.Z), new(w.X, w.Z)) <= 4.01f, $"leg {prev} → {w}");
            Assert.InRange(w.Z, -1f, 1f);
            prev = w;
        }
    }

    [Theory]
    [InlineData(10.0f)] [InlineData(10.1f)] [InlineData(10.2f)] [InlineData(10.3f)] [InlineData(10.4f)]
    [InlineData(10.5f)] [InlineData(10.6f)] [InlineData(10.7f)] [InlineData(10.8f)] [InlineData(10.9f)]
    public void ThinWall_NeverCrossed_WhereverTheGridLands(float x)
    {
        // A 0.3-thick wall, 100 long: the way round is past its ends.
        var wall = WorldBox.Axis("Thin", new(x, 0, -50), new(x + 0.3f, 10, 50));
        var from = new Vector3(0, 3, 0);
        var plan = NavPathfinder.Plan([Ground(), wall], from, new(20, 3, 0));

        Assert.Null(plan.Error);
        var a = new Vector2(from.X, from.Z);
        foreach (var w in plan.Waypoints!)
        {
            var b = new Vector2(w.X, w.Z);
            for (float t = 0; t <= 1; t += 0.01f)
                Assert.True(DistToRect(a + (b - a) * t, wall) >= 0.8f, $"segment {a} → {b} touches the wall");
            a = b;
        }
    }

    [Fact]
    public void RotatedThinFence_NeverCrossed()
    {
        // A 0.4-thick fence turned 30° about Y across the way, 100 long.
        float c = MathF.Cos(MathF.PI / 6), s = MathF.Sin(MathF.PI / 6);
        var fence = new WorldBox("Fence", new(10, 5, 0), new(0.2f, 5, 50), [c, 0, s, 0, 1, 0, -s, 0, c]);
        var from = new Vector3(0, 3, 0);
        var plan = NavPathfinder.Plan([Ground(), fence], from, new(20, 3, 0));

        Assert.Null(plan.Error);
        Assert.Empty(WalkCheck.Blocks([Ground(), fence], from, plan.Waypoints!));
    }

    [Fact]
    public void ClosedRoomUnderDeck_NotEnteredThroughTheFloor()
    {
        // Deck top y = 6 over a room walled in on every side: the room is only reachable through the deck.
        WorldBox[] world =
        [
            Ground(),
            WorldBox.Axis("Deck", new(-10, 5, -10), new(30, 6, 10)),
            WorldBox.Axis("W", new(-10, 0, -10), new(-9, 5, 10)), WorldBox.Axis("E", new(29, 0, -10), new(30, 5, 10)),
            WorldBox.Axis("N", new(-10, 0, 9), new(30, 5, 10)), WorldBox.Axis("S", new(-10, 0, -10), new(30, 5, -9)),
        ];
        var plan = NavPathfinder.Plan(world, new(0, 9, 0), new(10, 3, 0), new NavOptions(Drop: 8));

        Assert.Equal("Destination is not reachable from here", plan.Error);
    }

    [Fact]
    public void LedgeTooHighToClimbBack_IsNotWalkedOff()
    {
        // A deck 6 studs up with no ramp: stepping off it could not be undone.
        var deck = WorldBox.Axis("Deck", new(20, 5, -10), new(60, 6, 10));
        var plan = NavPathfinder.Plan([Ground(), deck], new(40, 9, 0), new(0, 3, 0));

        Assert.Equal("Destination is not reachable from here", plan.Error);
    }

    [Fact]
    public void GarbageBoxes_AreIgnored()
    {
        WorldBox[] world =
        [
            Ground(),
            new("NaN", new(10, 0, 0), Vector3.One, [1, 0, 0, float.NaN, float.NaN, float.NaN, 0, 0, 1]),
            new("Short", new(12, 0, 0), Vector3.One, [1, 0, 0]),
            new("Huge", new(14, 0, 0), new(1e7f, 1, 1), [1, 0, 0, 0, 1, 0, 0, 0, 1]),
        ];
        var task = Task.Run(() => NavPathfinder.Plan(world, new(0, 3, 0), new(20, 3, 0)));

        Assert.True(task.Wait(TimeSpan.FromSeconds(5)), "Plan did not return");
        Assert.Null(task.Result.Error);
    }

    [Fact]
    public void NonFiniteStart_StartError()
    {
        Assert.Equal("Start is not on readable ground", NavPathfinder.Plan([Ground()], new(float.NaN, 3, 0), new(20, 3, 0)).Error);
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
