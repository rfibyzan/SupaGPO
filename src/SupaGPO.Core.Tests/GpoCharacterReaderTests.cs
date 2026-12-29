using SupaGPO.Core.Roblox;
using Xunit;

namespace SupaGPO.Core.Tests;

/// <summary>
/// LocalPlayer after a teleport or rejoin. Live 2026-12-03: the reader kept the old Player because its pointer still
/// looked valid, so PlayerGui was "not found" and every GUI read failed until the app was restarted.
/// </summary>
public class GpoCharacterReaderTests
{
    private sealed class Game
    {
        public readonly FakeRobloxWorld Mem = new();
        public long DataModel, Players, Player;
        public long Now;

        public long Join(string name)
        {
            DataModel = Mem.NewInstance("Ugc", "DataModel");
            Players = Mem.NewInstance("Players", "Players", DataModel);
            Player = Mem.NewInstance(name, "Player", Players);
            Mem.NewInstance("PlayerGui", "PlayerGui", Player);
            Mem.WritePtr(Players + FakeRobloxWorld.LocalPlayerOff, Player);
            return Player;
        }

        public GpoCharacterReader Reader() =>
            new(new RobloxInstances(Mem), () => true, () => DataModel, () => 0, () => Now);
    }

    [Fact]
    public void Rejoin_PicksUpTheNewLocalPlayer()
    {
        var g = new Game();
        long first = g.Join("Me");
        var r = g.Reader();
        r.Refresh();
        Assert.Equal(first, r.LocalPlayer);

        long second = g.Join("Me");                          // new server: new DataModel, the old one left in memory
        g.Now += GpoCharacterReader.StaleCheckMs;
        r.Refresh();
        Assert.Equal(second, r.LocalPlayer);
    }

    [Fact]
    public void LocalPlayerPointerChanged_PicksUpTheNewPlayer()
    {
        var g = new Game();
        g.Join("Me");
        var r = g.Reader();
        r.Refresh();

        long other = g.Mem.NewInstance("Me", "Player", g.Players);
        g.Mem.NewInstance("PlayerGui", "PlayerGui", other);
        g.Mem.WritePtr(g.Players + FakeRobloxWorld.LocalPlayerOff, other);
        g.Now += GpoCharacterReader.StaleCheckMs;
        r.Refresh();
        Assert.Equal(other, r.LocalPlayer);
    }

    [Fact]
    public void SameGame_KeepsTheCachedPlayer_BetweenChecks()
    {
        var g = new Game();
        long first = g.Join("Me");
        var r = g.Reader();
        r.Refresh();
        g.Join("Me");
        g.Now += GpoCharacterReader.StaleCheckMs - 1;         // not due yet: no DataModel read this tick
        r.Refresh();
        Assert.Equal(first, r.LocalPlayer);
    }

    /// <summary>Fills the PlayerGui, empty while GPO loads: Sen's closed menu is a disabled ScreenGui whose Main stays Visible.</summary>
    private static long LoadMenus(Game g)
    {
        long pg = new RobloxInstances(g.Mem).FindChild(g.Player, "PlayerGui");
        long Screen(string name, byte enabled)
        {
            long s = g.Mem.NewInstance(name, "ScreenGui", pg);
            g.Mem.WriteBytes(s + RobloxInstances.KnownScreenGuiEnabled, [enabled]);
            return s;
        }
        Screen("HUD", 1);
        Screen("BackpackGui", 1);
        long craftMain = g.Mem.NewInstance("Main", "Frame", Screen("Crafting", 0));
        g.Mem.WriteBytes(craftMain + FakeRobloxWorld.GuiVisible, [1]);
        return craftMain;
    }

    /// <summary>
    /// Live 2026-12-29: attached while GPO was still loading, so ScreenGui.Enabled could not be verified and was never
    /// tried again. 77 minutes later Sen's closed menu read as open and Auto Craft stopped in front of him.
    /// </summary>
    [Fact]
    public void AttachedWhileLoading_ClosedMenusReadAsClosed_OnceTheGuiIsThere()
    {
        var g = new Game();
        g.Join("Me");
        var r = g.Reader();
        r.Refresh();
        long craftMain = LoadMenus(g);

        g.Now += GpoCharacterReader.CalibrateRetryMs;
        r.Refresh();
        Assert.Equal(false, r.Instances.IsGuiShown(craftMain));
    }

    [Fact]
    public void TeleportWhileLoading_ClosedMenusReadAsClosed_OnceTheGuiIsThere()
    {
        var g = new Game();
        g.Join("Me");
        LoadMenus(g);
        var r = g.Reader();
        r.Refresh();

        g.Join("Me");
        g.Now += GpoCharacterReader.StaleCheckMs;
        r.Refresh();
        long craftMain = LoadMenus(g);
        g.Now += GpoCharacterReader.CalibrateRetryMs;
        r.Refresh();
        Assert.Equal(false, r.Instances.IsGuiShown(craftMain));
    }

    [Fact]
    public void Calibration_IsNotRetriedBeforeItIsDue()
    {
        var g = new Game();
        g.Join("Me");
        var r = g.Reader();
        r.Refresh();
        long craftMain = LoadMenus(g);

        g.Now += GpoCharacterReader.CalibrateRetryMs - 1;
        r.Refresh();
        Assert.Equal(true, r.Instances.IsGuiShown(craftMain));   // still unverified: the old reading
    }
}
