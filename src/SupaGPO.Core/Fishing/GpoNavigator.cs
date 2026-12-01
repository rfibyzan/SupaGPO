using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using SupaGPO.Core.Diagnostics;
using SupaGPO.Core.Input;
using SupaGPO.Core.Roblox;

namespace SupaGPO.Core.Fishing;

public enum NavSteeringMode
{
    MouseRightDrag,
    KeyboardAD
}

public sealed class GpoNavigationSettings
{
    public Vector3 FishingSpot { get; set; }
    public float FishingYaw { get; set; }
    public bool HasFishingSpot { get; set; }

    public Vector3 CommonBaitSpot { get; set; }
    public bool HasCommonBaitSpot { get; set; }

    public Vector3 SellFishSpot { get; set; }
    public bool HasSellFishSpot { get; set; }

    public Vector3 CraftBaitSpot { get; set; }
    public bool HasCraftBaitSpot { get; set; }

    public float ArrivalRadius { get; set; } = 3.5f;
    public float WaypointRadius { get; set; } = 4.0f;
    public float AngleDeadzoneRad { get; set; } = 0.08f;
    public float MouseSensitivity { get; set; } = 400.0f;
    public int MaxMouseDeltaPx { get; set; } = 55;
    public int TickIntervalMs { get; set; } = 35;

    public float MinProgressStuds { get; set; } = 1.0f;
    public double StuckJumpThresholdSec { get; set; } = 1.6;
    public double StuckSidestepThresholdSec { get; set; } = 3.2;
    public double MaxWalkTimeoutSec { get; set; } = 45.0;

    public NavSteeringMode SteeringMode { get; set; } = NavSteeringMode.MouseRightDrag;
}

public sealed class GpoPathPlanner
{
    public sealed record NavNode(int Id, string Name, Vector3 Position);

    private readonly List<NavNode> _nodes = new();
    private readonly Dictionary<int, List<int>> _edges = new();

    public IReadOnlyList<NavNode> Nodes => _nodes;

    public int AddNode(string name, Vector3 position)
    {
        int id = _nodes.Count;
        _nodes.Add(new NavNode(id, name, position));
        _edges[id] = new List<int>();
        return id;
    }

    public void ConnectBidirectional(int nodeA, int nodeB)
    {
        if (!_edges.ContainsKey(nodeA) || !_edges.ContainsKey(nodeB)) return;
        if (!_edges[nodeA].Contains(nodeB)) _edges[nodeA].Add(nodeB);
        if (!_edges[nodeB].Contains(nodeA)) _edges[nodeB].Add(nodeA);
    }

    public void Clear()
    {
        _nodes.Clear();
        _edges.Clear();
    }

    public IReadOnlyList<Vector3> PlanRoute(Vector3 currentPos, Vector3 targetPos, float directThreshold = 18.0f)
    {
        float directDist = HorizontalDistance(currentPos, targetPos);
        if (_nodes.Count == 0 || directDist <= directThreshold)
            return new[] { targetPos };

        int startId = FindNearestNodeId(currentPos);
        int goalId = FindNearestNodeId(targetPos);

        if (startId < 0 || goalId < 0 || startId == goalId)
            return new[] { targetPos };

        var dist = new Dictionary<int, float>();
        var prev = new Dictionary<int, int>();
        var unvisited = new HashSet<int>();

        foreach (var node in _nodes)
        {
            dist[node.Id] = float.PositiveInfinity;
            unvisited.Add(node.Id);
        }
        dist[startId] = 0f;

        while (unvisited.Count > 0)
        {
            int u = -1;
            float best = float.PositiveInfinity;
            foreach (int id in unvisited)
            {
                if (dist[id] < best)
                {
                    best = dist[id];
                    u = id;
                }
            }

            if (u == -1 || u == goalId || float.IsPositiveInfinity(best))
                break;

            unvisited.Remove(u);

            foreach (int v in _edges[u])
            {
                if (!unvisited.Contains(v)) continue;
                float alt = dist[u] + HorizontalDistance(_nodes[u].Position, _nodes[v].Position);
                if (alt < dist[v])
                {
                    dist[v] = alt;
                    prev[v] = u;
                }
            }
        }

        if (!prev.ContainsKey(goalId) && startId != goalId)
            return new[] { targetPos };

        var path = new List<Vector3>();
        int curr = goalId;
        var stack = new Stack<Vector3>();
        while (true)
        {
            stack.Push(_nodes[curr].Position);
            if (curr == startId) break;
            if (!prev.TryGetValue(curr, out curr)) break;
        }

        while (stack.Count > 0)
            path.Add(stack.Pop());

        path.Add(targetPos);
        return path;
    }

