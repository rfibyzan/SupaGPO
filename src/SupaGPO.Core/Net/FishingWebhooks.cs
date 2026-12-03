using System.Globalization;
using SupaGPO.Core.Diagnostics;
using SupaGPO.Core.Settings;

namespace SupaGPO.Core.Net;

/// <summary>What a status report shows; null where the game could not be read.</summary>
public sealed record StatusSnapshot(string? Account, int? Peli, int? LegendaryBait, int Catches, TimeSpan Session);

/// <summary>Discord messages for a fishing session.</summary>
public static class FishingEmbeds
{
    public const int Green = 0x22C55E, Gray = 0x71717A;
    private const string Unknown = "n/a";

    public static string Duration(TimeSpan t) => $"{(int)t.TotalHours}h {t.Minutes:00}m";

    public static DiscordEmbed StatusReport(StatusSnapshot now, StatusSnapshot? previous, int intervalMinutes) =>
        new($"Fishing status · {Duration(now.Session)}", "",
        [
            new DiscordEmbedField("Account", now.Account ?? Unknown, inline: true),
            new DiscordEmbedField("Peli", WithDelta(now.Peli, previous?.Peli), inline: true),
            new DiscordEmbedField("Legendary bait", Number(now.LegendaryBait), inline: true),
            new DiscordEmbedField("Catches", CatchesText(now.Catches, previous?.Catches), inline: true),
        ],
        new DiscordEmbedFooter($"SupaGPO · every {intervalMinutes} min"), Green);

    public static DiscordEmbed Started(string? account) => new("Fishing started", account ?? Unknown, color: Green);

    public static DiscordEmbed Stopped(StatusSnapshot now) =>
        new("Fishing stopped", $"{Duration(now.Session)} · {now.Catches} catches", color: Gray);

    public static DiscordEmbed Catch(StatusSnapshot now) => new($"Catch #{now.Catches}", Duration(now.Session), color: Green);

    private static string Number(int? v) => v is int n ? n.ToString("N0", CultureInfo.InvariantCulture) : Unknown;

    private static string WithDelta(int? now, int? before)
    {
        if (now is not int n) return Unknown;
        if (before is not int b) return Number(n);
        int d = n - b;
        return $"{Number(n)} ({(d < 0 ? "-" : "+")}{Number(Math.Abs(d))})";
    }

    private static string CatchesText(int now, int? before)
    {
        string text = $"{Number(now)} this session";
        return before is int b ? $"{text} (+{Number(Math.Max(0, now - b))})" : text;
    }
}

/// <summary>
/// Sends the session's Discord messages: started, stopped, every catch, and a status report every N minutes
/// (5–240) while fishing runs. Never throws: failed sends are logged.
/// </summary>
public sealed class FishingWebhookNotifier(
    Func<WebhookSettings> settings,
    Func<StatusSnapshot> snapshot,
    Func<string, DiscordEmbed, Task> send,
    Func<long> nowMs)
{
    public const int MinMinutes = 5, MaxMinutes = 240;

    private bool _running;
    private long _lastAt;   // session start or the last report: the next one is due Minutes() after it
    private StatusSnapshot? _previous;

    private int Minutes() => Math.Clamp(settings().StatusReportMinutes, MinMinutes, MaxMinutes);

    public void OnRunningChanged(bool running)
    {
        if (running == _running) return;
        _running = running;
        var s = settings();
        if (running)
        {
            _previous = null;
            _lastAt = nowMs();
            if (s.FishingStarted) Send(() => FishingEmbeds.Started(snapshot().Account));
        }
        else if (s.FishingStopped)
        {
            Send(() => FishingEmbeds.Stopped(snapshot()));
        }
    }

    public void OnCatch()
    {
        if (_running && settings().CatchNotify) Send(() => FishingEmbeds.Catch(snapshot()));
    }

    public void Tick()
    {
        long now = nowMs();
        int minutes = Minutes();
        if (!_running || now - _lastAt < minutes * 60_000L) return;
        _lastAt = now;
        if (!settings().StatusReport) return;
        var current = snapshot();
        var previous = _previous;
        _previous = current;
        Send(() => FishingEmbeds.StatusReport(current, previous, minutes));
    }

    private void Send(Func<DiscordEmbed> embed)
    {
        string url = settings().WebhookUrl;
        if (!WebhookDispatcher.IsDiscordWebhookUrl(url)) return;
        try
        {
            var built = embed();
            send(url, built).ContinueWith(t => AppLog.Error($"Webhook \"{built.Title}\"", t.Exception!.GetBaseException()),
                TaskContinuationOptions.OnlyOnFaulted);
        }
        catch (Exception ex)
        {
            AppLog.Error("Webhook", ex);
        }
    }
}
