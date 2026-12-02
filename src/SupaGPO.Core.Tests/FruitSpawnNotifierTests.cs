using SupaGPO.Core.Fruit;
using SupaGPO.Core.Roblox;
using Xunit;

namespace SupaGPO.Core.Tests;

public class FruitSpawnNotifierTests
{
    [Theory]
    [InlineData("<b>Mera</b> has spawned at Shell Town!", "Mera", "Shell Town")]
    [InlineData("Leopard has spawned at Town", "Leopard", "Town")]
    [InlineData("Magu has just spawned at Rocky Port.", "Magu", "Rocky Port")]
    [InlineData("A Gura fruit spawned near Baratie", "Gura", "Baratie")]
    [InlineData("[SERVER]: <font color=\"#ff0\">Pika</font> has spawned", "Pika", null)]
    public void Parse_NamedSpawn(string text, string fruit, string? location)
    {
        var s = FruitSpawnNoticeParser.Parse(text);
        Assert.NotNull(s);
        Assert.Equal(fruit, s!.Fruit);
        Assert.Equal(location, s.Location);
    }

    [Theory]
    [InlineData("A fruit has spawned at Mera Island")] // does not name the fruit
    [InlineData("Mera has despawned")]
    [InlineData("Mera has not spawned")]
    [InlineData("Mera will spawn soon")]
    [InlineData("You caught a Rare Fruit Chest")]
    [InlineData("")]
    public void Parse_IgnoresUnnamedOrFalseSpawns(string text) => Assert.Null(FruitSpawnNoticeParser.Parse(text));

    [Fact]
    public void Tracker_SkipsStartupReplay_AndSuppressesRepeats()
    {
        var t = new FruitSpawnTracker(TimeSpan.FromMinutes(5));
        Assert.Empty(t.Observe(["Mera has spawned at Town"], 0));              // already on screen at start
        Assert.Empty(t.Observe(["Mera has spawned at Town"], 2_000));          // same label still visible
        var fresh = t.Observe(["Mera has spawned at Town", "Leopard has spawned at Town"], 4_000);
        Assert.Equal("Leopard", Assert.Single(fresh).Fruit);
        Assert.Empty(t.Observe(["<b>Leopard</b> has spawned at Town"], 6_000)); // duplicate in rich text
        Assert.Single(t.Observe(["Leopard has spawned at Town"], 6_000 + 5 * 60_000)); // after the window
    }

    [Fact]
    public void Notifier_ReadsShownLabelsUnderPlayerGui()
    {
        var mem = new FakeRobloxWorld();
        long players = mem.NewInstance("Players", "Players");
        long lp = mem.NewInstance("Me", "Player", players);
        long gui = mem.NewInstance("PlayerGui", "PlayerGui", lp);
        long screen = mem.NewInstance("Notifications", "ScreenGui", gui);
        long frame = mem.NewInstance("Holder", "Frame", screen);
        mem.WriteBytes(frame + FakeRobloxWorld.GuiVisible, [1]);

        long Label(string text, bool visible)
        {
            long l = mem.NewInstance("Notice", "TextLabel", frame);
            mem.WriteStdString(l + FakeRobloxWorld.GuiText, text);
            mem.WriteBytes(l + FakeRobloxWorld.GuiVisible, [(byte)(visible ? 1 : 0)]);
            return l;
        }

        var notifier = new FruitSpawnNotifier(new RobloxInstances(mem), () => lp);
        Label("Bari has spawned at Sandora", visible: true);
        Assert.Empty(notifier.Poll(0)); // startup replay

        Label("<b>Mera</b> has spawned at Shell Town", visible: true);
        Label("Hie has spawned at Orange Town", visible: false); // hidden template
        var spawn = Assert.Single(notifier.Poll(2_000));
        Assert.Equal("Mera", spawn.Fruit);
        Assert.Equal("Shell Town", spawn.Location);
    }
}
