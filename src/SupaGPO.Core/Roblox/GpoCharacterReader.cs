using SupaGPO.Core.Diagnostics;

namespace SupaGPO.Core.Roblox;

/// <summary>
/// Character position (HumanoidRootPart) and camera look for navigation.
/// Chain: DataModel → Players (class) → +Player.LocalPlayer → +Player.ModelInstance (character)
/// → child "HumanoidRootPart" → BasePart.Primitive → Primitive.Position / Primitive.Rotation.
/// Camera: Workspace.CurrentCamera → Camera.Rotation (LookVector = -Z column).
/// </summary>
public sealed class GpoCharacterReader
{
    private readonly RobloxInstances _inst;
    private readonly Func<bool> _isAttached;
    private readonly Func<long> _dataModel;
    private readonly Func<long> _camera;

    private long _players, _localPlayer, _character, _hrp;
    private string _lastState = string.Empty;

    public GpoCharacterReader(RobloxMemoryReader reader)
        : this(new RobloxInstances(reader), () => reader.IsAttached, reader.ReadDataModel, reader.ReadCurrentCamera) { }

    internal GpoCharacterReader(RobloxInstances instances, Func<bool> isAttached, Func<long> dataModel, Func<long> camera)
    {
        _inst = instances;
        _isAttached = isAttached;
        _dataModel = dataModel;
        _camera = camera;
    }

    public RobloxInstances Instances => _inst;

    /// <summary>HumanoidRootPart world position. Null when unavailable.</summary>
    public (double X, double Y, double Z)? Position { get; private set; }

    /// <summary>Normalized horizontal camera LookVector (X, Z). Null when unavailable.</summary>
    public (double X, double Z)? CameraLook { get; private set; }

    /// <summary>Normalized horizontal character LookVector (X, Z). Null when unavailable.</summary>
    public (double X, double Z)? CharacterLook { get; private set; }

    public bool HasData => Position is not null;

    /// <summary>Current LocalPlayer instance (0 when unresolved).</summary>
    public long LocalPlayer => _localPlayer;

    /// <summary>Current character model (0 when unresolved, e.g. while respawning).</summary>
    public long Character => _character;

    public void Refresh()
    {
        try
        {
            if (!_isAttached()) { Reset(); Report("detached"); return; }

            if (!RobloxInstances.IsValid(_localPlayer) || !RobloxInstances.IsValid(_players))
            {
                long dm = _dataModel();
                _players = dm != 0 ? _inst.FindChildOfClass(dm, "Players") : 0;
                _localPlayer = _players != 0 && _inst.Memory.Offsets.TryResolve("Player.LocalPlayer", out long lpOff)
                    && _inst.Memory.TryReadPointer(_players + lpOff, out long lp) && RobloxInstances.IsValid(lp) ? lp : 0;
            }

            // Character pointer changes on respawn: re-read every tick (one pointer read).
            long character = _localPlayer != 0 && _inst.Memory.Offsets.TryResolve("Player.ModelInstance", out long mo)
                && _inst.Memory.TryReadPointer(_localPlayer + mo, out long c) && RobloxInstances.IsValid(c) ? c : 0;
            if (character != _character) { _character = character; _hrp = 0; }
            if (_character != 0 && _hrp == 0) _hrp = _inst.FindChild(_character, "HumanoidRootPart");

            Position = _hrp != 0 && _inst.TryGetPartPosition(_hrp, out var p) ? (p.X, p.Y, p.Z) : null;
            if (Position is null) _hrp = 0;
            CharacterLook = _hrp != 0 && _inst.TryGetPartLook(_hrp, out var hl) ? Flatten(hl) : null;

            long cam = _camera();
            CameraLook = cam != 0 && _inst.TryGetCameraLook(cam, out var cl) ? Flatten(cl) : null;

            Report(_localPlayer == 0 ? "no LocalPlayer" : _character == 0 ? "no character" : Position is null ? "no HumanoidRootPart" : "ok");
        }
        catch (Exception ex)
        {
            AppLog.Error("Character reader", ex);
            Reset();
        }
    }

    private static (double X, double Z)? Flatten((float X, float Y, float Z) v)
    {
        double len = Math.Sqrt(v.X * v.X + v.Z * v.Z);
        return len > 1e-6 ? (v.X / len, v.Z / len) : null;
    }

    private void Reset()
    {
        _players = _localPlayer = _character = _hrp = 0;
        Position = null;
        CameraLook = null;
        CharacterLook = null;
    }

    /// <summary>Logs only when the resolution state changes (no per-tick spam).</summary>
    private void Report(string state)
    {
        if (state == _lastState) return;
        _lastState = state;
        AppLog.Line($"[CHAR] {state}");
    }
}
