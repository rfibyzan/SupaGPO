using SupaGPO.Core.Input;
using SupaGPO.Core.Interop;

namespace SupaGPO.Core.Tests;

public class GlobalHotkeyTests
{
    private const ushort F24 = 0x87;   // no keyboard has it, so the test never takes a real key

    [Fact]
    public void RegistersAndReportsEveryPress_HoweverShort()
    {
        int presses = 0;
        using var pressed = new SemaphoreSlim(0);
        using var hotkey = new GlobalHotkey(F24, () => { Interlocked.Increment(ref presses); pressed.Release(); });
        Assert.True(hotkey.Registered);

        // What Windows posts for a registered hotkey, however short the tap was.
        for (int i = 0; i < 3; i++)
            Assert.True(InputNative.PostThreadMessage(hotkey.ThreadId, GlobalHotkey.WmHotkey, F24, 0));
        for (int i = 0; i < 3; i++) Assert.True(pressed.Wait(2000));

        Assert.Equal(3, presses);
    }

    [Fact]
    public void Dispose_FreesTheKeyForTheNextRegistration()
    {
        new GlobalHotkey(F24, () => { }).Dispose();

        using var again = new GlobalHotkey(F24, () => { });
        Assert.True(again.Registered);
    }

    [Fact]
    public void KeyTakenElsewhere_IsNotRegistered()
    {
        using var first = new GlobalHotkey(F24, () => { });
        using var second = new GlobalHotkey(F24, () => { });

        Assert.True(first.Registered);
        Assert.False(second.Registered);
    }
}
