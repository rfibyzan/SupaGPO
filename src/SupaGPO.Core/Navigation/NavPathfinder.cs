using System.Numerics;

namespace SupaGPO.Core.Navigation;

/// <summary>
/// Character and grid numbers for <see cref="NavPathfinder"/>; distances in studs. <paramref name="Drop"/> defaults
/// to <paramref name="StepUp"/> so every planned move can be walked back (no jumping).
/// </summary>
public sealed record NavOptions(float Cell = 1f, float Radius = 1f, float Height = 5f, float StepUp = 2f,
    float Drop = 2f, float ClearancePenalty = 2f, float GoalRadius = 3f, float GoalHeight = 3f,
    float MaxDistance = 400f, float Margin = 60f, float MaxLeg = 4f);

/// <summary>
/// The result of <see cref="NavPathfinder.Plan"/>: HRP positions to walk (empty when already there),
/// or the reason there is no path.
/// </summary>
public sealed record NavPlan(IReadOnlyList<Vector3>? Waypoints, string? Error, float Length = 0);

/// <summary>
/// Finds a walkable path over collidable parts: a grid of floors (tops of solid columns with room for the body),
/// A* that keeps away from walls and ledges, then string-pulled corners split into short legs (8-way steering
/// drifts about a tenth of the leg it is on). No jumping, no terrain.
/// </summary>
public static class NavPathfinder
{
    public const string StartError = "Start is not on readable ground";
    public const string UnreachableError = "Destination is not reachable from here";
    private const float MaxHalf = 4096f;

    private static readonly (int X, int Z)[] Dirs = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    public static NavPlan Plan(IReadOnlyList<WorldBox> world, Vector3 from, Vector3 to, NavOptions? options = null)
    {
        var o = options ?? new NavOptions();
        if (!Finite(from)) return new NavPlan(null, StartError);
        if (!Finite(to)) return new NavPlan(null, UnreachableError);
        float distance = Horizontal(from, to);
        if (distance > o.MaxDistance) return new NavPlan(null, $"Too far ({distance:0} studs)");
        return new Grid(world.Where(Sane).ToList(), from, to, o).Solve();
    }

    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary>Boxes read from memory can be garbage; one NaN would make A* loop forever.</summary>
    private static bool Sane(WorldBox b) =>
        b.Rotation is { Length: 9 } r && r.All(float.IsFinite) && Finite(b.Center)
        && b.HalfSize.X is > 0 and < MaxHalf && b.HalfSize.Y is > 0 and < MaxHalf && b.HalfSize.Z is > 0 and < MaxHalf;

