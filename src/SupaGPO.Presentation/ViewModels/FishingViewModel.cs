using System.Windows.Input;

namespace SupaGPO.Presentation.ViewModels;

public class FishingViewModel : ObservableObject, IPageViewModel
{
    private readonly RuntimeHost _host = App.Host;
    private int _subTab;
    private string _offsetsStatus = "";

    public List<string> SubTabs { get; } = new() { "General", "Auto Craft (Sen)", "Auto buy leg bait (Trading Hub)" };

    public int SubTab
    {
        get => _subTab;
        set
        {
            if (Set(ref _subTab, Math.Clamp(value, 0, SubTabs.Count - 1)))
            {
                OnPropertyChanged(nameof(IsGeneral));
                OnPropertyChanged(nameof(IsLegBait));
                OnPropertyChanged(nameof(IsCraft));
            }
        }
    }

    public bool IsGeneral => SubTab == 0;
    public bool IsCraft => SubTab == 1;
    public bool IsLegBait => SubTab == 2;

    public ICommand ToggleCommand { get; }
    public ICommand AttachCommand { get; }
    public ICommand UpdateOffsetsCommand { get; }
    public ICommand TestBaitRefillCommand { get; }
    public ICommand SaveSetupCommand { get; }
    public ICommand RemoveSetupCommand { get; }
    public ICommand SaveVendorCommand { get; }
    public ICommand ImportRouteCommand { get; }
    public ICommand DumpGuiCommand { get; }
    public ICommand RestoreCameraCommand { get; }

    public FishingViewModel()
    {
        ToggleCommand = new RelayCommand(_ => _host.Toggle());
        AttachCommand = new RelayCommand(_ => { _host.AttachRoblox(); Refresh(); });
        ChangeKeybindCommand = new RelayCommand(_ => BeginKeybindCapture());
        UpdateOffsetsCommand = new RelayCommand(async _ =>
        {
            OffsetsStatus = "Updating offsets...";
            var (ok, msg) = await _host.UpdateAndSaveOffsetsAsync();
            OffsetsStatus = msg;
            OnPropertyChanged(nameof(VersionText));
        });
        TestBaitRefillCommand = new RelayCommand(async _ =>
        {
            OffsetsStatus = "Testing bait refill...";
            await _host.TestBaitRefillAsync();
            OffsetsStatus = "Test bait refill completed";
        });
        SaveSetupCommand = new RelayCommand(async _ =>
        {
            for (int i = 3; i > 0; i--)
            {
                ToolStatus = $"Move cursor over your fishing cast position… {i}";
                await Task.Delay(1000);
            }
            ToolStatus = _host.SaveFishingSetup();
            OnPropertyChanged(nameof(SetupText));
            OnPropertyChanged(nameof(HasSetup));
            OnPropertyChanged(nameof(CanRemoveSetup));
        });
        RemoveSetupCommand = new RelayCommand(_ =>
        {
            ToolStatus = _host.RemoveFishingSetup();
            OnPropertyChanged(nameof(SetupText));
            OnPropertyChanged(nameof(HasSetup));
            OnPropertyChanged(nameof(CanRemoveSetup));
        });
        SaveVendorCommand = new RelayCommand(_ => ToolStatus = _host.SaveBaitVendorSpot());
        ImportRouteCommand = new RelayCommand(_ => { ToolStatus = _host.ImportRouteFromOriginal(); OnPropertyChanged(nameof(RouteText)); });
        DumpGuiCommand = new RelayCommand(_ => ToolStatus = _host.DumpGui());
        RestoreCameraCommand = new RelayCommand(async _ =>
        {
            ToolStatus = "Restoring the saved fishing camera…";
            ToolStatus = await _host.RestoreCameraNowAsync();
        });
    }

