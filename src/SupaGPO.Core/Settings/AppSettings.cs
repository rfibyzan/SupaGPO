namespace SupaGPO.Core.Settings;

/// <summary>
/// Fishing automation GPO (rekonstruksi Grand Piece.exe): cast = tahan klik CastClickMs (asli 350 ms),
/// tunggu bite hingga BiteTimeoutSec (asli 17 s), jeda AfterCatchMs setelah minigame selesai.
/// AutoRefillBait/RefillAmount = isi ulang Common bait; AutoBuyLegBait = sub-tab Trading Hub (segera).
/// AutoWalkToBait = jalan ke penjual bait jika prompt tidak terjangkau; WalkTimeoutSec = batas aman.
/// </summary>
public sealed record FishingSettings(
    bool Enabled = false,
    int RodSlot = 1,
    int CastClickMs = 350,
    int BiteTimeoutSec = 17,
    bool AutoRefillBait = true,
    int RefillAmount = 5,
    int RefillEvery = 10,
    int AfterCatchMs = 700,
    bool AutoBuyLegBait = false,
    bool EquipOnStart = false,
    bool AutoWalkToBait = false,
    int WalkTimeoutSec = 20,
    bool AutoCraft = false,
    int CraftEvery = 25,
    string CraftRoutePath = "",
    int CraftClicks = 1,
    double? BaitVendorX = null,
    double? BaitVendorZ = null,
    int GuiInsetY = 0,
    SupaGPO.Core.Fishing.RefillTrigger RefillWhen = SupaGPO.Core.Fishing.RefillTrigger.CommonAtOrBelow,
    int RefillThreshold = 9,
    bool RefillFillToMax = true,
    bool AutoSellFish = false,
    int SellEveryCatches = 25,
    SupaGPO.Core.Fishing.BaitChoice Bait = SupaGPO.Core.Fishing.BaitChoice.Auto,
    bool RestoreCamera = true,
    bool SellCommon = true,
    bool SellRare = true,
    bool SellEpic = true,
    bool SellLegendary = false)
{
    /// <summary>The rarities Sell fish may sell.</summary>
    public IReadOnlySet<SupaGPO.Core.Fishing.FishRarity> SellRarities() =>
        SupaGPO.Core.Fishing.FishSellPolicy.RaritiesFrom(SellCommon, SellRare, SellEpic, SellLegendary);
}

/// <summary>
/// Saved fishing spot (original: SavedFishingSetup, CaptureFishingCamera, CaptureFishingCursor):
/// character position and facing, camera look, and the cast cursor as a fraction of the client area.
/// CamLookX/Z = horizontal camera direction; CamLookY = Y of the unit LookVector (tilt) and CamDistance =
/// camera to HumanoidRootPart (zoom). Both are null on spots saved before they were recorded.
/// </summary>
public sealed record FishingSetup(
    double X, double Y, double Z,
    double CharLookX, double CharLookZ,
    double CamLookX, double CamLookZ,
    double CursorU, double CursorV,
    DateTime CapturedAtUtc,
    double? CamLookY = null,
    double? CamDistance = null)
{
    /// <summary>The saved camera as an alignment target.</summary>
    public SupaGPO.Core.Fishing.CameraTarget CameraTarget() =>
        new(Math.Atan2(CamLookX, CamLookZ), CamLookY is double y ? Math.Asin(Math.Clamp(y, -1, 1)) : null, CamDistance);
}

/// <summary>
/// Loot automation: AutoOpenChests + AutoStoreChestFruits (from Grand Piece.exe strings).
/// FruitSpawnNotifier posts named fruit spawn notices to the webhook while the app is open.
/// </summary>
public sealed record LootSettings(bool Enabled = false, bool AutoOpenChests = true, bool AutoStoreFruits = true,
    bool FruitSpawnNotifier = false);

/// <summary>General: macro hotkey (Start/Stop, default F3 seperti Grand Piece.exe), overlay visibility and position.</summary>
public sealed record GeneralSettings(
    string MacroHotkey = "F3",
    bool ShowOverlay = true,
    SupaGPO.Core.Overlay.OverlayAnchor OverlayAnchor = SupaGPO.Core.Overlay.OverlayAnchor.BottomCenter,
    int OverlayOffsetX = 0,
    int OverlayOffsetY = SupaGPO.Core.Overlay.OverlayPlacement.EdgeMargin)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public SupaGPO.Core.Overlay.OverlayPlacement Placement => new(OverlayAnchor, OverlayOffsetX, OverlayOffsetY);
}

/// <summary>Discord webhook events; the status report goes out every StatusReportMinutes (5–240) while fishing runs.</summary>
public sealed record WebhookSettings(
    string WebhookUrl = "",
    bool FishingStarted = true,
    bool FishingStopped = true,
    bool CatchNotify = false,
    bool StatusReport = true,
    int StatusReportMinutes = 30);

/// <summary>Offsets source URL.</summary>
public sealed record OffsetsSettings(string ProviderUrl = OffsetsSettings.DefaultProviderUrl)
{
    // Default mengikuti SupaZero: imtheo (format dumper langsung, tanpa wrapper).
    // GitHub Astro (wrapper RbxDumperV2) tetap didukung parser sebagai legacy.
    public const string DefaultProviderUrl = "https://offsets.imtheo.lol/offsets.json";
    public const string LegacyProviderUrl = "https://raw.githubusercontent.com/5ran/astro-launcher-releases2/main/offsets/offsets.json";
}

/// <summary>Akar preferensi. Immutable sub-records replaced whole via setter, firing Changed.</summary>
public sealed class AppSettings
{
    public event Action<string>? Changed;

    private T Set<T>(ref T field, T value, string name) where T : class
    {
        value ??= field;
        if (ReferenceEquals(field, value)) return field;
        field = value;
        Changed?.Invoke(name);
        return field;
    }

    /// <summary>Versi migrasi preferensi (0 = file lama belum dimigrasi;1 = sudah).</summary>
    private int _prefsVersion;
    public int PrefsVersion
    {
        get => _prefsVersion;
        set { if (_prefsVersion == value) return; _prefsVersion = value; Changed?.Invoke(nameof(PrefsVersion)); }
    }

    private FishingSettings _fishing = new();
    public FishingSettings Fishing { get => _fishing; set => Set(ref _fishing, value, nameof(Fishing)); }

    private FishingSetup? _fishingSetup;
    /// <summary>Saved fishing spot; null until the user saves one.</summary>
    public FishingSetup? FishingSetup
    {
        get => _fishingSetup;
        set { if (Equals(_fishingSetup, value)) return; _fishingSetup = value; Changed?.Invoke(nameof(FishingSetup)); }
    }

    private LootSettings _loot = new();
    public LootSettings Loot { get => _loot; set => Set(ref _loot, value, nameof(Loot)); }

    private GeneralSettings _general = new();
    public GeneralSettings General { get => _general; set => Set(ref _general, value, nameof(General)); }

    private WebhookSettings _webhook = new();
    public WebhookSettings Webhook { get => _webhook; set => Set(ref _webhook, value, nameof(Webhook)); }

    private OffsetsSettings _offsets = new();
    public OffsetsSettings Offsets { get => _offsets; set => Set(ref _offsets, value, nameof(Offsets)); }
}
