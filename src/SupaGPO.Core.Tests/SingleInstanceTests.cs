using SupaGPO.Core.Process;

namespace SupaGPO.Core.Tests;

public class SingleInstanceTests
{
    private static string UniqueName() => "SupaGPO.Test." + Guid.NewGuid().ToString("N");

    [Fact]
    public void SecondCopy_InTheSameSession_IsRefused()
    {
        string name = UniqueName();
        using var first = SingleInstance.TryAcquire(name);
        Assert.NotNull(first);
        // Another thread stands in for a second SupaGPO.exe (a mutex is re-entrant on its own thread).
        SingleInstance? second = null;
        var t = new Thread(() => second = SingleInstance.TryAcquire(name));
        t.Start();
        t.Join();
        Assert.Null(second);
    }

    [Fact]
    public void AfterTheFirstCopyCloses_ANewOneCanStart()
    {
        string name = UniqueName();
        SingleInstance.TryAcquire(name)!.Dispose();
        SingleInstance? again = null;
        var t = new Thread(() => { again = SingleInstance.TryAcquire(name); again?.Dispose(); });
        t.Start();
        t.Join();
        Assert.NotNull(again);
    }

    [Fact]
    public void TheLock_IsPerWindowsSession()
    {
        // Local\ names are per session, so the second account's SupaGPO over RDP is not blocked.
        Assert.StartsWith(@"Local\", SingleInstance.MutexName("SupaGPO"));
    }
}