    public bool RestoreCamera
    {
        get => _host.Settings.Fishing.RestoreCamera;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { RestoreCamera = value }; OnPropertyChanged(); }
    }

    public bool Running => _host.Macro.Running;
    public string ToggleText => Running ? "Stop fishing" : $"Start fishing · {_host.Settings.General.MacroHotkey}";
    public string StatusText => _host.Macro.StatusText;
    public string SessionText => _host.Macro.SessionText;
    public string VersionText => _host.VersionStatus.Replace("Version check: ", "");

    public string OffsetsStatus
    {
        get => _offsetsStatus;
        set => Set(ref _offsetsStatus, value);
    }

    public int RodSlot
    {
        get => _host.Settings.Fishing.RodSlot;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { RodSlot = (int)value }; OnPropertyChanged(); }
    }

    public bool EquipOnStart
    {
        get => _host.Settings.Fishing.EquipOnStart;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { EquipOnStart = value }; OnPropertyChanged(); }
    }

    public bool ShowOverlay
    {
        get => _host.OverlayVisible;
        set { _host.OverlayVisible = value; OnPropertyChanged(); }
    }

    private bool _bindingKey;
    private Avalonia.Threading.DispatcherTimer? _bindTimer;

    public bool BindingKey
    {
        get => _bindingKey;
        private set { if (Set(ref _bindingKey, value)) OnPropertyChanged(nameof(KeybindButtonText)); }
    }

    public string KeybindButtonText => BindingKey
        ? "Press any key... (Esc cancels)"
        : $"Change keybind ({_host.Settings.General.MacroHotkey})";

    public ICommand ChangeKeybindCommand { get; }

    public string MacroHotkey
    {
        get => _host.MacroHotkey;
        set { _host.MacroHotkey = value; OnPropertyChanged(); OnPropertyChanged(nameof(ToggleText)); OnPropertyChanged(nameof(KeybindButtonText)); }
    }

    private void BeginKeybindCapture()
    {
        if (BindingKey) return;
        BindingKey = true;
        _host.HotkeyCaptureActive = true;
        _bindTimer = new Avalonia.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(30)
        };
        _bindTimer.Tick += OnBindTick;
        _bindTimer.Start();
    }

    private void OnBindTick(object? sender, EventArgs e)
    {
        if (SupaGPO.Core.Input.HotkeyService.IsVkDown(0x1B)) { EndKeybindCapture(null); return; }
        foreach (ushort vk in SupaGPO.Core.Input.HotkeyMap.CapturableKeys)
        {
            if (SupaGPO.Core.Input.HotkeyService.IsVkDown(vk))
            {
                EndKeybindCapture(SupaGPO.Core.Input.HotkeyMap.Name(vk));
                return;
            }
        }
    }

    private void EndKeybindCapture(string? key)
    {
        if (_bindTimer is not null) { _bindTimer.Stop(); _bindTimer.Tick -= OnBindTick; _bindTimer = null; }
        _host.HotkeyCaptureActive = false;
        BindingKey = false;
        if (key is not null) MacroHotkey = key;
        Refresh();
    }

    public int BiteTimeoutSec
    {
        get => _host.Settings.Fishing.BiteTimeoutSec;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { BiteTimeoutSec = (int)value }; OnPropertyChanged(); }
    }

    public bool AutoRefillBait
    {
        get => _host.Settings.Fishing.AutoRefillBait;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { AutoRefillBait = value }; OnPropertyChanged(); }
    }

    public bool AutoWalkToBait
    {
        get => _host.Settings.Fishing.AutoWalkToBait;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { AutoWalkToBait = value }; OnPropertyChanged(); }
    }

    public int WalkTimeoutSec
    {
        get => _host.Settings.Fishing.WalkTimeoutSec;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { WalkTimeoutSec = (int)value }; OnPropertyChanged(); }
    }

    public int RefillAmount
    {
        get => _host.Settings.Fishing.RefillAmount;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { RefillAmount = (int)value }; OnPropertyChanged(); }
    }

    public int RefillEvery
    {
        get => _host.Settings.Fishing.RefillEvery;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { RefillEvery = (int)value }; OnPropertyChanged(); }
    }

    /// <summary>Order matches <see cref="SupaGPO.Core.Fishing.BaitChoice"/>.</summary>
    public List<string> BaitOptions { get; } = new()
    {
        "Auto (Legendary, then Common)", "Legendary Fish Bait", "Rare Fish Bait", "Common Fish Bait",
    };

    public int BaitIndex
    {
        get => (int)_host.Settings.Fishing.Bait;
        set
        {
            var bait = Enum.IsDefined(typeof(SupaGPO.Core.Fishing.BaitChoice), value)
                ? (SupaGPO.Core.Fishing.BaitChoice)value
                : SupaGPO.Core.Fishing.BaitChoice.Auto;
            _host.Settings.Fishing = _host.Settings.Fishing with { Bait = bait };
            OnPropertyChanged();
        }
    }

    public List<string> RefillWhenOptions { get; } = new() { "Common bait left at or below X", "Every N catches" };

    public int RefillWhenIndex
    {
        get => (int)_host.Settings.Fishing.RefillWhen;
        set
        {
            var when = value == 1 ? SupaGPO.Core.Fishing.RefillTrigger.EveryCatches : SupaGPO.Core.Fishing.RefillTrigger.CommonAtOrBelow;
            _host.Settings.Fishing = _host.Settings.Fishing with { RefillWhen = when };
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsRefillByCount));
            OnPropertyChanged(nameof(IsRefillByCatches));
        }
    }

    public string BaitInfoText => _host.BaitInfoText;

    public bool AutoSellFish
    {
        get => _host.Settings.Fishing.AutoSellFish;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { AutoSellFish = value }; OnPropertyChanged(); }
    }

    public int SellEveryCatches
    {
        get => _host.Settings.Fishing.SellEveryCatches;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { SellEveryCatches = Math.Max(1, value) }; OnPropertyChanged(); }
    }

    public bool IsRefillByCount => RefillWhenIndex == 0;
    public bool IsRefillByCatches => RefillWhenIndex == 1;

    public int RefillThreshold
    {
        get => _host.Settings.Fishing.RefillThreshold;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { RefillThreshold = Math.Clamp(value, 0, 299) }; OnPropertyChanged(); }
    }

    public bool RefillFillToMax
    {
        get => _host.Settings.Fishing.RefillFillToMax;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { RefillFillToMax = value }; OnPropertyChanged(); }
    }

    public bool AutoBuyLegBait
    {
        get => _host.Settings.Fishing.AutoBuyLegBait;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { AutoBuyLegBait = value }; OnPropertyChanged(); }
    }

    private string _toolStatus = "";
    public string ToolStatus
    {
        get => _toolStatus;
        set => Set(ref _toolStatus, value);
    }

    public bool HasSetup => _host.Settings.FishingSetup is not null;
    public bool CanRemoveSetup => HasSetup && !Running;

    public string SetupText => _host.Settings.FishingSetup is { } s
        ? $"Saved spot: ({s.X:0.0}, {s.Y:0.0}, {s.Z:0.0}) · cursor {s.CursorU:P0} / {s.CursorV:P0} · " +
          (s.CamLookY is double y && s.CamDistance is double d
              ? $"camera tilt {Math.Asin(Math.Clamp(y, -1, 1)) * 180 / Math.PI:0}° zoom {d:0.0} studs · "
              : "camera direction only (save again for tilt/zoom) · ") +
          $"{s.CapturedAtUtc.ToLocalTime():g}"
        : "No fishing spot saved: fishing casts where you stand.";

    public string RouteText => _host.LoadCraftRoute() is { } r
        ? $"Route: {r.Samples.Count} samples · checkpoints {string.Join(", ", r.Checkpoints.Keys)}"
        : $"No crafting route (expected at {_host.DefaultRoutePath}).";

    public bool AutoCraft
    {
        get => _host.Settings.Fishing.AutoCraft;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { AutoCraft = value }; OnPropertyChanged(); }
    }

    public int CraftEvery
    {
        get => _host.Settings.Fishing.CraftEvery;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { CraftEvery = Math.Max(1, value) }; OnPropertyChanged(); }
    }

    public int CraftClicks
    {
        get => _host.Settings.Fishing.CraftClicks;
        set { _host.Settings.Fishing = _host.Settings.Fishing with { CraftClicks = Math.Max(1, value) }; OnPropertyChanged(); }
    }

    public int GuiInsetY
    {
        get => _host.GuiInsetY;
        set { _host.GuiInsetY = Math.Max(0, value); OnPropertyChanged(); }
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Running));
        OnPropertyChanged(nameof(CanRemoveSetup));
        OnPropertyChanged(nameof(BaitInfoText));
        OnPropertyChanged(nameof(ToggleText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(SessionText));
        OnPropertyChanged(nameof(VersionText));
    }
}