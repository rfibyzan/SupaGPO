using SupaGPO.Core.Net;
using SupaGPO.Core.Settings;
using Xunit;

namespace SupaGPO.Core.Tests;

public class FishingWebhooksTests
{
    private const string Url = "https://discord.com/api/webhooks/1/abc";
    private static long Min(double m) => (long)(m * 60_000);

    // ===== embeds =====

    [Fact]
    public void Report_FieldsAndDeltas()
    {
        var prev = new StatusSnapshot("PlayerName123", 1_188_200, 230, 111, TimeSpan.FromMinutes(90));
        var now = new StatusSnapshot("PlayerName123", 1_284_500, 214, 148, TimeSpan.FromHours(2));
        var e = FishingEmbeds.StatusReport(now, prev, 30);
        Assert.Equal("Fishing status · 2h 00m", e.Title);
        Assert.Equal(new[] { "Account", "Peli", "Legendary bait", "Catches" }, e.Fields!.Select(f => f.Name));
        Assert.Equal(new[] { "PlayerName123", "1,284,500 (+96,300)", "214", "148 this session (+37)" },
            e.Fields!.Select(f => f.Value));
        Assert.Equal("SupaGPO · every 30 min", e.Footer!.Text);
        Assert.Equal(FishingEmbeds.Green, e.Color);
    }

    [Fact]
    public void Report_Unknowns_ShowNa_AndNoDelta()
    {
        var e = FishingEmbeds.StatusReport(new StatusSnapshot(null, null, null, 5, TimeSpan.FromMinutes(5)), null, 5);
        Assert.Equal(new[] { "n/a", "n/a", "n/a", "5 this session" }, e.Fields!.Select(f => f.Value));
        Assert.Equal("Fishing status · 0h 05m", e.Title);
    }

    [Fact]
    public void Report_PreviousPeliUnknown_NoDelta()
    {
        var prev = new StatusSnapshot("a", null, 1, 0, TimeSpan.Zero);
        var e = FishingEmbeds.StatusReport(new StatusSnapshot("a", 2_000, 1, 0, TimeSpan.Zero), prev, 30);
        Assert.Equal("2,000", e.Fields![1].Value);
    }

    [Fact]
    public void Report_PeliDown_ShowsMinus()
    {
        var prev = new StatusSnapshot("a", 5_000, 1, 0, TimeSpan.Zero);
        var e = FishingEmbeds.StatusReport(new StatusSnapshot("a", 4_000, 1, 0, TimeSpan.Zero), prev, 30);
        Assert.Equal("4,000 (-1,000)", e.Fields![1].Value);
    }

    // ===== notifier =====

    private sealed class Rig
    {
        public long Now;
        public WebhookSettings Settings = new(WebhookUrl: Url);
        public StatusSnapshot Snapshot = new("Me", 1_000, 10, 0, TimeSpan.Zero);
        public readonly List<string> Sent = new();
        public Func<Task>? SendBehaviour;
        public readonly FishingWebhookNotifier Notifier;

        public Rig() => Notifier = new FishingWebhookNotifier(() => Settings, () => Snapshot, (url, embed) =>
        {
            Assert.Equal(Settings.WebhookUrl, url);
            Sent.Add(embed.Title);
            return SendBehaviour?.Invoke() ?? Task.CompletedTask;
        }, () => Now);

        public void At(double minutes) { Now = Min(minutes); Notifier.Tick(); }
        public int Reports => Sent.Count(t => t.StartsWith("Fishing status", StringComparison.Ordinal));
    }

    [Fact]
    public void NoReportBeforeTheInterval()
    {
        var r = new Rig();
        r.Notifier.OnRunningChanged(true);
        r.At(29.99);
        Assert.Equal(new[] { "Fishing started" }, r.Sent);
    }

    [Fact]
    public void ReportsEveryInterval_WithDeltaAgainstThePreviousReport()
    {
        var r = new Rig();
        var embeds = new List<Net.DiscordEmbed>();
        var n = new FishingWebhookNotifier(() => r.Settings, () => r.Snapshot,
            (_, e) => { embeds.Add(e); return Task.CompletedTask; }, () => r.Now);
        n.OnRunningChanged(true);
        r.Snapshot = r.Snapshot with { Catches = 10 };
        r.Now = Min(30); n.Tick();
        r.Snapshot = r.Snapshot with { Catches = 25 };
        r.Now = Min(60); n.Tick();
        var reports = embeds.Where(e => e.Title.StartsWith("Fishing status", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, reports.Count);
        Assert.Equal("10 this session", reports[0].Fields![3].Value);
        Assert.Equal("25 this session (+15)", reports[1].Fields![3].Value);
    }

    [Fact]
    public void IntervalChange_AppliesFromNextSchedule_NoBurst()
    {
        var r = new Rig();
        r.Notifier.OnRunningChanged(true);
        r.At(30);
        r.Settings = r.Settings with { StatusReportMinutes = 5 };
        r.At(34.9);
        Assert.Equal(1, r.Reports);
        r.At(35);
        Assert.Equal(2, r.Reports);
    }

    [Fact]
    public void IntervalBelowMinimum_IsClampedTo5()
    {
        var r = new Rig { Settings = new WebhookSettings(WebhookUrl: Url, StatusReportMinutes: 1) };
        r.Notifier.OnRunningChanged(true);
        r.At(4.9);
        Assert.Equal(0, r.Reports);
        r.At(5);
        Assert.Equal(1, r.Reports);
    }

    [Fact]
    public void Stop_SendsStopped_AndCancelsReports()
    {
        var r = new Rig();
        r.Notifier.OnRunningChanged(true);
        r.At(10);
        r.Notifier.OnRunningChanged(false);
        r.At(30);
        Assert.Equal(new[] { "Fishing started", "Fishing stopped" }, r.Sent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://example.com/hook")]
    public void NotADiscordUrl_SendsNothing(string url)
    {
        var r = new Rig { Settings = new WebhookSettings(WebhookUrl: url, CatchNotify: true) };
        r.Notifier.OnRunningChanged(true);
        r.Notifier.OnCatch();
        r.At(30);
        r.Notifier.OnRunningChanged(false);
        Assert.Empty(r.Sent);
    }

    [Fact]
    public void SwitchesOff_AreRespected()
    {
        var r = new Rig
        {
            Settings = new WebhookSettings(WebhookUrl: Url, FishingStarted: false, FishingStopped: false,
                CatchNotify: false, StatusReport: false),
        };
        r.Notifier.OnRunningChanged(true);
        r.Notifier.OnCatch();
        r.At(60);
        r.Notifier.OnRunningChanged(false);
        Assert.Empty(r.Sent);
    }

    [Fact]
    public void CatchNotify_On_SendsCatchNumber()
    {
        var r = new Rig { Settings = new WebhookSettings(WebhookUrl: Url, FishingStarted: false, CatchNotify: true) };
        r.Notifier.OnRunningChanged(true);
        r.Snapshot = r.Snapshot with { Catches = 7 };
        r.Notifier.OnCatch();
        Assert.Equal(new[] { "Catch #7" }, r.Sent);
    }

    [Fact]
    public void CatchNotify_IsOffByDefault() => Assert.False(new WebhookSettings().CatchNotify);

    [Fact]
    public void SendThrows_NotifierDoesNot()
    {
        var r = new Rig { SendBehaviour = () => throw new HttpRequestException("down") };
        r.Notifier.OnRunningChanged(true);
        r.SendBehaviour = () => Task.FromException(new HttpRequestException("down"));
        r.At(30);
        r.Notifier.OnRunningChanged(false);
        Assert.Equal(3, r.Sent.Count);
    }
}
