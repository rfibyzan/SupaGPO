using System.Windows.Input;
using SupaGPO.Core.Fishing;
using SupaGPO.Core.Settings;

namespace SupaGPO.Presentation.ViewModels;

/// <summary>Automation tab: fishing options, bait refill, selling and Auto Craft, each bound to <see cref="FishingSettings"/>.</summary>
public class AutomationViewModel : ObservableObject, IPageViewModel
{
    private readonly RuntimeHost _host = App.Host;
    private string? _cameraStatus;

    public ICommand RestoreCameraNowCommand { get; }

    public AutomationViewModel()
    {
        RestoreCameraNowCommand = new RelayCommand(async _ =>
        {
            _cameraStatus = "Restoring the saved camera…";
            OnPropertyChanged(nameof(CameraHint));
            _cameraStatus = await _host.RestoreCameraNowAsync();
            OnPropertyChanged(nameof(CameraHint));
        });
    }

    private FishingSettings F => _host.Settings.Fishing;

    private void Update(Func<FishingSettings, FishingSettings> change, params string[] alsoChanged)
    {
        _host.Settings.Fishing = change(F);
        foreach (var name in alsoChanged) OnPropertyChanged(name);
    }

    // Fishing
    /// <summary>Order matches <see cref="BaitChoice"/>.</summary>
    public List<string> BaitOptions { get; } =
        Enum.GetValues<BaitChoice>().Select(SettingsSummary.BaitName).ToList();

    public int BaitIndex
    {
        get => (int)F.Bait;
        set => Update(f => f with { Bait = Enum.IsDefined(typeof(BaitChoice), value) ? (BaitChoice)value : BaitChoice.Auto }, nameof(BaitIndex));
    }

    public decimal RodSlot
    {
        get => F.RodSlot;
        set => Update(f => f with { RodSlot = (int)Math.Clamp(value, 1, 9) }, nameof(RodSlot));
    }

    public decimal BiteTimeoutSec
    {
        get => F.BiteTimeoutSec;
        set => Update(f => f with { BiteTimeoutSec = (int)Math.Clamp(value, 5, 120) }, nameof(BiteTimeoutSec));
    }

    public bool EquipOnStart
    {
        get => F.EquipOnStart;
        set => Update(f => f with { EquipOnStart = value }, nameof(EquipOnStart));
    }

    public bool RestoreCamera
    {
        get => F.RestoreCamera;
        set => Update(f => f with { RestoreCamera = value }, nameof(RestoreCamera));
    }

    public bool HasSpot => _host.Settings.FishingSetup is not null;
    public string CameraHint => _cameraStatus ?? (HasSpot
        ? "Before each cast"
        : "Save your fishing spot on Home first");

    // Refill Common bait
    public bool AutoRefillBait
    {
        get => F.AutoRefillBait;
        set => Update(f => f with { AutoRefillBait = value }, nameof(AutoRefillBait));
    }

    public List<string> RefillWhenOptions { get; } = new() { "Bait runs low", "Every N catches" };

    public int RefillWhenIndex
    {
        get => F.RefillWhen == RefillTrigger.EveryCatches ? 1 : 0;
        set => Update(f => f with { RefillWhen = value == 1 ? RefillTrigger.EveryCatches : RefillTrigger.CommonAtOrBelow },
            nameof(RefillWhenIndex), nameof(IsRefillLow), nameof(IsRefillEvery));
    }

    public bool IsRefillLow => RefillWhenIndex == 0;
    public bool IsRefillEvery => RefillWhenIndex == 1;

    public decimal RefillThreshold
    {
        get => F.RefillThreshold;
        set => Update(f => f with { RefillThreshold = (int)Math.Clamp(value, 0, 299) }, nameof(RefillThreshold));
    }

    public decimal RefillEvery
    {
        get => F.RefillEvery;
        set => Update(f => f with { RefillEvery = (int)Math.Max(1, value) }, nameof(RefillEvery));
    }

    public bool RefillFillToMax
    {
        get => F.RefillFillToMax;
        set => Update(f => f with { RefillFillToMax = value }, nameof(RefillFillToMax), nameof(ShowRefillAmount));
    }

    public bool ShowRefillAmount => !RefillFillToMax;

    public decimal RefillAmount
    {
        get => F.RefillAmount;
        set => Update(f => f with { RefillAmount = (int)Math.Clamp(value, 1, 300) }, nameof(RefillAmount));
    }

    // Sell fish
    public bool AutoSellFish
    {
        get => F.AutoSellFish;
        set => Update(f => f with { AutoSellFish = value }, nameof(AutoSellFish));
    }

    public decimal SellEveryCatches
    {
        get => F.SellEveryCatches;
        set => Update(f => f with { SellEveryCatches = (int)Math.Max(1, value) }, nameof(SellEveryCatches));
    }

    public bool SellCommon
    {
        get => F.SellCommon;
        set => Update(f => f with { SellCommon = value }, nameof(SellCommon));
    }

    public bool SellRare
    {
        get => F.SellRare;
        set => Update(f => f with { SellRare = value }, nameof(SellRare));
    }

    public bool SellEpic
    {
        get => F.SellEpic;
        set => Update(f => f with { SellEpic = value }, nameof(SellEpic));
    }

    public bool SellLegendary
    {
        get => F.SellLegendary;
        set => Update(f => f with { SellLegendary = value }, nameof(SellLegendary));
    }

    // Auto Craft
    public bool AutoCraft
    {
        get => F.AutoCraft;
        set => Update(f => f with { AutoCraft = value }, nameof(AutoCraft));
    }

    public decimal CraftEvery
    {
        get => F.CraftEvery;
        set => Update(f => f with { CraftEvery = (int)Math.Max(1, value) }, nameof(CraftEvery));
    }

    public string RouteSourceText => _host.RouteSourceText;
    public bool RouteMissing => _host.Source == RouteSource.None;

    public void Refresh()
    {
        OnPropertyChanged(nameof(HasSpot));
        OnPropertyChanged(nameof(CameraHint));
        OnPropertyChanged(nameof(RouteSourceText));
        OnPropertyChanged(nameof(RouteMissing));
    }
}