    private static float Horizontal(Vector3 a, Vector3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    /// <summary>
    /// The box grown horizontally by <paramref name="by"/> along each local axis (by that axis's horizontal share):
    /// it holds every point within <paramref name="by"/> of the box in XZ, so testing a point against it tests a
    /// disc of that radius against the box.
    /// </summary>
    private static WorldBox Inflate(WorldBox b, float by)
    {
        var r = b.Rotation;
        float Grow(int j) => by * MathF.Sqrt(MathF.Max(0, 1 - r[3 + j] * r[3 + j]));
        return b with { HalfSize = b.HalfSize + new Vector3(Grow(0), Grow(1), Grow(2)) };
    }

    private sealed class Grid
    {
        private readonly NavOptions _o;
        private readonly Vector3 _from, _to;
        private readonly float _minX, _minZ;
        private readonly int _nx, _nz;
        private readonly List<(float Bottom, float Top)>[] _solids;   // at the cell centre: floors and ceilings
        private List<WorldBox> _grown = [];                           // boxes grown by the body radius
        private List<int>?[] _near = [];                              // per cell: grown boxes reaching into it
        private readonly int[] _nodeStart, _nodeCount;                // per cell
        private readonly List<int> _nodeCell = new();
        private readonly List<float> _nodeFloor = new();
        private int[] _wallDist = [];

        public Grid(IReadOnlyList<WorldBox> world, Vector3 from, Vector3 to, NavOptions o)
        {
            _o = o;
            _from = from;
            _to = to;
            _minX = MathF.Min(from.X, to.X) - o.Margin;
            _minZ = MathF.Min(from.Z, to.Z) - o.Margin;
            _nx = (int)MathF.Ceiling((MathF.Max(from.X, to.X) + o.Margin - _minX) / o.Cell);
            _nz = (int)MathF.Ceiling((MathF.Max(from.Z, to.Z) + o.Margin - _minZ) / o.Cell);
            _solids = new List<(float, float)>[_nx * _nz];
            _nodeStart = new int[_nx * _nz];
            _nodeCount = new int[_nx * _nz];
            BuildColumns(world);
            BuildNodes();
            BuildWallDistance();
        }

        private float CX(int i) => _minX + (i + 0.5f) * _o.Cell;
        private float CZ(int k) => _minZ + (k + 0.5f) * _o.Cell;
        private Vector2 Centre(int cell) => new(CX(cell % _nx), CZ(cell / _nx));
        private int CellOf(float x, float z)
        {
            int i = (int)MathF.Floor((x - _minX) / _o.Cell), k = (int)MathF.Floor((z - _minZ) / _o.Cell);
            return i < 0 || k < 0 || i >= _nx || k >= _nz ? -1 : k * _nx + i;
        }

        private void BuildColumns(IReadOnlyList<WorldBox> world)
        {
            _grown = world.Select(b => Inflate(b, _o.Radius)).ToList();
            _near = new List<int>?[_nx * _nz];
            for (int b = 0; b < _grown.Count; b++)
            {
                var (min, max) = _grown[b].FootprintXZ();
                int i0 = Math.Max(0, (int)MathF.Floor((min.X - _minX) / _o.Cell)), i1 = Math.Min(_nx - 1, (int)MathF.Floor((max.X - _minX) / _o.Cell));
                int k0 = Math.Max(0, (int)MathF.Floor((min.Y - _minZ) / _o.Cell)), k1 = Math.Min(_nz - 1, (int)MathF.Floor((max.Y - _minZ) / _o.Cell));
                for (int k = k0; k <= k1; k++)
                    for (int i = i0; i <= i1; i++)
                        (_near[k * _nx + i] ??= new()).Add(b);
            }
            for (int c = 0; c < _near.Length; c++)
            {
                var exact = new List<(float, float)>();
                if (_near[c] is { } list)
                {
                    var p = Centre(c);
                    foreach (int b in list)
                        if (world[b].VerticalSpan(p.X, p.Y, out float lo, out float hi)) exact.Add((lo, hi));
                }
                _solids[c] = Merge(exact);
            }
        }

        /// <summary>
        /// Is the body (a disc of the body radius, from a step above <paramref name="floor"/> to its full height)
        /// clear of every part at (x, z)? Tested against the real geometry, not the grid, so parts thinner than a
        /// cell are seen wherever the grid lands.
        /// </summary>
        private bool BodyClear(float x, float z, float floor)
        {
            int cell = CellOf(x, z);
            if (cell < 0) return false;
            if (_near[cell] is not { } list) return true;
            float lo = floor + _o.StepUp + 0.25f, hi = floor + _o.Height;
            foreach (int b in list)
                if (_grown[b].VerticalSpan(x, z, out float bottom, out float top) && bottom < hi && top > lo) return false;
            return true;
        }

        private static List<(float Bottom, float Top)> Merge(List<(float Bottom, float Top)> spans)
        {
            spans.Sort((a, b) => a.Bottom.CompareTo(b.Bottom));
            var merged = new List<(float Bottom, float Top)>();
            foreach (var s in spans)
            {
                if (merged.Count > 0 && s.Bottom <= merged[^1].Top + 0.01f)
                    merged[^1] = (merged[^1].Bottom, MathF.Max(merged[^1].Top, s.Top));
                else merged.Add(s);
            }
            return merged;
        }

        private static bool Overlaps(List<(float Bottom, float Top)> spans, float lo, float hi)
        {
            foreach (var (b, t) in spans) if (b < hi && t > lo) return true;
            return false;
        }

        private void BuildNodes()
        {
            for (int c = 0; c < _solids.Length; c++)
            {
                _nodeStart[c] = _nodeCell.Count;
                var spans = _solids[c];
                var p = Centre(c);
                for (int s = 0; s < spans.Count; s++)
                {
                    float floor = spans[s].Top;
                    float ceiling = s + 1 < spans.Count ? spans[s + 1].Bottom : float.PositiveInfinity;
                    if (ceiling - floor < _o.Height || !BodyClear(p.X, p.Y, floor)) continue;
                    _nodeCell.Add(c);
                    _nodeFloor.Add(floor);
                }
                _nodeCount[c] = _nodeCell.Count - _nodeStart[c];
            }
        }

        private int Neighbor(int cell, (int X, int Z) d)
        {
            int i = cell % _nx + d.X, k = cell / _nx + d.Z;
            return i < 0 || k < 0 || i >= _nx || k >= _nz ? -1 : k * _nx + i;
        }

        /// <summary>The node in <paramref name="cell"/> whose floor is closest to <paramref name="floor"/> within [floor-down, floor+up].</summary>
        private int NodeNear(int cell, float floor, float down, float up)
        {
            if (cell < 0) return -1;
            int best = -1;
            float bestD = float.MaxValue;
            for (int n = _nodeStart[cell]; n < _nodeStart[cell] + _nodeCount[cell]; n++)
            {
                float f = _nodeFloor[n];
                if (f < floor - down || f > floor + up) continue;
                float d = MathF.Abs(f - floor);
                if (d < bestD) { bestD = d; best = n; }
            }
            return best;
        }

        /// <summary>
        /// Moving between neighbouring columns from floor <paramref name="f"/> to <paramref name="g"/>: both columns
        /// must be open from their floor up to the higher floor + the body, or the move passes through a floor.
        /// </summary>
        private bool Passable(int fromCell, float f, int toCell, float g)
        {
            float top = MathF.Max(f, g) + _o.Height;
            return !Overlaps(_solids[fromCell], f + 0.01f, top) && !Overlaps(_solids[toCell], g + 0.01f, top);
        }

        /// <summary>Steps (in cells) to the nearest node with a wall or ledge next to it; capped.</summary>
        private void BuildWallDistance()
        {
            int cap = (int)_o.ClearancePenalty + 1, count = _nodeCell.Count;
            _wallDist = new int[count];
            Array.Fill(_wallDist, cap);
            var queue = new Queue<int>();
            for (int n = 0; n < count; n++)
                foreach (var d in Dirs)
                    if (NodeNear(Neighbor(_nodeCell[n], d), _nodeFloor[n], _o.StepUp, _o.StepUp) < 0)
                    {
                        _wallDist[n] = 1;
                        queue.Enqueue(n);
                        break;
                    }
            while (queue.Count > 0)
            {
                int n = queue.Dequeue();
                if (_wallDist[n] + 1 >= cap) continue;
                foreach (var d in Dirs)
                {
                    int m = NodeNear(Neighbor(_nodeCell[n], d), _nodeFloor[n], _o.StepUp, _o.StepUp);
                    if (m >= 0 && _wallDist[m] > _wallDist[n] + 1) { _wallDist[m] = _wallDist[n] + 1; queue.Enqueue(m); }
                }
            }
        }

        private int StartNode()
        {
            int c0 = CellOf(_from.X, _from.Z);
            if (c0 < 0) return -1;
            for (int ring = 0; ring <= 2; ring++)
            {
                int best = -1;
                float bestFloor = float.NegativeInfinity, bestDist = float.MaxValue;
                for (int dz = -ring; dz <= ring; dz++)
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != ring) continue;
                        int c = Neighbor(c0, (dx, dz));
                        if (c < 0) continue;
                        float dist = dx * dx + dz * dz;
                        for (int n = _nodeStart[c]; n < _nodeStart[c] + _nodeCount[c]; n++)
                        {
                            float f = _nodeFloor[n];
                            if (f > _from.Y || _from.Y - f > 6) continue;
                            if (f > bestFloor + 0.01f || (MathF.Abs(f - bestFloor) <= 0.01f && dist < bestDist))
                            { best = n; bestFloor = f; bestDist = dist; }
                        }
                    }
                if (best >= 0) return best;
            }
            return -1;
        }