    private int FindNearestNodeId(Vector3 pos)
    {
        int bestId = -1;
        float bestDist = float.PositiveInfinity;
        foreach (var node in _nodes)
        {
            float d = HorizontalDistance(pos, node.Position);
            if (d < bestDist)
            {
                bestDist = d;
                bestId = node.Id;
            }
        }
        return bestId;
    }

    public static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        float dx = b.X - a.X;
        float dz = b.Z - a.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }
}

public interface INavInputBackend
{
    void KeyDown(ushort virtualKey);
    void KeyUp(ushort virtualKey);
    void MoveMouseRelative(int dx, int dy);
    void RightMouseDown();
    void RightMouseUp();
}

public sealed class Win32NavInputBackend : INavInputBackend
{
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;

    private readonly IInput? _wrappedInput;

    public Win32NavInputBackend(IInput? wrappedInput = null)
    {
        _wrappedInput = wrappedInput;
    }

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);

    public void KeyDown(ushort virtualKey)
    {
        if (_wrappedInput != null) _wrappedInput.KeyDown(virtualKey);
        else keybd_event((byte)virtualKey, 0, 0, UIntPtr.Zero);
    }

    public void KeyUp(ushort virtualKey)
    {
        if (_wrappedInput != null) _wrappedInput.KeyUp(virtualKey);
        else keybd_event((byte)virtualKey, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    public void MoveMouseRelative(int dx, int dy) => mouse_event(MOUSEEVENTF_MOVE, dx, dy, 0, UIntPtr.Zero);

    public void RightMouseDown()
    {
        if (_wrappedInput != null) _wrappedInput.RightDown();
        else mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, UIntPtr.Zero);
    }

    public void RightMouseUp()
    {
        if (_wrappedInput != null) _wrappedInput.RightUp();
        else mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, UIntPtr.Zero);
    }
}

/// <summary>
/// Navigator utama SupaGPO (adaptasi Navigator.cs & FarmMachine.Walk.cs dari SupaZero).
/// Mendukung metode tick sinkron (WalkTo, Update, ReleaseAll) untuk BaitRefillController
/// maupun metode asinkron untuk GpoSupplyCycleRunner.
/// </summary>
public sealed class GpoNavigator
{
    public const ushort VK_W = 0x57;
    public const ushort VK_A = 0x41;
    public const ushort VK_S = 0x53;
    public const ushort VK_D = 0x44;
    public const ushort VK_E = 0x45;
    public const ushort VK_SPACE = 0x20;

    private readonly INavInputBackend _input;
    private readonly GpoCharacterReader? _characterReader;
    private readonly Func<Vector3?> _getPosition;
    private readonly Func<float?> _getYaw;
    private readonly Func<string?, bool> _isPromptVisible;
    private readonly GpoNavigationSettings _settings;
    private readonly GpoPathPlanner _pathPlanner;

    // State untuk Tick-based Navigation (dipakai oleh BaitRefillController)
    private double _targetX;
    private double _targetZ;
    private double _arriveRadius = 3.5;
    private (double X, double Z) _lastProgressPos;
    private long _lastProgressTick;
    private bool _sidestepRight = true;

    public bool IsWalking { get; private set; }
    public bool Arrived { get; private set; }
    public (double X, double Z) Target => (_targetX, _targetZ);

    public GpoNavigationSettings Settings => _settings;
    public GpoPathPlanner PathPlanner => _pathPlanner;

