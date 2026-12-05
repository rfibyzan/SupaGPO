using SupaGPO.Core.Interop;

namespace SupaGPO.Core.Process;

/// <summary>
/// One SupaGPO per Windows session. Two copies attached to the same Roblox both take the hotkey and both drive
/// the mouse and keyboard (live 2026-12-05: the craft amount was typed twice, "77", and the other copy clicked
/// Craft 1). The lock is a Local\ mutex, so the second account's SupaGPO in its own RDP session still runs.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    public static string MutexName(string app) => $@"Local\{app}.SingleInstance";

    /// <summary>The lock, held until disposed; null when another copy in this session holds it.</summary>
    public static SingleInstance? TryAcquire(string app)
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName(app), out bool createdNew);
        if (createdNew) return new SingleInstance(mutex);
        mutex.Dispose();
        return null;
    }

    /// <summary>Brings the window of the copy already running in this session to the front.</summary>
    public static void ShowRunningCopy()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(self.ProcessName))
        {
            using (p)
            {
                if (p.Id == self.Id || p.SessionId != self.SessionId || p.MainWindowHandle == 0) continue;
                InputNative.ShowWindowAsync(p.MainWindowHandle, InputNative.SwRestore);
                InputNative.SetForegroundWindow(p.MainWindowHandle);
                return;
            }
        }
    }

    public void Dispose()
    {
        try { _mutex.ReleaseMutex(); }
        catch (ApplicationException) { }  // not held by this thread any more
        _mutex.Dispose();
    }
}
