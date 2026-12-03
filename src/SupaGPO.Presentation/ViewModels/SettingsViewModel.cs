using System.Windows.Input;
using Avalonia.Threading;
using SupaGPO.Core.Input;
using SupaGPO.Core.Overlay;
using SupaGPO.Core.Settings;

namespace SupaGPO.Presentation.ViewModels;

/// <summary>One cell of the 3 × 3 overlay position picker.</summary>
public sealed class AnchorCell(OverlayAnchor anchor, SettingsViewModel owner) : ObservableObject
{
    public OverlayAnchor Anchor { get; } = anchor;
    public string Name { get; } = SettingsSummary.AnchorName(anchor);
    public bool Selected => owner.Placement.Anchor == Anchor;
    /// <summary>What a screen reader says for the cell.</summary>
    public string AccessibleName => Selected ? $"Overlay position {Name}, selected" : $"Overlay position {Name}";
    public ICommand PickCommand { get; } = new RelayCommand(_ => owner.PickAnchor(anchor));
    public void Raise()
    {
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(AccessibleName));
    }
}

/// <summary>Settings tab: overlay position, hotkey, offsets, and the advanced tools (refill test, GUI dump, own route).</summary>
public class SettingsViewModel : ObservableObject, IPageViewModel
{
    private readonly RuntimeHost _host = App.Host;
    private string _toolStatus = "";
    private string _offsetsStatus = "";
    private string _offsetsUrl;
    private bool _bindingKey;
    private DispatcherTimer? _bindTimer;

    public List<AnchorCell> AnchorCells { get; }

    public ICommand DragOverlayCommand { get; }
    public ICommand ChangeHotkeyCommand { get; }
    public ICommand UpdateOffsetsCommand { get; }
    public ICommand ReloadOffsetsCommand { get; }
    public ICommand TestRefillCommand { get; }
    public ICommand DumpGuiCommand { get; }
    public ICommand SaveVendorCommand { get; }
    public ICommand RecordRouteCommand { get; }
    public ICommand CancelRecordCommand { get; }
    public ICommand ImportRouteCommand { get; }
    public ICommand UseBuiltInRouteCommand { get; }
    public ICommand ForgetSpotCommand { get; }

    public SettingsViewModel()
    {
        AnchorCells = Enum.GetValues<OverlayAnchor>().Select(a => new AnchorCell(a, this)).ToList();
        _offsetsUrl = string.IsNullOrWhiteSpace(_host.Settings.Offsets.ProviderUrl)
            ? OffsetsSettings.DefaultProviderUrl
            : _host.Settings.Offsets.ProviderUrl;

        DragOverlayCommand = new RelayCommand(_ => _host.RequestOverlayAdjust());
        ChangeHotkeyCommand = new RelayCommand(_ => BeginKeybindCapture());
        UpdateOffsetsCommand = new RelayCommand(async _ =>
        {
            OffsetsStatus = "Updating…";
            var (ok, msg) = await _host.UpdateAndSaveOffsetsAsync(string.IsNullOrWhiteSpace(OffsetsUrl) ? null : OffsetsUrl.Trim());
            OffsetsStatus = msg;
            RaiseOffsets();
        });
        ReloadOffsetsCommand = new RelayCommand(_ =>
        {
            OffsetsStatus = _host.ReloadOffsets()
                ? $"Reloaded {_host.OffsetsCount} offsets from {_host.OffsetsFilePath}."
                : "No offsets file found.";
            RaiseOffsets();
        });
        TestRefillCommand = new RelayCommand(async _ =>
        {
            ToolStatus = "Testing the bait refill… (focus Roblox)";
            await _host.TestBaitRefillAsync();
            ToolStatus = "Bait refill test finished. Details are in the log.";
        });
        DumpGuiCommand = new RelayCommand(_ => ToolStatus = _host.DumpGui());
        SaveVendorCommand = new RelayCommand(_ => ToolStatus = _host.SaveBaitVendorSpot());
        RecordRouteCommand = new RelayCommand(_ =>
        {
            ToolStatus = _host.RecordingRoute ? _host.StopRouteRecording(save: true) : _host.StartRouteRecording();
            RaiseRoute();
        });
        CancelRecordCommand = new RelayCommand(_ => { ToolStatus = _host.StopRouteRecording(save: false); RaiseRoute(); });
        ImportRouteCommand = new RelayCommand(_ => { _host.InvalidateRoute(); ToolStatus = _host.ImportRouteFromOriginal(); RaiseRoute(); });
        UseBuiltInRouteCommand = new RelayCommand(_ => { ToolStatus = _host.UseBuiltInRoute(); RaiseRoute(); });
        ForgetSpotCommand = new RelayCommand(_ => { ToolStatus = _host.RemoveFishingSetup(); OnPropertyChanged(nameof(HasSpot)); });
    }

    // ===== Overlay =====
    public bool ShowOverlay
    {
        get => _host.OverlayVisible;
        set { _host.OverlayVisible = value; OnPropertyChanged(); }
    }

    public OverlayPlacement Placement => _host.OverlayPlacement;
    public string PositionText => SettingsSummary.OverlayPosition(Placement);

    public void PickAnchor(OverlayAnchor anchor)
    {
        _host.OverlayPlacement = OverlayPlacement.For(anchor);
        RaiseOverlay();
    }

    private void RaiseOverlay()
    {
        OnPropertyChanged(nameof(PositionText));
        foreach (var c in AnchorCells) c.Raise();
    }