    // Konstruktor untuk RuntimeHost / GpoFishingMacro (IInput + GpoCharacterReader)
    public GpoNavigator(
        IInput input,
        GpoCharacterReader? characterReader = null,
        GpoNavigationSettings? settings = null,
        GpoPathPlanner? pathPlanner = null)
    {
        _characterReader = characterReader;
        _input = new Win32NavInputBackend(input);
        _settings = settings ?? new GpoNavigationSettings { SteeringMode = NavSteeringMode.KeyboardAD };
        _pathPlanner = pathPlanner ?? new GpoPathPlanner();
        _getPosition = ReadPositionFromCharacterReader;
        _getYaw = ReadYawFromCharacterReader;
        _isPromptVisible = _ => false;
    }

    public GpoNavigator(
        GpoCharacterReader characterReader,
        IInput input,
        GpoNavigationSettings? settings = null,
        GpoPathPlanner? pathPlanner = null)
        : this(input, characterReader, settings, pathPlanner)
    {
    }

    // Konstruktor untuk IFishingSensors + INavInputBackend
    public GpoNavigator(
        IFishingSensors sensors,
        INavInputBackend? inputBackend = null,
        GpoNavigationSettings? settings = null,
        GpoPathPlanner? pathPlanner = null)
        : this(
            getPosition: () => sensors.GetCharacterPosition(),
            getYaw: () => sensors.GetCharacterYaw(),
            isPromptVisible: kw => sensors.IsProximityPromptVisible(kw),
            inputBackend: inputBackend,
            settings: settings,
            pathPlanner: pathPlanner)
    {
    }

    public GpoNavigator(
        INavInputBackend inputBackend,
        IFishingSensors sensors,
        GpoNavigationSettings? settings = null,
        GpoPathPlanner? pathPlanner = null)
        : this(sensors, inputBackend, settings, pathPlanner)
    {
    }

    // Konstruktor delegasi penuh
    public GpoNavigator(
        Func<Vector3?> getPosition,
        Func<float?>? getYaw = null,
        Func<string?, bool>? isPromptVisible = null,
        INavInputBackend? inputBackend = null,
        GpoNavigationSettings? settings = null,
        GpoPathPlanner? pathPlanner = null)
    {
        _getPosition = getPosition ?? throw new ArgumentNullException(nameof(getPosition));
        _getYaw = getYaw ?? (() => null);
        _isPromptVisible = isPromptVisible ?? (_ => false);
        _input = inputBackend ?? new Win32NavInputBackend();
        _settings = settings ?? new GpoNavigationSettings();
        _pathPlanner = pathPlanner ?? new GpoPathPlanner();
    }

    private Vector3? ReadPositionFromCharacterReader()
    {
        if (_characterReader?.Position is { } p)
            return new Vector3((float)p.X, (float)p.Y, (float)p.Z);
        return null;
    }

    private float? ReadYawFromCharacterReader()
    {
        if (_characterReader?.CameraLook is { } look)
            return MathF.Atan2((float)look.X, (float)look.Z);
        return null;
    }

    /// <summary>
    /// Menentukan titik target jalan (X, Z) untuk mode tick sinkron pada BaitRefillController.
    /// </summary>
    public void WalkTo(double targetX, double targetZ, double arriveRadius = 3.5)
    {
        bool targetChanged = Math.Abs(_targetX - targetX) > 0.01 || Math.Abs(_targetZ - targetZ) > 0.01;
        _targetX = targetX;
        _targetZ = targetZ;
        _arriveRadius = arriveRadius;
        IsWalking = true;
        Arrived = false;

        if (targetChanged)
            _lastProgressTick = 0;
    }

