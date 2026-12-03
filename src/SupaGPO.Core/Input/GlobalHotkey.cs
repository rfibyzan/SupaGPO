using SupaGPO.Core.Diagnostics;
using SupaGPO.Core.Interop;

namespace SupaGPO.Core.Input;

/// <summary>
/// A system-wide hotkey (RegisterHotKey) on its own thread. Windows reports every press however short, so taps
/// from remote-control apps (key down and up within a few ms) are not missed the way 50 ms polling misses them.
/// While registered, the key does not reach other apps. <see cref="Registered"/> is false when another app holds it.
/// </summary>
public sealed class GlobalHotkey : IDisposable
{
    public const uint WmHotkey = InputNative.WmHotkey;

    private readonly Thread _thread;

    public bool Registered { get; private set; }
    internal uint ThreadId { get; private set; }

    public GlobalHotkey(ushort virtualKey, Action pressed)
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            ThreadId = InputNative.GetCurrentThreadId();
            InputNative.PeekMessage(out _, 0, 0, 0, 0);   // creates this thread's message queue
            Registered = virtualKey != 0 && InputNative.RegisterHotKey(0, virtualKey, InputNative.ModNoRepeat, virtualKey);
            ready.Set();
            if (!Registered) return;
            while (InputNative.GetMessage(out var msg, 0, 0, 0) > 0)
            {
                if (msg.Message != WmHotkey) continue;
                try { pressed(); }
                catch (Exception ex) { AppLog.Line($"Hotkey failed: {ex.Message}"); }
            }
            InputNative.UnregisterHotKey(0, virtualKey);
        }) { IsBackground = true, Name = "SupaGPO hotkey" };
        _thread.Start();
        ready.Wait();
    }

    public void Dispose()
    {
        if (!Registered) return;
        InputNative.PostThreadMessage(ThreadId, InputNative.WmQuit, 0, 0);
        _thread.Join(2000);
        Registered = false;
    }
}
