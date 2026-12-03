using System.Numerics;

namespace SupaGPO.Core.Navigation;

/// <summary>Character and grid numbers for <see cref="NavPathfinder"/>; distances in studs.</summary>
public sealed record NavOptions(float Cell = 1f, float Radius = 1f, float Height = 5f, float StepUp = 2f,
    float Drop = 8f, float ClearancePenalty = 2f, float GoalRadius = 3f, float GoalHeight = 3f,
    float MaxDistance = 400f, float Margin = 60f);

/// <summary>
/// The result of <see cref="NavPathfinder.Plan"/>: HRP positions to walk (empty when already there),
/// or the reason there is no path.
/// </summary>
public sealed record NavPlan(IReadOnlyList<Vector3>? Waypoints, string? Error, float Length = 0);

/// <summary>
/// Finds a walkable path over collidable parts: a grid of floors (tops of solid columns with room for the body),
/// A* that keeps away from walls and ledges, then string-pulled waypoints. No jumping, no terrain.
/// </summary>
public static class NavPathfinder
{
    public const string StartError = "Start is not on readable ground";
    public const string UnreachableError = "Destination is not reachable from here";

    private static readonly (int X, int Z)[] Dirs = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    public static NavPlan Plan(IReadOnlyList<WorldBox> world, Vector3 from, Vector3 to, NavOptions? options = null)
    {
        var o = options ?? new NavOptions();
        float distance = Horizontal(from, to);
        if (distance > o.MaxDistance) return new NavPlan(null, $"Too far ({distance:0} studs)");
        return new Grid(world, from, to, o).Solve();
    }