    /// <summary>
    /// Mengeksekusi satu langkah (tick) navigasi menuju target yang diset oleh WalkTo.
    /// Mengembalikan true jika karakter sudah berada dalam arriveRadius.
    /// </summary>
    public bool Update(long now = 0)
    {
        if (now == 0) now = Environment.TickCount64;

        _characterReader?.Refresh();

        Vector3? posVec = _getPosition();
        if (posVec == null)
            return false;

        double curX = posVec.Value.X;
        double curZ = posVec.Value.Z;

        double dx = _targetX - curX;
        double dz = _targetZ - curZ;
        double dist = Math.Sqrt(dx * dx + dz * dz);

        if (dist <= _arriveRadius)
        {
            ReleaseAll();
            IsWalking = false;
            Arrived = true;
            return true;
        }

        // Hitung selisih sudut antara arah hadap/kamera dan vektor menuju target
        if (_characterReader?.CameraLook is { } camLook)
        {
            double dirX = dx / dist;
            double dirZ = dz / dist;
            double cross = camLook.X * dirZ - camLook.Z * dirX;
            double dot = camLook.X * dirX + camLook.Z * dirZ;
            float angleDiff = (float)Math.Atan2(cross, dot);
            ApplySteering(angleDiff);
        }
        else
        {
            float? currentYaw = _getYaw();
            if (currentYaw.HasValue)
            {
                float targetYaw = MathF.Atan2((float)dx, (float)dz);
                float angleDiff = NormalizeAngle(targetYaw - currentYaw.Value);
                ApplySteering(angleDiff);
            }
        }

        // Tahan tombol W untuk maju
        _input.KeyDown(VK_W);

        // Anti-Stuck Watchdog (lompat atau sidestep jika tersangkut objek)
        if (_lastProgressTick == 0)
        {
            _lastProgressPos = (curX, curZ);
            _lastProgressTick = now;
        }
        else
        {
            double movedX = curX - _lastProgressPos.X;
            double movedZ = curZ - _lastProgressPos.Z;
            double moved = Math.Sqrt(movedX * movedX + movedZ * movedZ);
            double stuckSec = (now - _lastProgressTick) / 1000.0;

            if (moved >= _settings.MinProgressStuds)
            {
                _lastProgressPos = (curX, curZ);
                _lastProgressTick = now;
                _input.KeyUp(VK_SPACE);
            }
            else if (stuckSec >= _settings.StuckSidestepThresholdSec)
            {
                ushort strafeKey = _sidestepRight ? VK_D : VK_A;
                _sidestepRight = !_sidestepRight;
                _input.KeyDown(strafeKey);
                _input.KeyDown(VK_SPACE);
                _lastProgressTick = now;
            }
            else if (stuckSec >= _settings.StuckJumpThresholdSec)
            {
                _input.KeyDown(VK_SPACE);
            }
        }

        return false;
    }

    /// <summary>
    /// Melepas seluruh tombol pergerakan dan mouse (dipanggil oleh BaitRefillController).
    /// </summary>
    public void ReleaseAll()
    {
        IsWalking = false;
        _lastProgressTick = 0;
        ReleaseAllMovementKeys();
    }

    public void ReleaseAllMovementKeys()
    {
        _input.KeyUp(VK_W);
        _input.KeyUp(VK_A);
        _input.KeyUp(VK_S);
        _input.KeyUp(VK_D);
        _input.KeyUp(VK_SPACE);
        if (_settings.SteeringMode == NavSteeringMode.MouseRightDrag)
            _input.RightMouseUp();
    }

    public async Task<bool> EnsurePromptOrNavigateAsync(
        Vector3 targetPos,
        string? promptKeyword = null,
        CancellationToken ct = default)
    {
        if (_isPromptVisible(promptKeyword))
            return true;

        Vector3? startPos = _getPosition();
        if (startPos == null)
            return false;

        IReadOnlyList<Vector3> route = _pathPlanner.PlanRoute(startPos.Value, targetPos);

        for (int i = 0; i < route.Count; i++)
        {
            bool isFinalTarget = (i == route.Count - 1);
            float radius = isFinalTarget ? _settings.ArrivalRadius : _settings.WaypointRadius;

            bool reached = await WalkToPointAsync(
                route[i],
                radius,
                stopWhenPromptVisible: isFinalTarget,
                promptKeyword: promptKeyword,
                ct: ct);

            if (!reached)
                return false;
        }

        return true;
    }

