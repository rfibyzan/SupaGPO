using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SupaGPO.Core.Interop;

namespace SupaGPO.Core.Process;

/// <summary>
/// Attaches to RobloxPlayerBeta by process name (newest in this Windows session first), opens a read handle, and keeps it.
/// "Roblox not running" is a normal state, never throws.
/// Mirrors heritage RobloxProcessLocator: OrderByDescending(StartTime).First.
/// </summary>
public sealed class ProcessAttacher : IDisposable
{
    private nint _handle;
    private int _pid;

    public bool IsAttached => _handle != 0;
    public int ProcessId => _pid;
    internal nint Handle => _handle;

    public bool TryAttach(string processName, out string status)
    {
        // GetProcessesByName sees every Windows session. With two accounts on one RDP server, the other
        // session's Roblox can never be the foreground window here, so only this session's Roblox counts.
        var running = System.Diagnostics.Process.GetProcessesByName(processName);
        int session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
        int? newestId = PickNewestInSession(running.Select(ToCandidate), session);
        if (newestId is not int id)
        {
            status = running.Length > 0
                ? "Roblox is not running in this Windows session."
                : "Roblox is not running.";
            return false;
        }
        if (_handle != 0 && _pid == id)
        {
            status = "Already attached.";
            return true;
        }
        Detach();
        nint handle = NativeMethods.OpenProcess(NativeMethods.AttachAccess, false, (uint)id);
        if (handle == 0)
        {
            status = "Could not open Roblox for memory reads: "
                + new Win32Exception(Marshal.GetLastWin32Error()).Message;
            return false;
        }
        _handle = handle;
        _pid = id;
        status = "Attached.";
        return true;
    }

    /// <summary>True when the attached Roblox has closed (its handle stays open until <see cref="Detach"/>).</summary>
    public bool HasExited
    {
        get
        {
            if (_handle == 0) return false;
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById(_pid);
                return process.HasExited;
            }
            catch (ArgumentException) { return true; }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { return false; }
        }
    }

    public static int? PickNewestInSession(IEnumerable<ProcessCandidate> candidates, int sessionId) =>
        candidates.Where(c => c.SessionId == sessionId)
            .OrderByDescending(c => c.StartTime)
            .Select(c => (int?)c.Id)
            .FirstOrDefault();

    private static ProcessCandidate ToCandidate(System.Diagnostics.Process p) =>
        new(p.Id, SafeSessionId(p), SafeStartTime(p));

    private static int SafeSessionId(System.Diagnostics.Process p)
    {
        try { return p.SessionId; }
        catch { return -1; }
    }

    private static DateTime SafeStartTime(System.Diagnostics.Process p)
    {
        try { return p.StartTime; }
        catch { return DateTime.MinValue; }
    }

    public void Detach()
    {
        if (_handle != 0)
        {
            NativeMethods.CloseHandle(_handle);
            _handle = 0;
            _pid = 0;
        }
    }

    public void Dispose() => Detach();
}

public readonly record struct ProcessCandidate(int Id, int SessionId, DateTime StartTime);
