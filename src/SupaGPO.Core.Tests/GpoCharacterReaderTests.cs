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
}