    public async Task<bool> EnsurePromptOrWalkToAsync(
        Vector3 targetPos,
        IEnumerable<Vector3>? waypoints,
        float arrivalRadius,
        string? promptKeyword,
        CancellationToken ct = default)
    {
        if (_isPromptVisible(promptKeyword))
            return true;

        if (waypoints != null)
        {
            foreach (var wp in waypoints)
            {
                if (!await WalkToPointAsync(wp, arrivalRadius, stopWhenPromptVisible: false, promptKeyword: promptKeyword, ct: ct))
                    return false;
            }
        }

        return await WalkToPointAsync(targetPos, arrivalRadius, stopWhenPromptVisible: true, promptKeyword: promptKeyword, ct: ct);
    }

    public Task<bool> WalkToAsync(
        Vector3 target,
        float arrivalRadius = 3.5f,
        bool stopIfPromptVisible = false,
        string? promptFilter = null,
        CancellationToken ct = default)
        => WalkToPointAsync(target, arrivalRadius, stopIfPromptVisible, promptFilter, ct);

    public async Task<bool> WalkToPointAsync(
        Vector3 target,
        float? customArrivalRadius = null,
        bool stopWhenPromptVisible = false,
        string? promptKeyword = null,
        CancellationToken ct = default)
    {
        float arrivalRadius = customArrivalRadius ?? _settings.ArrivalRadius;
        Vector3? initialPos = _getPosition();
        if (initialPos == null) return false;

        Vector3 lastProgressPos = initialPos.Value;
        DateTime startTime = DateTime.UtcNow;
        DateTime lastProgressTime = startTime;
        bool sidestepRight = true;

        try
        {
            if (_settings.SteeringMode == NavSteeringMode.MouseRightDrag)
            {
                _input.RightMouseDown();
                await Task.Delay(10, ct);
            }

            while (!ct.IsCancellationRequested)
            {
                if (stopWhenPromptVisible && _isPromptVisible(promptKeyword))
                    return true;

                Vector3? currentPos = _getPosition();
                if (currentPos == null) return false;

                float distance = GpoPathPlanner.HorizontalDistance(currentPos.Value, target);
                if (distance <= arrivalRadius)
                    return true;

                if ((DateTime.UtcNow - startTime).TotalSeconds > _settings.MaxWalkTimeoutSec)
                    return false;

                float? currentYaw = _getYaw();
                if (currentYaw.HasValue)
                {
                    float targetYaw = CalculateTargetYaw(currentPos.Value, target);
                    float angleDiff = NormalizeAngle(targetYaw - currentYaw.Value);
                    ApplySteering(angleDiff);
                }

                _input.KeyDown(VK_W);

                float moved = GpoPathPlanner.HorizontalDistance(lastProgressPos, currentPos.Value);
                double stuckSeconds = (DateTime.UtcNow - lastProgressTime).TotalSeconds;

                if (moved >= _settings.MinProgressStuds)
                {
                    lastProgressPos = currentPos.Value;
                    lastProgressTime = DateTime.UtcNow;
                }
                else if (stuckSeconds >= _settings.StuckSidestepThresholdSec)
                {
                    ushort strafeKey = sidestepRight ? VK_D : VK_A;
                    sidestepRight = !sidestepRight;

                    _input.KeyDown(strafeKey);
                    _input.KeyDown(VK_SPACE);
                    await Task.Delay(180, ct);
                    _input.KeyUp(VK_SPACE);
                    _input.KeyUp(strafeKey);

                    lastProgressTime = DateTime.UtcNow;
                }
                else if (stuckSeconds >= _settings.StuckJumpThresholdSec)
                {
                    _input.KeyDown(VK_SPACE);
                    await Task.Delay(60, ct);
                    _input.KeyUp(VK_SPACE);
                }

                await Task.Delay(Math.Max(1, _settings.TickIntervalMs), ct);
            }
        }
        finally
        {
            ReleaseAllMovementKeys();
        }

        return false;
    }

