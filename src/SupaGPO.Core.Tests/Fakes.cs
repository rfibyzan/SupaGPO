using SupaGPO.Core.Fishing;
using SupaGPO.Core.Input;

namespace SupaGPO.Core.Tests;

public sealed class FakeInput : IInput
{
    public bool LeftHeld { get; private set; }
    public long LeftDownSince { get; private set; }
    public readonly HashSet<ushort> HeldKeys = new();
    public readonly List<string> Calls = new();

    public bool IsProcessForeground(uint pid) => true;
    public void LeftDown() { Calls.Add("LeftDown"); LeftHeld = true; LeftDownSince = Environment.TickCount64; }
    public void LeftUp() { Calls.Add("LeftUp"); LeftHeld = false; LeftDownSince = 0; }
    public void RightDown() => Calls.Add("RightDown");
    public void RightUp() => Calls.Add("RightUp");
    public void ReleaseAllButtons() { Calls.Add("ReleaseAll"); LeftHeld = false; LeftDownSince = 0; ReleaseAllKeys(); }
    public void TapKey(ushort vk, bool extended = false) => Calls.Add($"TapKey{vk}");
    public bool ClickAtClientPoint(nint hwnd, int x, int y) { Calls.Add("ClickClient"); return true; }

    public void KeyDown(ushort virtualKey, bool extended = false) { HeldKeys.Add(virtualKey); Calls.Add($"KeyDown{virtualKey}"); }
    public void KeyUp(ushort virtualKey, bool extended = false) { HeldKeys.Remove(virtualKey); Calls.Add($"KeyUp{virtualKey}"); }
    public void ReleaseAllKeys() { foreach (var vk in HeldKeys.ToArray()) KeyUp(vk); }
    public bool IsKeyHeld(ushort virtualKey) => HeldKeys.Contains(virtualKey);
    public void MoveCursor(int screenX, int screenY) => Calls.Add($"MoveCursor{screenX},{screenY}");
    public void Wheel(int delta) => Calls.Add($"Wheel{delta}");
    public void MoveRelative(int dx, int dy) => Calls.Add($"MoveRelative{dx},{dy}");

    /// <summary>Where the OS cursor is; null (the default) when the test does not model it.</summary>
    public Func<(int X, int Y)?>? Cursor;
    public (int X, int Y)? GetCursorPosition() => Cursor?.Invoke();
}

public sealed class FakeSensors : IFishingSensors
{
    public bool ReelActive { get; set; }
    public int BaitCount { get; set; }
    public string? PreferredBait { get; set; }
    public string[] Fruits { get; set; } = Array.Empty<string>();
    public string[] SpawnNotices { get; set; } = Array.Empty<string>();
    public bool AutoOpenChests { get; set; }
    public bool AutoStoreFruits { get; set; }
    public string? LastChestRemoved { get; set; }
    public (float X, float Y, float Z)? CameraPosition { get; set; }
}

/// <summary>
/// A Roblox camera: right-drag turns it by a sensitivity the aligner does not know (any sign), pitch
/// is clamped like Roblox's (±80°), and each wheel notch zooms in or out by a fixed factor.
/// </summary>
public sealed class SimCamera(double yawPerPx, double pitchPerPx, double zoomFactor = 0.85) : ICameraMouse
{
    private const double Deg = Math.PI / 180;

    public double Yaw, Pitch, Distance = 20, MinDistance = 0.5;
    public bool Frozen;
    public int Drags, Notches;
    public readonly List<(int X, int Y)> At = new();

    public void Drag(int x, int y, int dx, int dy)
    {
        Drags++;
        At.Add((x, y));
        if (Frozen) return;
        Yaw += dx * yawPerPx;
        Pitch = Math.Clamp(Pitch + dy * pitchPerPx, -80 * Deg, 80 * Deg);
    }

    public void Wheel(int x, int y, int notches)
    {
        At.Add((x, y));
        Notches += Math.Abs(notches);
        if (Frozen) return;
        for (int i = 0; i < Math.Abs(notches); i++)
            Distance = Math.Max(MinDistance, notches > 0 ? Distance * zoomFactor : Distance / zoomFactor);
    }

    public CameraPose Pose() => new(Math.Atan2(Math.Sin(Yaw), Math.Cos(Yaw)), Pitch, Distance);
}