    // ===== Hotkey =====
    public string Hotkey => _host.MacroHotkey;
    public bool BindingKey => _bindingKey;
    public string HotkeyButtonText => _bindingKey ? "Press a key… (Esc cancels)" : "Change";
    /// <summary>What a screen reader says for the hotkey button.</summary>
    public string HotkeyAccessibleName => _bindingKey ? "Start / stop hotkey: press a key, Esc cancels" : $"Start / stop hotkey {Hotkey}, change";

    private void BeginKeybindCapture()
    {
        if (_bindingKey) return;
        _bindingKey = true;
        _host.HotkeyCaptureActive = true;
        RaiseHotkey();
        _bindTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _bindTimer.Tick += OnBindTick;
        _bindTimer.Start();
    }

    private void OnBindTick(object? sender, EventArgs e)
    {
        if (HotkeyService.IsVkDown(0x1B)) { EndKeybindCapture(null); return; }
        foreach (ushort vk in HotkeyMap.CapturableKeys)
        {
            if (!HotkeyService.IsVkDown(vk)) continue;
            EndKeybindCapture(HotkeyMap.Name(vk));
            return;
        }
    }

    private void EndKeybindCapture(string? key)
    {
        if (_bindTimer is not null) { _bindTimer.Stop(); _bindTimer.Tick -= OnBindTick; _bindTimer = null; }
        _host.HotkeyCaptureActive = false;
        _bindingKey = false;
        if (key is not null) _host.MacroHotkey = key;
        RaiseHotkey();
    }

    private void RaiseHotkey()
    {
        OnPropertyChanged(nameof(Hotkey));
        OnPropertyChanged(nameof(BindingKey));
        OnPropertyChanged(nameof(HotkeyButtonText));
        OnPropertyChanged(nameof(HotkeyAccessibleName));
    }

    // ===== Offsets =====
    public bool OffsetsOk => _host.OffsetsCount > 0 && _host.OffsetsMatch != false;

    public string OffsetsTitle => _host.OffsetsCount == 0 ? "No offsets loaded"
        : _host.OffsetsMatch == false ? "Roblox was updated: update the offsets"
        : _host.RobloxVersion is { } v && _host.OffsetsMatch == true ? $"Matches {Short(v)}"
        : _host.IsAttached ? "Loaded (version not listed)" : "Loaded · checked once Roblox runs";

    public string OffsetsDetail
    {
        get
        {
            string text = $"{_host.OffsetsCount} offsets loaded";
            try
            {
                if (File.Exists(_host.OffsetsFilePath))
                {
                    var at = File.GetLastWriteTime(_host.OffsetsFilePath);
                    text += at.Date == DateTime.Today ? " · updated today" : $" · updated {at:d MMM}";
                }
            }
            catch (IOException) { }
            return text;
        }
    }

    private static string Short(string version) => version.Length > 16 ? version[..16] : version;

    public string OffsetsUrl
    {
        get => _offsetsUrl;
        set => Set(ref _offsetsUrl, value);
    }

    public string OffsetsStatus
    {
        get => _offsetsStatus;
        private set { Set(ref _offsetsStatus, value); OnPropertyChanged(nameof(HasOffsetsStatus)); }
    }

    public bool HasOffsetsStatus => _offsetsStatus.Length > 0;

    private void RaiseOffsets()
    {
        OnPropertyChanged(nameof(OffsetsOk));
        OnPropertyChanged(nameof(OffsetsTitle));
        OnPropertyChanged(nameof(OffsetsDetail));
    }

    // ===== Advanced =====
    public bool AutoWalkToBait
    {
        get => _host.Settings.Fishing.AutoWalkToBait;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { AutoWalkToBait = value }; OnPropertyChanged(); }
    }

    public decimal WalkTimeoutSec
    {
        get => _host.Settings.Fishing.WalkTimeoutSec;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { WalkTimeoutSec = (int)Math.Clamp(value, 5, 120) }; OnPropertyChanged(); }
    }

    public string RouteText => _host.RecordingRoute
        ? $"Recording… {_host.RecordedPoints} points. Walk to Blacksmith Sen: it stops at his prompt."
        : _host.Source switch
        {
            RouteSource.Own => "Using your own route",
            RouteSource.BuiltIn => "Using the built-in route",
            RouteSource.Auto => "Finding the path automatically",
            _ => "No route: record one",
        };

    public bool HasSpot => _host.Settings.FishingSetup is not null;

    public bool RecordingRoute => _host.RecordingRoute;
    public bool HasOwnRoute => !_host.RecordingRoute && _host.Source == RouteSource.Own;
    public bool NotRecording => !_host.RecordingRoute;
    public string RecordButtonText => _host.RecordingRoute ? "Stop & save" : "Record";

    private void RaiseRoute()
    {
        OnPropertyChanged(nameof(RouteText));
        OnPropertyChanged(nameof(RecordingRoute));
        OnPropertyChanged(nameof(HasOwnRoute));
        OnPropertyChanged(nameof(NotRecording));
        OnPropertyChanged(nameof(RecordButtonText));
    }

    public string ToolStatus
    {
        get => _toolStatus;
        private set { Set(ref _toolStatus, value); OnPropertyChanged(nameof(HasToolStatus)); }
    }

    public bool HasToolStatus => _toolStatus.Length > 0;

    private bool _wasRecording;

    public void Refresh()
    {
        RaiseOffsets();
        RaiseOverlay();
        OnPropertyChanged(nameof(ShowOverlay));
        if (!_bindingKey) { OnPropertyChanged(nameof(Hotkey)); OnPropertyChanged(nameof(HotkeyAccessibleName)); }
        RaiseRoute();
        // A recording that stopped by itself at Sen reports its result here.
        if (_wasRecording && !_host.RecordingRoute) ToolStatus = _host.RouteRecordStatus;
        _wasRecording = _host.RecordingRoute;
    }
}