    public async Task<bool> FaceYawAsync(float targetYaw, int maxIterations = 35, CancellationToken ct = default)
    {
        try
        {
            if (_settings.SteeringMode == NavSteeringMode.MouseRightDrag)
            {
                _input.RightMouseDown();
                await Task.Delay(10, ct);
            }

            for (int i = 0; i < maxIterations && !ct.IsCancellationRequested; i++)
            {
                float? currentYaw = _getYaw();
                if (!currentYaw.HasValue) return false;

                float diff = NormalizeAngle(targetYaw - currentYaw.Value);
                if (MathF.Abs(diff) <= _settings.AngleDeadzoneRad)
                    return true;

                ApplySteering(diff);
                await Task.Delay(Math.Max(1, _settings.TickIntervalMs), ct);
            }

            return true;
        }
        finally
        {
            ReleaseAllMovementKeys();
        }
    }

    private void ApplySteering(float angleDiff)
    {
        if (_settings.SteeringMode == NavSteeringMode.MouseRightDrag)
        {
            if (MathF.Abs(angleDiff) > _settings.AngleDeadzoneRad)
            {
                int deltaPx = (int)MathF.Round(angleDiff * _settings.MouseSensitivity);
                deltaPx = Math.Clamp(deltaPx, -_settings.MaxMouseDeltaPx, _settings.MaxMouseDeltaPx);
                if (deltaPx != 0)
                    _input.MoveMouseRelative(deltaPx, 0);
            }
        }
        else
        {
            if (angleDiff > _settings.AngleDeadzoneRad)
            {
                _input.KeyDown(VK_D);
                _input.KeyUp(VK_A);
            }
            else if (angleDiff < -_settings.AngleDeadzoneRad)
            {
                _input.KeyDown(VK_A);
                _input.KeyUp(VK_D);
            }
            else
            {
                _input.KeyUp(VK_A);
                _input.KeyUp(VK_D);
            }
        }
    }

    public static float CalculateTargetYaw(Vector3 from, Vector3 to)
    {
        float dx = to.X - from.X;
        float dz = to.Z - from.Z;
        return MathF.Atan2(dx, dz);
    }

    public static float NormalizeAngle(float angle)
    {
        while (angle > MathF.PI) angle -= 2f * MathF.PI;
        while (angle < -MathF.PI) angle += 2f * MathF.PI;
        return angle;
    }
}

/// <summary>
/// Orkestrator siklus penuh SupaGPO:
/// 1. Set Lokasi Mancing -> 2. Beli Common Bait -> 3. Jual Ikan -> 4. Craft Legendary Bait -> 5. Kembali Mancing.
/// </summary>
public sealed class GpoSupplyCycleRunner
{
    private readonly GpoNavigator _navigator;
    private readonly Func<Vector3?> _getPosition;
    private readonly Func<float?> _getYaw;
    private readonly Func<Task>? _onBuyCommonBaitInteract;
    private readonly Func<Task>? _onSellFishInteract;
    private readonly Func<Task>? _onCraftLegendaryBaitInteract;

    public GpoSupplyCycleRunner(
        GpoNavigator navigator,
        Func<Vector3?> getPosition,
        Func<float?>? getYaw = null,
        Func<Task>? onBuyCommonBaitInteract = null,
        Func<Task>? onSellFishInteract = null,
        Func<Task>? onCraftLegendaryBaitInteract = null)
    {
        _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        _getPosition = getPosition ?? throw new ArgumentNullException(nameof(getPosition));
        _getYaw = getYaw ?? (() => 0f);
        _onBuyCommonBaitInteract = onBuyCommonBaitInteract;
        _onSellFishInteract = onSellFishInteract;
        _onCraftLegendaryBaitInteract = onCraftLegendaryBaitInteract;
    }

    public bool SetCurrentLocationAsFishingSpot()
    {
        Vector3? pos = _getPosition();
        if (pos == null) return false;

        _navigator.Settings.FishingSpot = pos.Value;
        _navigator.Settings.FishingYaw = _getYaw() ?? 0f;
        _navigator.Settings.HasFishingSpot = true;
        return true;
    }

