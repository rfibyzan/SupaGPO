using SupaGPO.Core.Interop;

namespace SupaGPO.Core.Tests;

public class InputNativeTests
{
    /// <summary>Focusing Roblox (Edit fishing spot, Restore camera now) needs this; it lives in kernel32, not user32.</summary>
    [Fact]
    public void GetCurrentThreadId_Resolves()
    {
        Assert.NotEqual(0u, InputNative.GetCurrentThreadId());
    }
}
