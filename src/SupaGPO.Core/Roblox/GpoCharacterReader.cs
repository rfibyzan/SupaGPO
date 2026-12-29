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
    private readonly Func<long> _now;

    /// <summary>How often the cached LocalPlayer is checked against the live game (teleport, rejoin).</summary>
    public const long StaleCheckMs = 1000;

    /// <summary>How often GUI calibration is tried again while the game is still loading its menus.</summary>
    public const long CalibrateRetryMs = 2000;

    private bool _visibleVerified, _enabledVerified;
    private long _calibrateAt;      // 0 = not tried yet for this player

    private long _players, _localPlayer, _character, _hrp, _dataModelSeen, _checkedAt;

    /// <summary>The cached Player is no longer the game's LocalPlayer: another DataModel, or Players points elsewhere.</summary>
    private bool IsStale()
    {
        if (_dataModel() != _dataModelSeen) return true;
        return _inst.Memory.Offsets.TryResolve("Player.LocalPlayer", out long lpOff)
            && _inst.Memory.TryReadPointer(_players + lpOff, out long lp) && lp != _localPlayer;
    }
    private string _lastState = string.Empty;

    public GpoCharacterReader(RobloxMemoryReader reader)
        : this(new RobloxInstances(reader), () => reader.IsAttached, reader.ReadDataModel, reader.ReadCurrentCamera) { }

    internal GpoCharacterReader(RobloxInstances instances, Func<bool> isAttached, Func<long> dataModel, Func<long> camera,
        Func<long>? now = null)
    {
        _inst = instances;
        _isAttached = isAttached;
        _dataModel = dataModel;
        _camera = camera;
        _now = now ?? (() => Environment.TickCount64);
    }

    public RobloxInstances Instances => _inst;

    /// <summary>HumanoidRootPart world position. Null when unavailable.</summary>
    public (double X, double Y, double Z)? Position { get; private set; }

    /// <summary>Normalized horizontal camera LookVector (X, Z). Null when unavailable.</summary>
    public (double X, double Z)? CameraLook { get; private set; }

    /// <summary>Camera LookVector including tilt (unit X, Y, Z). Null when unavailable.</summary>
    public (double X, double Y, double Z)? CameraLook3 { get; private set; }

    /// <summary>Camera world position. Null when unavailable.</summary>
    public (double X, double Y, double Z)? CameraPosition { get; private set; }

    /// <summary>
    /// The camera as yaw/pitch plus its distance to the HumanoidRootPart (the zoom). Null when the
    /// camera or the character cannot be read.
    /// </summary>
    public SupaGPO.Core.Fishing.CameraPose? CameraPose =>
        CameraLook3 is { } l && CameraPosition is { } c && Position is { } p
            ? SupaGPO.Core.Fishing.CameraPose.FromLook(l.X, l.Y, l.Z,
                Math.Sqrt((c.X - p.X) * (c.X - p.X) + (c.Y - p.Y) * (c.Y - p.Y) + (c.Z - p.Z) * (c.Z - p.Z)))
            : null;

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

            // A teleport or rejoin leaves the old Player in memory, where its pointer still looks valid: check the
            // cached one against the live game now and then (live 2026-12-03: "PlayerGui not found" until a restart).
            long t = _now();
            if (_localPlayer != 0 && t - _checkedAt >= StaleCheckMs)
            {
                _checkedAt = t;
                if (IsStale())
                {
                    AppLog.Line("[CHAR] LocalPlayer changed (teleport or rejoin) · re-resolving");
                    Reset();
                }
            }

            if (!RobloxInstances.IsValid(_localPlayer) || !RobloxInstances.IsValid(_players))
            {
                long dm = _dataModel();
                _dataModelSeen = dm;
                _checkedAt = t;
                _players = dm != 0 ? _inst.FindChildOfClass(dm, "Players") : 0;
                _localPlayer = _players != 0 && _inst.Memory.Offsets.TryResolve("Player.LocalPlayer", out long lpOff)
                    && _inst.Memory.TryReadPointer(_players + lpOff, out long lp) && RobloxInstances.IsValid(lp) ? lp : 0;
            }
            if (_localPlayer != 0 && !(_visibleVerified && _enabledVerified) && t >= _calibrateAt) CalibrateGui(t);

            // Character pointer changes on respawn: re-read every tick (one pointer read).
            long character = _localPlayer != 0 && _inst.Memory.Offsets.TryResolve("Player.ModelInstance", out long mo)
                && _inst.Memory.TryReadPointer(_localPlayer + mo, out long c) && RobloxInstances.IsValid(c) ? c : 0;
            if (character != _character) { _character = character; _hrp = 0; }
            if (_character != 0 && _hrp == 0) _hrp = _inst.FindChild(_character, "HumanoidRootPart");

            Position = _hrp != 0 && _inst.TryGetPartPosition(_hrp, out var p) ? (p.X, p.Y, p.Z) : null;
            if (Position is null) _hrp = 0;
            CharacterLook = _hrp != 0 && _inst.TryGetPartLook(_hrp, out var hl) ? Flatten(hl) : null;

            long cam = _camera();
            (float X, float Y, float Z) cl = default;
            bool hasLook = cam != 0 && _inst.TryGetCameraLook(cam, out cl);
            CameraLook = hasLook ? Flatten(cl) : null;
            CameraLook3 = hasLook ? Normalize(cl) : null;
            CameraPosition = cam != 0 && _inst.TryGetCameraPosition(cam, out var cp) ? (cp.X, cp.Y, cp.Z) : null;

            Report(_localPlayer == 0 ? "no LocalPlayer" : _character == 0 ? "no character" : Position is null ? "no HumanoidRootPart" : "ok");
        }
        catch (Exception ex)
        {
            AppLog.Error("Character reader", ex);
            Reset();
        }
    }

    /// <summary>
    /// Verifies the GUI offsets on the live PlayerGui. Right after joining or a teleport the PlayerGui is still empty,
    /// so a failed check is repeated until the menus are there; only the first failure is logged.
    /// </summary>
    private void CalibrateGui(long now)
    {
        bool first = _calibrateAt == 0;
        _calibrateAt = now + CalibrateRetryMs;
        long playerGui = _inst.FindChild(_localPlayer, "PlayerGui");
        if (!_visibleVerified)
        {
            _visibleVerified = playerGui != 0 && _inst.CalibrateGuiVisible(playerGui);
            if (_visibleVerified) AppLog.Line($"[GUI] {_inst.VisibleOffsetInfo}");
            else if (first) AppLog.Line("[GUI] could not verify GuiObject.Visible yet · trying again");
        }
        if (!_enabledVerified)
        {
            bool inFile = _inst.Memory.Offsets.TryResolve("GuiObject.ScreenGui_Enabled", out long en) && en > 0;
            _enabledVerified = inFile || playerGui != 0 && _inst.CalibrateScreenGuiEnabled(playerGui);
            if (_enabledVerified && !inFile)
                AppLog.Line($"[GUI] ScreenGui.Enabled {RobloxInstances.KnownScreenGuiEnabled} (verified on HUD/BackpackGui)");
            else if (!_enabledVerified && first)
                AppLog.Line("[GUI] ScreenGui.Enabled unknown yet: closed menus may still read as open · trying again");
        }
    }

    private static (double X, double Y, double Z)? Normalize((float X, float Y, float Z) v)
    {
        double len = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        return len > 1e-6 && double.IsFinite(len) ? (v.X / len, v.Y / len, v.Z / len) : null;
    }

    private static (double X, double Z)? Flatten((float X, float Y, float Z) v)
    {
        double len = Math.Sqrt(v.X * v.X + v.Z * v.Z);
        return len > 1e-6 ? (v.X / len, v.Z / len) : null;
    }

    /// <summary>Forget the resolved player, so the next refresh reads it again (also after an offsets change).</summary>
    public void Reset()
    {
        _players = _localPlayer = _character = _hrp = 0;
        _visibleVerified = _enabledVerified = false;
        _calibrateAt = 0;
        Position = null;
        CameraLook = null;
        CameraLook3 = null;
        CameraPosition = null;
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