    public bool SetCommonBaitLocation(Vector3 pos)
    {
        _navigator.Settings.CommonBaitSpot = pos;
        _navigator.Settings.HasCommonBaitSpot = true;
        BaitShopPositions.DefaultRoute.CommonBaitSpot = pos;
        BaitShopPositions.DefaultRoute.HasCommonBaitSpot = true;
        return true;
    }

    public bool SetSellFishLocation(Vector3 pos)
    {
        _navigator.Settings.SellFishSpot = pos;
        _navigator.Settings.HasSellFishSpot = true;
        BaitShopPositions.DefaultRoute.SellFishSpot = pos;
        BaitShopPositions.DefaultRoute.HasSellFishSpot = true;
        return true;
    }

    public bool SetCraftBaitLocation(Vector3 pos)
    {
        _navigator.Settings.CraftBaitSpot = pos;
        _navigator.Settings.HasCraftBaitSpot = true;
        BaitShopPositions.DefaultRoute.CraftBaitSpot = pos;
        BaitShopPositions.DefaultRoute.HasCraftBaitSpot = true;
        return true;
    }

    public async Task<bool> RunCycleAsync(
        bool buyCommonBait,
        bool sellFish,
        bool craftLegendaryBait,
        CancellationToken ct = default)
    {
        if (!_navigator.Settings.HasFishingSpot)
        {
            if (!SetCurrentLocationAsFishingSpot())
                return false;
        }

        // 1. Beli Common Bait (Cek ProximityPrompt dulu; jika belum terdeteksi, jalan mendekati penjual)
        if (buyCommonBait && _navigator.Settings.HasCommonBaitSpot)
        {
            bool ready = await _navigator.EnsurePromptOrNavigateAsync(
                _navigator.Settings.CommonBaitSpot,
                promptKeyword: "Bait",
                ct: ct);
            if (!ready) return false;

            if (_onBuyCommonBaitInteract != null)
                await _onBuyCommonBaitInteract();
        }

        // 2. Lokasi Jual Ikan
        if (sellFish && _navigator.Settings.HasSellFishSpot)
        {
            bool ready = await _navigator.EnsurePromptOrNavigateAsync(
                _navigator.Settings.SellFishSpot,
                promptKeyword: "Sell",
                ct: ct);
            if (!ready) return false;

            if (_onSellFishInteract != null)
                await _onSellFishInteract();
        }

        // 3. Lokasi Craft Legendary Bait
        if (craftLegendaryBait && _navigator.Settings.HasCraftBaitSpot)
        {
            bool ready = await _navigator.EnsurePromptOrNavigateAsync(
                _navigator.Settings.CraftBaitSpot,
                promptKeyword: "Craft",
                ct: ct);
            if (!ready) return false;

            if (_onCraftLegendaryBaitInteract != null)
                await _onCraftLegendaryBaitInteract();
        }

        // 4. Kembali ke Lokasi Awal Mancing
        Vector3? currentPos = _getPosition();
        if (currentPos != null)
        {
            float distFromFishingSpot = GpoPathPlanner.HorizontalDistance(
                currentPos.Value,
                _navigator.Settings.FishingSpot);

            if (distFromFishingSpot > _navigator.Settings.ArrivalRadius)
            {
                IReadOnlyList<Vector3> returnRoute = _navigator.PathPlanner.PlanRoute(
                    currentPos.Value,
                    _navigator.Settings.FishingSpot);

                for (int i = 0; i < returnRoute.Count; i++)
                {
                    bool isLast = (i == returnRoute.Count - 1);
                    float radius = isLast ? _navigator.Settings.ArrivalRadius : _navigator.Settings.WaypointRadius;
                    if (!await _navigator.WalkToPointAsync(returnRoute[i], radius, false, null, ct))
                        return false;
                }
            }

            await _navigator.FaceYawAsync(_navigator.Settings.FishingYaw, ct: ct);
        }

        return true;
    }
}