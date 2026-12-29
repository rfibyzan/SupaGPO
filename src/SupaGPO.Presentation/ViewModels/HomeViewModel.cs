using System.Diagnostics;
using System.Globalization;
using System.Windows.Input;
using SupaGPO.Core.Diagnostics;
using SupaGPO.Core.Fishing;
using SupaGPO.Core.Settings;

namespace SupaGPO.Presentation.ViewModels;

/// <summary>Home tab: start/stop, the session at a glance, what is not set up yet, and the automation switches.</summary>
public class HomeViewModel : ObservableObject, IPageViewModel
{
    public const string ReadmeUrl = "https://github.com/rfibyzan/SupaGPO#readme";

    private readonly RuntimeHost _host = App.Host;
    private (string Text, DateTime At)? _spotRefusal;

    public ICommand ToggleCommand { get; }
    public ICommand AttachCommand { get; }
    public ICommand UpdateOffsetsCommand { get; }
    public ICommand SaveSpotCommand { get; }
    public ICommand EditSpotCommand { get; }
    public ICommand ChangeOverlayPositionCommand { get; }
    public ICommand OpenReadmeCommand { get; }

    public HomeViewModel()
    {
        ToggleCommand = new RelayCommand(_ => { _host.Toggle(); RaiseAll(); });
        AttachCommand = new RelayCommand(_ => { _host.AttachRoblox(); RaiseAll(); });
        UpdateOffsetsCommand = new RelayCommand(async _ =>
        {
            _offsetsStatus = "Updating…";
            RaiseAll();
            var (_, msg) = await _host.UpdateAndSaveOffsetsAsync();
            _offsetsStatus = msg;
            RaiseAll();
        });
        SaveSpotCommand = new RelayCommand(_ => ShowSpotRefusal(_host.OpenSpotSave()));
        EditSpotCommand = new RelayCommand(_ => ShowSpotRefusal(_host.BeginSpotEdit()));
        ChangeOverlayPositionCommand = new RelayCommand(_ => _host.RequestOverlayAdjust());
        OpenReadmeCommand = new RelayCommand(_ =>
        {
            try { Process.Start(new ProcessStartInfo(ReadmeUrl) { UseShellExecute = true }); }
            catch (Exception ex) { AppLog.Line($"Open README failed: {ex.Message}"); }
        });
    }

    private FishingSettings Fishing => _host.Settings.Fishing;

    // Session
    public bool Running => _host.Macro.Running;
    public string ToggleText => Running ? "Stop fishing" : "Start fishing";
    public string Hotkey => _host.Settings.General.MacroHotkey;
    public string RunText => Running ? "Running" : "Stopped";

    public string Subtitle =>
        $"{(_host.Settings.FishingSetup is null ? "Where you stand" : "At your saved spot")} · {SettingsSummary.BaitName(Fishing.Bait)} selected";

    public string StatusText => _host.Macro.StatusText;
    public string SessionTime => _host.Macro.Elapsed.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
    public string Catches => _host.Macro.Minigames.ToString("N0", CultureInfo.InvariantCulture);

    public string BaitLabel => _host.BaitTile().Label;
    public string BaitValue => _host.BaitTile().Count is int n ? $"{n} / 300" : "n/a";

    public bool ShowProgress => Running && _host.Macro.Phase == FishingPhase.Reel;
    public double Progress => Math.Clamp(_host.Macro.LastProgress * 100, 0, 100);
    public string ProgressText => $"{Progress:0}%";

    // Setup
    private string? _offsetsStatus;

    public bool RobloxReady => _host.IsAttached;
    public string RobloxDetail => RobloxReady ? $"Attached (PID {_host.ProcessId})" : "Open Grand Piece Online first";

    public bool OffsetsReady => _host.IsAttached && _host.OffsetsCount > 0 && _host.OffsetsMatch != false;
    public string OffsetsDetail => _offsetsStatus ?? (!_host.IsAttached ? "Checked once Roblox runs"
        : _host.OffsetsCount == 0 ? "No offsets loaded"
        : _host.OffsetsMatch == false ? $"Roblox updated: run {SupaGPO.Core.Offsets.SharedOffsets.DumpTool}"
        : _host.OffsetsMatch == true ? "Match this Roblox version" : "Loaded (version not listed)");
    public bool CanUpdateOffsets => _host.IsAttached && !OffsetsReady;

    public bool SpotSaved => _host.Settings.FishingSetup is not null;
    public string SpotTitle => SpotSaved ? "Fishing spot saved" : "Save your fishing spot";
    public string SpotDetail => _host.SpotSession switch
    {
        SpotSessionKind.Save => "Tap the water in Roblox",
        SpotSessionKind.Edit => "Editing the fishing spot",
        _ => RecentSpotText ?? (SpotSaved ? "With camera view" : "Stand where you fish, then Save"),
    };
    public string SpotSaveText => SpotSaved ? "Save" : "Save spot";
    public bool CanUseSpotSession => _host.CanStartSpotSession() is null;
    public bool CanToggle => Running || (!_host.SpotSessionOpen && _host.OffsetsMatch != false);

    /// <summary>The newest refusal or session result, shown for a few seconds.</summary>
    private string? RecentSpotText
    {
        get
        {
            var latest = new[] { _spotRefusal, _host.SpotMessage }.Where(m => m is not null).MaxBy(m => m!.Value.At);
            return latest is { } m && DateTime.UtcNow - m.At < TimeSpan.FromSeconds(8) ? m.Text : null;
        }
    }

    private void ShowSpotRefusal(string? reason)
    {
        _spotRefusal = reason is null ? null : (reason, DateTime.UtcNow);
        RaiseAll();
    }

    public string SetupSummary
    {
        get
        {
            int ready = (RobloxReady ? 1 : 0) + (OffsetsReady ? 1 : 0) + (SpotSaved ? 1 : 0);
            return ready == 3 ? "All ready" : $"{ready} of 3 ready";
        }
    }

    // Automations
    public bool AutoRefillBait
    {
        get => Fishing.AutoRefillBait;
        set { _host.Settings.Fishing = Fishing with { AutoRefillBait = value }; OnPropertyChanged(); }
    }

    public bool AutoSellFish
    {
        get => Fishing.AutoSellFish;
        set { _host.Settings.Fishing = Fishing with { AutoSellFish = value }; OnPropertyChanged(); }
    }

    public bool AutoCraft
    {
        get => Fishing.AutoCraft;
        set { _host.Settings.Fishing = Fishing with { AutoCraft = value }; OnPropertyChanged(); }
    }

    public string RefillText => SettingsSummary.Refill(Fishing);
    public string SellText => SettingsSummary.Sell(Fishing);
    public string CraftText => SettingsSummary.Craft(Fishing);

    // Overlay
    public bool ShowOverlay
    {
        get => _host.OverlayVisible;
        set { _host.OverlayVisible = value; OnPropertyChanged(); }
    }

    public string OverlayText =>
        $"Shown over Roblox · {SettingsSummary.OverlayPosition(_host.Settings.General.Placement)}. Clicks go through it.";

    public void Refresh() => RaiseAll();
}
