using System.Windows.Input;
using SupaGPO.Core.Net;
using SupaGPO.Core.Settings;

namespace SupaGPO.Presentation.ViewModels;

/// <summary>Webhooks tab: Discord URL + test, which events send a message, and the status report with a live preview.</summary>
public class WebhookViewModel : ObservableObject, IPageViewModel
{
    private readonly RuntimeHost _host = App.Host;
    private string _status = "";

    /// <summary>Shown in the preview while Roblox is not attached.</summary>
    private static readonly StatusSnapshot SampleNow = new("PlayerName123", 1_284_500, 214, 148, TimeSpan.FromHours(2));
    private static readonly StatusSnapshot SamplePrevious = new("PlayerName123", 1_188_200, 214, 111, TimeSpan.FromMinutes(90));

    public ICommand TestCommand { get; }
    public ICommand CopyCommand { get; }

    /// <summary>Puts text on the clipboard; set by the view, which owns the clipboard.</summary>
    public Func<string, Task>? CopyToClipboard { get; set; }

    public WebhookViewModel()
    {
        TestCommand = new RelayCommand(_ => Test());
        CopyCommand = new RelayCommand(_ => Copy());
    }

    private async void Copy()
    {
        if (WebhookUrl.Length == 0) { Status = "Nothing to copy: paste a webhook URL first."; return; }
        if (CopyToClipboard is null) return;
        try
        {
            await CopyToClipboard(WebhookUrl);
            Status = "Webhook URL copied.";
        }
        catch
        {
            Status = "Could not copy: the clipboard is busy. Try again.";
        }
    }

    private WebhookSettings W => _host.Settings.Webhook;

    private void Update(Func<WebhookSettings, WebhookSettings> change, params string[] changed)
    {
        _host.Settings.Webhook = change(W);
        foreach (var name in changed) OnPropertyChanged(name);
    }

    public string WebhookUrl
    {
        get => W.WebhookUrl;
        set => Update(w => w with { WebhookUrl = value.Trim() }, nameof(WebhookUrl));
    }

    public bool FishingStarted
    {
        get => W.FishingStarted;
        set => Update(w => w with { FishingStarted = value }, nameof(FishingStarted));
    }

    public bool FishingStopped
    {
        get => W.FishingStopped;
        set => Update(w => w with { FishingStopped = value }, nameof(FishingStopped));
    }

    public bool CatchNotify
    {
        get => W.CatchNotify;
        set => Update(w => w with { CatchNotify = value }, nameof(CatchNotify));
    }

    public bool FruitSpawnNotifier
    {
        get => _host.Settings.Loot.FruitSpawnNotifier;
        set { _host.Settings.Loot = _host.Settings.Loot with { FruitSpawnNotifier = value }; OnPropertyChanged(); }
    }

    public string FruitSpawnStatus => _host.FruitSpawnStatus;

    public bool StatusReport
    {
        get => W.StatusReport;
        set => Update(w => w with { StatusReport = value }, nameof(StatusReport));
    }

    public decimal StatusReportMinutes
    {
        get => W.StatusReportMinutes;
        set => Update(w => w with
        {
            StatusReportMinutes = (int)Math.Clamp(value, FishingWebhookNotifier.MinMinutes, FishingWebhookNotifier.MaxMinutes),
        }, nameof(StatusReportMinutes), nameof(Preview));
    }

    /// <summary>The status report as it would be sent now (sample values while Roblox is not attached).</summary>
    public DiscordEmbed Preview => _host.IsAttached
        ? FishingEmbeds.StatusReport(_host.StatusNow(), null, Minutes)
        : FishingEmbeds.StatusReport(SampleNow, SamplePrevious, Minutes);

    /// <summary>True while the preview shows sample values (Roblox not attached).</summary>
    public bool PreviewIsSample => !_host.IsAttached;

    private int Minutes => Math.Clamp(W.StatusReportMinutes, FishingWebhookNotifier.MinMinutes, FishingWebhookNotifier.MaxMinutes);

    public string Status
    {
        get => _status;
        private set { Set(ref _status, value); OnPropertyChanged(nameof(HasStatus)); }
    }

    public bool HasStatus => Status.Length > 0;

    private async void Test()
    {
        if (!WebhookDispatcher.IsDiscordWebhookUrl(WebhookUrl))
        {
            Status = "Paste a Discord webhook URL (https://discord.com/api/webhooks/…).";
            return;
        }
        Status = "Sending…";
        var outcome = await _host.Webhook.SendTestAsync(WebhookUrl);
        Status = outcome == WebhookSendOutcome.Success ? "Test message sent. Check the channel." : "Sending failed. Check the URL.";
    }

    private long _previewAt;

    public void Refresh()
    {
        OnPropertyChanged(nameof(FruitSpawnStatus));
        long now = Environment.TickCount64;
        if (now - _previewAt < 2000) return;   // the preview reads the game; once every 2 s is enough
        _previewAt = now;
        OnPropertyChanged(nameof(Preview));
        OnPropertyChanged(nameof(PreviewIsSample));
    }
}