        private float Penalty(int node) =>
            _wallDist[node] < _o.ClearancePenalty ? (_o.ClearancePenalty - _wallDist[node]) * 2 : 0;

        public NavPlan Solve()
        {
            int start = StartNode();
            if (start < 0) return new NavPlan(null, StartError);
            float hrp = _from.Y - _nodeFloor[start];
            float goalFloor = _to.Y - hrp;
            var target = new Vector2(_to.X, _to.Z);

            float H(int cell) => MathF.Max(0, Vector2.Distance(Centre(cell), target) - _o.GoalRadius);
            bool IsGoal(int n) =>
                Vector2.Distance(Centre(_nodeCell[n]), target) <= _o.GoalRadius
                && MathF.Abs(_nodeFloor[n] - goalFloor) <= _o.GoalHeight;

            int count = _nodeCell.Count;
            var g = new float[count];
            var came = new int[count];
            Array.Fill(g, float.MaxValue);
            Array.Fill(came, -1);
            var open = new PriorityQueue<int, float>();
            g[start] = 0;
            open.Enqueue(start, H(_nodeCell[start]));
            int goal = -1;
            while (open.TryDequeue(out int n, out float pri))
            {
                int cell = _nodeCell[n];
                if (pri > g[n] + H(cell) + 1e-3f) continue;   // a stale entry: n was reached more cheaply since
                if (IsGoal(n)) { goal = n; break; }
                float f = _nodeFloor[n];
                foreach (var d in Dirs)
                {
                    int nc = Neighbor(cell, d);
                    if (nc < 0) continue;
                    bool diagonal = d.X != 0 && d.Z != 0;
                    if (diagonal && (NodeNear(Neighbor(cell, (d.X, 0)), f, _o.StepUp, _o.StepUp) < 0
                                     || NodeNear(Neighbor(cell, (0, d.Z)), f, _o.StepUp, _o.StepUp) < 0)) continue;
                    for (int m = _nodeStart[nc]; m < _nodeStart[nc] + _nodeCount[nc]; m++)
                    {
                        float fm = _nodeFloor[m];
                        if (fm > f + _o.StepUp || fm < f - _o.Drop || !Passable(cell, f, nc, fm)) continue;
                        float cost = g[n] + _o.Cell * (diagonal ? MathF.Sqrt(2) : 1) + Penalty(m) + MathF.Max(0, fm - f) * 0.5f;
                        if (cost >= g[m]) continue;
                        // Discs at both ends and halfway cover the whole width of a move (radius 1, cells 1 apart).
                        var half = (Centre(cell) + Centre(nc)) / 2;
                        if (!BodyClear(half.X, half.Y, MathF.Max(f, fm))) continue;
                        g[m] = cost;
                        came[m] = n;
                        open.Enqueue(m, cost + H(nc));
                    }
                }
            }
            if (goal < 0) return new NavPlan(null, UnreachableError);

            var path = new List<int>();
            for (int n = goal; n >= 0; n = came[n]) path.Add(n);
            path.Reverse();

            var kept = new List<int> { path[0] };
            int at = 0;
            while (at < path.Count - 1)
            {
                int next = path.Count - 1;
                while (next > at + 1 && !LineOk(path, at, next)) next--;
                kept.Add(path[next]);
                at = next;
            }

            var waypoints = new List<Vector3>();
            float length = 0;
            var prev = _from;
            foreach (int n in kept.Skip(1))
            {
                var c = Centre(_nodeCell[n]);
                var w = new Vector3(c.X, _nodeFloor[n] + hrp, c.Y);
                float leg = Horizontal(prev, w);
                int pieces = Math.Max(1, (int)MathF.Ceiling(leg / _o.MaxLeg));
                for (int p = 1; p < pieces; p++)
                {
                    var mid = Vector3.Lerp(prev, w, (float)p / pieces);
                    int mc = CellOf(mid.X, mid.Z);
                    int mn = NodeNear(mc, Lerp(prev.Y, w.Y, (float)p / pieces) - hrp, _o.StepUp, _o.StepUp);
                    waypoints.Add(mn >= 0 ? mid with { Y = _nodeFloor[mn] + hrp } : mid);
                }
                waypoints.Add(w);
                length += leg;
                prev = w;
            }
            return new NavPlan(waypoints, null, length);
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        /// <summary>
        /// Can the straight segment from path[a] to path[b] replace the nodes between them? Every 0.25 studs it must
        /// stand on a floor within a step of the last one, reachable without passing through a floor, with the body
        /// clear and at least the clearance of the nodes it replaces.
        /// </summary>
        private bool LineOk(List<int> path, int a, int b)
        {
            int need = int.MaxValue;
            for (int i = a; i <= b; i++) need = Math.Min(need, _wallDist[path[i]]);
            var pa = Centre(_nodeCell[path[a]]);
            var pb = Centre(_nodeCell[path[b]]);
            float len = Vector2.Distance(pa, pb);
            int node = path[a];
            for (float t = 0.25f; ; t += 0.25f)
            {
                var p = Vector2.Lerp(pa, pb, MathF.Min(t, len) / len);
                int cell = CellOf(p.X, p.Y);
                if (cell != _nodeCell[node])
                {
                    int n = NodeNear(cell, _nodeFloor[node], _o.StepUp, _o.StepUp);
                    if (n < 0 || _wallDist[n] < need || !Passable(_nodeCell[node], _nodeFloor[node], cell, _nodeFloor[n])) return false;
                    node = n;
                }
                if (!BodyClear(p.X, p.Y, _nodeFloor[node])) return false;
                if (t >= len) return node == path[b] || MathF.Abs(_nodeFloor[node] - _nodeFloor[path[b]]) <= 0.01f;
            }
        }
    }
}
