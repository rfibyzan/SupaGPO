namespace SupaGPO.Core.Input;

/// <summary>
/// Input contract used by FishingLoop / CastFsm / ReelHandler. Real implementation = InputDriver
/// (P/Invoke); tests use a fake.
/// </summary>
public interface IInput
{
    bool IsProcessForeground(uint processId);
    void LeftDown();
    void LeftUp();
    void RightDown();
    void RightUp();
    void ReleaseAllButtons();
    void TapKey(ushort virtualKey, bool extended = false);
    bool ClickAtClientPoint(nint hwnd, int clientX, int clientY);
    bool LeftHeld { get; }
    long LeftDownSince { get; }

    // Key hold for navigation
    void KeyDown(ushort virtualKey, bool extended = false);
    void KeyUp(ushort virtualKey, bool extended = false);
    void ReleaseAllKeys();
    bool IsKeyHeld(ushort virtualKey);

    // Cursor (screen coordinates). Defaults keep test fakes source-compatible.
    (int X, int Y)? GetCursorPosition() => null;
    void MoveCursor(int screenX, int screenY) { }
    /// <summary>Relative mouse move (SendInput MOUSEEVENTF_MOVE), used to make Roblox register a hover.</summary>
    void MoveRelative(int dx, int dy) { }
    /// <summary>Mouse wheel at the cursor (120 = one notch up, -120 = down).</summary>
    void Wheel(int delta) { }
}
