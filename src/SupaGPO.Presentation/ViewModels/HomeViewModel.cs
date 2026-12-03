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
    private string? _spotStatus;

    public ICommand ToggleCommand { get; }
    public ICommand AttachCommand { get; }
    public ICommand UpdateOffsetsCommand { get; }
    public ICommand SaveSpotCommand { get; }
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
        SaveSpotCommand = new RelayCommand(async _ =>
        {
            for (int i = 3; i > 0; i--)
            {
                _spotStatus = $"Point the cursor where you cast… {i}";
                RaiseAll();
                await Task.Delay(1000);
            }
            _spotStatus = _host.SaveFishingSetup();
            RaiseAll();
            await Task.Delay(4000);
            _spotStatus = null;
            RaiseAll();
        });
        ChangeOverlayPositionCommand = new RelayCommand(_ => _host.RequestOverlayAdjust());
        OpenReadmeCommand = new RelayCommand(_ =>
        {
            try { Process.Start(new ProcessStartInfo(ReadmeUrl) { UseShellExecute = true }); }
            catch (Exception ex) { AppLog.Line($"Open README failed: {ex.Message}"); }
        });
    }

    private FishingSettings Fishing => _host.Settings.Fishing;

    // ===== Session =====
    public bool Running => _host.Macro.Running;
    public string ToggleText => Running ? "Stop fishing" : "Start fishing";
    public string Hotkey => _host.Settings.General.MacroHotkey;
    public string RunText => Running ? "Running" : "Stopped";

    public string Subtitle =>
        $"{(_host.Settings.FishingSetup is null ? "Where you stand" : "At your saved spot")} · {SettingsSummary.BaitName(Fishing.Bait)} selected";

    public string StatusText => _host.Macro.StatusText;
    public string SessionTime => _host.Macro.Elapsed.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
    public string Catches => _host.Macro.Minigames.ToString("N0", CultureInfo.InvariantCulture);

    private (string Label, int? Count) BaitTile()
    {
        var (_, common, legendary) = _host.BaitCounts;
        return Fishing.Bait switch
        {
            BaitChoice.Legendary => ("Legendary bait", legendary),
            BaitChoice.Common => ("Common bait", common),
            BaitChoice.Rare => ("Rare bait", null),
            _ => legendary is > 0 ? ("Legendary bait", legendary) : ("Common bait", common),
        };
    }

    public string BaitLabel => BaitTile().Label;
    public string BaitValue => BaitTile().Count is int n ? $"{n} / 300" : "—";

    public bool ShowProgress => Running && _host.Macro.Phase == FishingPhase.Reel;
    public double Progress => Math.Clamp(_host.Macro.LastProgress * 100, 0, 100);
    public string ProgressText => $"{Progress:0}%";

    // ===== Setup =====
    private string? _offsetsStatus;

    public bool RobloxReady => _host.IsAttached;
    public string RobloxDetail => RobloxReady ? $"Attached (PID {_host.ProcessId})" : "Open Grand Piece Online first";

    public bool OffsetsReady => _host.IsAttached && _host.OffsetsCount > 0 && _host.OffsetsMatch != false;
    public string OffsetsDetail => _offsetsStatus ?? (!_host.IsAttached ? "Checked once Roblox runs"
        : _host.OffsetsCount == 0 ? "No offsets loaded"
        : _host.OffsetsMatch == false ? "Roblox updated: update them"
        : _host.OffsetsMatch == true ? "Match this Roblox version" : "Loaded (version not listed)");
    public bool CanUpdateOffsets => _host.IsAttached && !OffsetsReady;

    public bool SpotSaved => _host.Settings.FishingSetup is not null;
    public string SpotTitle => SpotSaved ? "Fishing spot saved" : "Save your fishing spot";
    public string SpotDetail => _spotStatus ?? (SpotSaved ? "With camera view" : "Stand where you fish, then Save");
    public string SpotButtonText => SpotSaved ? "Save again" : "Save spot";

    public string SetupSummary
    {
        get
        {
            int ready = (RobloxReady ? 1 : 0) + (OffsetsReady ? 1 : 0) + (SpotSaved ? 1 : 0);
            return ready == 3 ? "All ready" : $"{ready} of 3 ready";
        }
    }

    // ===== Automations =====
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

    // ===== Overlay =====
    public bool ShowOverlay
    {
        get => _host.OverlayVisible;
        set { _host.OverlayVisible = value; OnPropertyChanged(); }
    }

    public string OverlayText =>
        $"Shown over Roblox · {SettingsSummary.OverlayPosition(_host.Settings.General.Placement)}. Clicks go through it.";

    public void Refresh() => RaiseAll();
}