    private static float Horizontal(Vector3 a, Vector3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private sealed class Grid
    {
        private readonly NavOptions _o;
        private readonly Vector3 _from, _to;
        private readonly float _minX, _minZ;
        private readonly int _nx, _nz;
        private readonly List<(float Bottom, float Top)>[] _solids;
        private readonly int[] _nodeStart, _nodeCount;   // per cell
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
            BuildSolids(world);
            BuildNodes();
            BuildWallDistance();
        }

        private float CX(int i) => _minX + (i + 0.5f) * _o.Cell;
        private float CZ(int k) => _minZ + (k + 0.5f) * _o.Cell;
        private int CellOf(float x, float z)
        {
            int i = (int)MathF.Floor((x - _minX) / _o.Cell), k = (int)MathF.Floor((z - _minZ) / _o.Cell);
            return i < 0 || k < 0 || i >= _nx || k >= _nz ? -1 : k * _nx + i;
        }

        private void BuildSolids(IReadOnlyList<WorldBox> world)
        {
            var buckets = new List<int>?[_nx * _nz];
            for (int b = 0; b < world.Count; b++)
            {
                var (min, max) = world[b].FootprintXZ();
                int i0 = Math.Max(0, (int)MathF.Floor((min.X - _minX) / _o.Cell)), i1 = Math.Min(_nx - 1, (int)MathF.Floor((max.X - _minX) / _o.Cell));
                int k0 = Math.Max(0, (int)MathF.Floor((min.Y - _minZ) / _o.Cell)), k1 = Math.Min(_nz - 1, (int)MathF.Floor((max.Y - _minZ) / _o.Cell));
                for (int k = k0; k <= k1; k++)
                    for (int i = i0; i <= i1; i++)
                        (buckets[k * _nx + i] ??= new()).Add(b);
            }
            for (int c = 0; c < buckets.Length; c++)
            {
                var spans = new List<(float Bottom, float Top)>();
                if (buckets[c] is { } list)
                {
                    float x = CX(c % _nx), z = CZ(c / _nx);
                    foreach (int b in list)
                        if (world[b].VerticalSpan(x, z, out float lo, out float hi)) spans.Add((lo, hi));
                    spans.Sort((a, b) => a.Bottom.CompareTo(b.Bottom));
                    var merged = new List<(float Bottom, float Top)>();
                    foreach (var s in spans)
                    {
                        if (merged.Count > 0 && s.Bottom <= merged[^1].Top + 0.01f)
                            merged[^1] = (merged[^1].Bottom, MathF.Max(merged[^1].Top, s.Top));
                        else merged.Add(s);
                    }
                    spans = merged;
                }
                _solids[c] = spans;
            }
        }

        private static bool Overlaps(List<(float Bottom, float Top)> spans, float lo, float hi)
        {
            foreach (var (b, t) in spans) if (b < hi && t > lo) return true;
            return false;
        }

        private void BuildNodes()
        {
            int reach = (int)MathF.Floor(_o.Radius / _o.Cell + 1e-4f);
            var around = new List<(int, int)>();
            for (int dz = -reach; dz <= reach; dz++)
                for (int dx = -reach; dx <= reach; dx++)
                    if ((dx != 0 || dz != 0) && (dx * dx + dz * dz) * _o.Cell * _o.Cell <= _o.Radius * _o.Radius + 1e-4f)
                        around.Add((dx, dz));

            for (int c = 0; c < _solids.Length; c++)
            {
                _nodeStart[c] = _nodeCell.Count;
                var spans = _solids[c];
                int i = c % _nx, k = c / _nx;
                for (int s = 0; s < spans.Count; s++)
                {
                    float floor = spans[s].Top;
                    float ceiling = s + 1 < spans.Count ? spans[s + 1].Bottom : float.PositiveInfinity;
                    if (ceiling - floor < _o.Height) continue;
                    bool free = true;
                    foreach (var (dx, dz) in around)
                    {
                        int ni = i + dx, nk = k + dz;
                        if (ni < 0 || nk < 0 || ni >= _nx || nk >= _nz
                            || Overlaps(_solids[nk * _nx + ni], floor + _o.StepUp + 0.25f, floor + _o.Height)) { free = false; break; }
                    }
                    if (!free) continue;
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

            bool IsGoal(int n) =>
                Vector2.Distance(new Vector2(CX(_nodeCell[n] % _nx), CZ(_nodeCell[n] / _nx)), target) <= _o.GoalRadius
                && MathF.Abs(_nodeFloor[n] - goalFloor) <= _o.GoalHeight;

            int count = _nodeCell.Count;
            var g = new float[count];
            var came = new int[count];
            Array.Fill(g, float.MaxValue);
            Array.Fill(came, -1);
            var open = new PriorityQueue<int, float>();
            g[start] = 0;
            open.Enqueue(start, 0);
            int goal = -1;
            while (open.TryDequeue(out int n, out float pri))
            {
                if (IsGoal(n)) { goal = n; break; }
                int cell = _nodeCell[n];
                float f = _nodeFloor[n];
                foreach (var d in Dirs)
                {
                    int nc = Neighbor(cell, d);
                    if (nc < 0) continue;
                    bool diagonal = d.X != 0 && d.Z != 0;
                    if (diagonal && (NodeNear(Neighbor(cell, (d.X, 0)), f, _o.Drop, _o.StepUp) < 0
                                     || NodeNear(Neighbor(cell, (0, d.Z)), f, _o.Drop, _o.StepUp) < 0)) continue;
                    for (int m = _nodeStart[nc]; m < _nodeStart[nc] + _nodeCount[nc]; m++)
                    {
                        float fm = _nodeFloor[m];
                        if (fm > f + _o.StepUp || fm < f - _o.Drop) continue;
                        float cost = g[n] + _o.Cell * (diagonal ? MathF.Sqrt(2) : 1) + Penalty(m) + MathF.Max(0, fm - f) * 0.5f;
                        if (cost >= g[m]) continue;
                        g[m] = cost;
                        came[m] = n;
                        float h = MathF.Max(0, Vector2.Distance(new Vector2(CX(nc % _nx), CZ(nc / _nx)), target) - _o.GoalRadius);
                        open.Enqueue(m, cost + h);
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
                var w = new Vector3(CX(_nodeCell[n] % _nx), _nodeFloor[n] + hrp, CZ(_nodeCell[n] / _nx));
                length += Horizontal(prev, w);
                waypoints.Add(w);
                prev = w;
            }
            return new NavPlan(waypoints, null, length);
        }

        /// <summary>
        /// Can the straight segment from path[a] to path[b] replace the nodes between them? Every 0.5 studs it must
        /// stand on a floor within a step of the last one, with at least the clearance of the nodes it replaces.
        /// </summary>
        private bool LineOk(List<int> path, int a, int b)
        {
            int need = int.MaxValue;
            for (int i = a; i <= b; i++) need = Math.Min(need, _wallDist[path[i]]);
            float ax = CX(_nodeCell[path[a]] % _nx), az = CZ(_nodeCell[path[a]] / _nx);
            float bx = CX(_nodeCell[path[b]] % _nx), bz = CZ(_nodeCell[path[b]] / _nx);
            float len = MathF.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            float floor = _nodeFloor[path[a]];
            for (float t = 0.5f; ; t += 0.5f)
            {
                float u = MathF.Min(t, len) / len;
                int n = NodeNear(CellOf(ax + (bx - ax) * u, az + (bz - az) * u), floor, _o.StepUp, _o.StepUp);
                if (n < 0 || _wallDist[n] < need) return false;
                floor = _nodeFloor[n];
                if (t >= len) return n == path[b] || MathF.Abs(floor - _nodeFloor[path[b]]) <= 0.01f;
            }
        }
    }
}
