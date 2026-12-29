using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using SupaGPO.Core.Fishing;
using SupaGPO.Core.Navigation;
using SupaGPO.Core.Roblox;
using SupaGPO.Core.Diagnostics;
using SupaGPO.Core.Input;
using SupaGPO.Core.Settings;
using SupaGPO.Core.Visual;
using SupaGPO.Core.Process;
using SupaGPO.Core.Net;
using SupaGPO.Core.Offsets;
using SupaGPO.Core.Fruit;

namespace SupaGPO.Presentation;

public sealed class RuntimeHost : IDisposable
{
    private readonly JsonPreferenceStore _store;
    private readonly SettingsAutoSaver _autoSaver;
    private readonly ProcessAttacher _attacher = new();
    private readonly InputDriver _input = new();
    private readonly WebhookDispatcher _webhook;
    private readonly Core.Overlay.OverlayViewModel _overlayVm = new();
    private OffsetsSnapshot _offsets;
    private readonly OffsetsUpdateService _offsetsUpdate = new(new HttpClient());
    private readonly string _offsetsFilePath;
    private string _offsetsSource;
    private SharedOffsetsFile? _sharedOffsets;
    private readonly GdiGameScreen _screen = new();
    private readonly RobloxMemoryReader _reader;
    private readonly GpoCharacterReader _characterReader;
    private readonly GpoNavigator _navigator;
    private readonly IFishingSensors _sensors;
    private readonly GpoFishingMacro _macro;
    private HotkeyService _hotkey;
    private readonly Timer _hotkeyTimer;
    private readonly Timer _attachTimer;
    private readonly Timer _fruitTimer;
    private readonly FruitSpawnNotifier _fruitNotifier;
    private int _fruitPolling;

    public AppSettings Settings { get; }
    public ProcessAttacher Attacher => _attacher;
    public InputDriver Input => _input;
    public WebhookDispatcher Webhook => _webhook;
    public Core.Overlay.OverlayViewModel OverlayVm => _overlayVm;
    public OffsetsSnapshot Offsets => _offsets;
    public OffsetsUpdateService OffsetsUpdateService => _offsetsUpdate;
    /// <summary>File the current offsets came from: the shared dump, or SupaGPO's own copy.</summary>
    public string OffsetsFilePath => _offsetsSource;
    public RobloxMemoryReader Reader => _reader;
    public IFishingSensors Sensors => _sensors;
    public GpoFishingMacro Macro => _macro;
    public HotkeyService Hotkey => _hotkey;

    public bool IsAttached => _reader.IsAttached;
    public int ProcessId => _reader.ProcessId;

    public RuntimeHost()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var settingsDir = Path.Combine(appData, "SupaGPO");
        _offsetsFilePath = Path.Combine(settingsDir, "offsets.json");
        _store = new JsonPreferenceStore(settingsDir);
        Settings = _store.Load();
        _autoSaver = new SettingsAutoSaver(Settings, _store);
        MigratePrefs();

        _offsetsSource = _offsetsFilePath;
        _offsets = OffsetsSnapshot.LoadFromFile(_offsetsFilePath) ?? OffsetsSnapshot.Load("{}");
        if (_offsets.Count == 0 && SharedOffsets.FindNewest() is { } newest
            && OffsetsSnapshot.LoadFromFile(newest.Path) is { } sharedCopy)
        {
            _offsets = sharedCopy;
            _offsetsSource = newest.Path;
        }
        var providerUrl = !string.IsNullOrWhiteSpace(Settings.Offsets.ProviderUrl)
            ? Settings.Offsets.ProviderUrl
            : OffsetsSettings.DefaultProviderUrl;
        if (_offsets.Count == 0 && !string.IsNullOrWhiteSpace(providerUrl))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var (ok, msg) = await UpdateAndSaveOffsetsAsync(providerUrl);
                    AppLog.Line($"Auto offsets result: ok={ok}, msg={msg}");
                }
                catch (Exception ex)
                {
                    AppLog.Error("Auto offsets", ex);
                }
            });
        }

        _webhook = new WebhookDispatcher(new HttpClient());
        _reader = new RobloxMemoryReader(_attacher, _offsets);
        _characterReader = new GpoCharacterReader(_reader);
        _navigator = new GpoNavigator(_input, _characterReader);
        _sensors = new RobloxFishingSensors(_reader, visualReel: null, () => Settings.Loot);
        var debug = new ReelDebugDumper(Path.Combine(settingsDir, "debug"));
        _settingsDir = settingsDir;
        var walker = new RouteWalker(_input, CharacterPosition, () => _characterReader.CameraLook);
        var fishingUi = new FishingUiReader(_characterReader.Instances, LocalPlayerForReel);
        var baitGui = new FishingBaitGui(_characterReader.Instances, LocalPlayerForReel);
        _camera = new CameraAligner(new InputCameraMouse(_input), ReadCameraPose);
        _facing = new FacingAligner(_input, () => { _characterReader.Refresh(); return _characterReader.CharacterLook; },
            () => _characterReader.CameraLook);
        var baitSelector = new FishingBaitSelector(() => baitGui.Read(Settings.Fishing.Bait), new GuiClicker(_input));
        _baitShop = new BaitShopGui(_characterReader.Instances, LocalPlayerForReel, baitGui);
        var fishSeller = new FishSellerGui(_characterReader.Instances, LocalPlayerForReel, _baitShop, baitGui);
        _senGui = new SenCraftGui(_characterReader.Instances, LocalPlayerForReel, _baitShop, baitGui, fishSeller);
        var craft = new LegendaryCraftRunner(_input, walker, CharacterPosition, () => _characterReader.Character,
            () => _screen.GetClientRect(ProcessId),
            _senGui, new GuiClicker(_input));
        var commonRefill = new CommonBaitRefill(_baitShop,
            _input, new GuiClicker(_input),
            () => new RefillPolicy(Settings.Fishing.RefillWhen, Settings.Fishing.RefillThreshold, Settings.Fishing.RefillEvery,
                Settings.Fishing.RefillFillToMax, Settings.Fishing.RefillAmount),
            () => _macro.TotalCatches);
        _macro = new GpoFishingMacro(_input, _screen, () => Settings.Fishing,
            () => (uint)Math.Max(0, ProcessId), () => Environment.TickCount64,
            autoThread: true, debug: debug,
            characterReader: _characterReader, navigator: _navigator,
            craft: craft, craftRoute: LoadCraftRoute, setup: () => Settings.FishingSetup,
            fishingUi: fishingUi.Read, baitSelector: baitSelector, commonRefill: commonRefill,
            rodEquipped: RodEquipped, spotWalker: walker, position: CharacterPosition,
            baitVendors: new BaitVendorLocator(_characterReader.Instances, _reader.ReadWorkspace, () => Environment.TickCount64),
            fishSell: new FishSellRunner(fishSeller,
                _input, new GuiClicker(_input),
                () => new FishSellPolicy(Settings.Fishing.AutoSellFish, Settings.Fishing.SellEveryCatches,
                    Rarities: Settings.Fishing.SellRarities()),
                () => _macro.TotalCatches),
            fishBuyer: new FishBuyerLocator(_characterReader.Instances, _reader.ReadWorkspace),
            camera: _camera, craftPaths: CraftPaths, facing: _facing);
        _spotEdit = new SpotEditSession(_input, walker, CharacterPosition, LoadCraftRoute, _camera, _facing,
            () => _screen.GetClientRect(ProcessId), fishingUi.Read, () => Settings.Fishing, _characterReader.Refresh);
        _geometry = new WorldGeometryReader(_characterReader.Instances, _reader.ReadWorkspace);
        _sen = new SenLocator(_characterReader.Instances, _reader.ReadWorkspace);
        _macro.StatusChanged += () =>
        {
            double v = _macro.Phase == FishingPhase.Reel ? _macro.LastProgress * 100 : -1;
            _overlayVm.Set("FISH", _macro.StatusText, false, v);
        };

        _hotkey = new HotkeyService(Settings.General.MacroHotkey);
        RegisterGlobalHotkey();

        _hotkeyTimer = new Timer(_ => PollHotkey(), null, Timeout.Infinite, Timeout.Infinite);
        _hotkeyTimer.Change(0, 50);

        AttachRoblox();

        _attachTimer = new Timer(_ => TryAutoAttach(), null, 2000, 2000);

        _fruitNotifier = new FruitSpawnNotifier(_characterReader.Instances, () => _characterReader.LocalPlayer);
        _fruitTimer = new Timer(_ => PollFruitSpawns(), null, 3000, 2000);

        _fishingWebhooks = new FishingWebhookNotifier(
            () => Settings.Webhook,
            StatusNow,
            (url, embed) => _webhook.SendPayloadAsync(url, new DiscordWebhookPayload("", [embed])),
            () => Environment.TickCount64);
        _macro.RunningChanged += running => { lock (_fishingWebhooks) _fishingWebhooks.OnRunningChanged(running); };
        _macro.MinigameCompleted += () => { lock (_fishingWebhooks) _fishingWebhooks.OnCatch(); };
        _webhookTimer = new Timer(_ => { lock (_fishingWebhooks) _fishingWebhooks.Tick(); }, null, 10_000, 10_000);
    }

    private readonly FishingWebhookNotifier _fishingWebhooks;
    private readonly Timer _webhookTimer;

    /// <summary>Account, Peli, Legendary bait and catches right now, for the status report webhook.</summary>
    public StatusSnapshot StatusNow()
    {
        string? account = null;
        try
        {
            long lp = IsAttached ? LocalPlayerForReel() : 0;
            if (IsAttached && lp != 0 && _characterReader.Instances.GetName(lp) is { Length: > 0 } name) account = name;
        }
        catch (Exception ex) { AppLog.Line($"Account name unavailable: {ex.Message}"); }
        var (peli, _, legendary) = BaitCounts;
        return new StatusSnapshot(account, peli, legendary, _macro.Minigames, _macro.Elapsed);
    }

    private BaitShopGui? _baitShop;
    private CameraAligner _camera = null!;
    private FacingAligner _facing = null!;
    private SpotEditSession _spotEdit = null!;

    private CameraPose? ReadCameraPose()
    {
        _characterReader.Refresh();
        return _characterReader.CameraPose;
    }
    private (int? Peli, int? Common, int? Legendary) _baitCounts;
    private long? _baitCountsAt;   // null until the first read
    private readonly object _baitCountsLock = new();

    /// <summary>Peli and bait counts read from the game, cached 2 s; null where unreadable (bait counts need the rod held).</summary>
    public (int? Peli, int? Common, int? Legendary) BaitCounts
    {
        get
        {
            lock (_baitCountsLock)
            {
                long now = Environment.TickCount64;
                if (_baitCountsAt is long at && now - at < 2000 || _baitShop is null) return _baitCounts;
                _baitCountsAt = now;
                try
                {
                    _baitCounts = IsAttached ? (_baitShop.Peli(), _baitShop.CommonCount(), _baitShop.LegendaryCount()) : default;
                }
                catch (Exception ex)
                {
                    AppLog.Line($"Bait counts unavailable: {ex.Message}");
                    _baitCounts = default;
                }
                return _baitCounts;
            }
        }
    }

    /// <summary>"Peli 12,663 · Common bait 281/300 · Legendary bait 279/300".</summary>
    public string BaitInfoText
    {
        get
        {
            if (!IsAttached) return "Roblox not attached.";
            var (peli, common, legendary) = BaitCounts;
            string Fmt(int? v) => v is int n ? n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "?";
            return $"Peli {Fmt(peli)} · Common bait {Fmt(common)}/300 · Legendary bait {Fmt(legendary)}/300"
                + (common is null ? " (bait counts show while the rod is held)" : "");
        }
    }

    /// <summary>
    /// The bait the session uses and how many are left: the chosen bait, or for Auto Legendary while any is left,
    /// else Common. Count is null when unreadable (bait counts need the rod held).
    /// </summary>
    public (string Label, int? Count) BaitTile()
    {
        var (_, common, legendary) = BaitCounts;
        return Settings.Fishing.Bait switch
        {
            BaitChoice.Legendary => ("Legendary bait", legendary),
            BaitChoice.Common => ("Common bait", common),
            BaitChoice.Rare => ("Rare bait", null),
            _ => legendary is > 0 ? ("Legendary bait", legendary) : ("Common bait", common),
        };
    }

    /// <summary>Roblox's client area on screen (physical pixels); null when not attached or minimized.</summary>
    public Core.Overlay.PixelRect? RobloxWindowRect
    {
        get
        {
            if (!IsAttached) return null;
            try
            {
                return _screen.GetClientRect(ProcessId) is { W: > 0, H: > 0 } r ? new Core.Overlay.PixelRect(r.X, r.Y, r.W, r.H) : null;
            }
            catch (Exception ex)
            {
                AppLog.Line($"Roblox window rect unavailable: {ex.Message}");
                return null;
            }
        }
    }

    /// <summary>Asks the app to open the overlay's drag-to-place mode.</summary>
    public event Action? OverlayAdjustRequested;
    public void RequestOverlayAdjust() => OverlayAdjustRequested?.Invoke();

    private long _reelPlayerCheckedAt;

    /// <summary>LocalPlayer for the fishing UI reader; re-resolved every 2 s so a rejoin is picked up.</summary>
    private long LocalPlayerForReel()
    {
        long now = Environment.TickCount64;
        if (_characterReader.LocalPlayer == 0 || now - _reelPlayerCheckedAt > 2000)
        {
            _reelPlayerCheckedAt = now;
            _characterReader.Refresh();
        }
        return _characterReader.LocalPlayer;
    }

    /// <summary>True when the character holds a Tool whose name contains "Rod"; null when the character cannot be read.</summary>
    private bool? RodEquipped()
    {
        if (LocalPlayerForReel() == 0) return null;
        long character = _characterReader.Character;
        if (character == 0) return null;
        var inst = _characterReader.Instances;
        return inst.GetChildren(character).Any(c => inst.GetClassName(c) == "Tool"
            && inst.GetName(c).Contains("Rod", StringComparison.OrdinalIgnoreCase));
    }

    private void MigratePrefs()
    {
        if (Settings.PrefsVersion < 1) MigratePrefsV1();
        if (Settings.PrefsVersion < 2)
        {
            // Original engine: 350 ms cast hold, 17-second bite watchdog.
            Settings.Fishing = Settings.Fishing with { CastClickMs = 350, BiteTimeoutSec = 17 };
            Settings.PrefsVersion = 2;
            AppLog.Line("Preferences migrated (cast 350 ms, bite watchdog 17 s).");
        }
        if (Settings.PrefsVersion < 3)
        {
            // The original maps GUI AbsolutePosition straight to client pixels (no top-bar inset).
            Settings.Fishing = Settings.Fishing with { GuiInsetY = 0 };
            Settings.PrefsVersion = 3;
            AppLog.Line("Preferences migrated (GUI inset 0).");
        }
        if (Settings.PrefsVersion < 4)
        {
            // Every-catch messages flood a channel; the status report replaces them.
            Settings.Webhook = Settings.Webhook with { CatchNotify = false };
            Settings.PrefsVersion = 4;
            AppLog.Line("Preferences migrated (catch webhook off, status report on).");
        }
    }

    private void MigratePrefsV1()
    {
        if (Settings.General.MacroHotkey == "F1")
            Settings.General = Settings.General with { MacroHotkey = "F3" };
        if (Settings.Fishing.EquipOnStart)
            Settings.Fishing = Settings.Fishing with { EquipOnStart = false };
        Settings.PrefsVersion = 1;
        AppLog.Line("Preferences migrated (hotkey F3, equip-on-start off).");
    }

    private void TryAutoAttach()
    {
        if (IsAttached && _attacher.HasExited && !_macro.Running)
        {
            AppLog.Line("Roblox closed. Waiting for it to open again.");
            _reader.Detach();
            _characterReader.Reset();
            StatusChanged?.Invoke();
        }
        if (IsAttached)
        {
            LoadSharedOffsets();
            return;
        }
        if (_reader.TryAttach(out _))
        {
            LoadSharedOffsets();
            AppLog.Line($"Auto-attach OK. {VersionStatus}");
            StatusChanged?.Invoke();
        }
    }

    /// <summary>
    /// Takes the shared dump made for the running Roblox build. Checked every attach tick, so a dump made while
    /// SupaGPO is open is picked up by itself; never swaps offsets under a running macro.
    /// </summary>
    private bool LoadSharedOffsets()
    {
        // _macro is still null when the first-run download starts from the constructor.
        if (_macro is null || _macro.Running || RobloxVersion is not { } live) return false;
        if (SharedOffsets.Find(live) is not { } file || file == _sharedOffsets) return false;
        _sharedOffsets = file;
        if (OffsetsSnapshot.LoadFromFile(file.Path) is not { HasVersionInfo: true } loaded || !loaded.MatchesRobloxVersion(live))
        {
            AppLog.Line($"Shared offsets ignored, not a valid dump for {live}: {file.Path}");
            return false;
        }
        UseOffsets(loaded, file.Path);
        return true;
    }

    private void UseOffsets(OffsetsSnapshot loaded, string source)
    {
        _offsets = loaded;
        _offsetsSource = source;
        _reader.OffsetsSnapshot = loaded;
        _characterReader.Reset();
        AppLog.Line($"Offsets loaded from {source} ({loaded.Count} entries).");
        AppLog.Line(VersionStatus);
        StatusChanged?.Invoke();
    }

    public void Toggle()
    {
        if (SpotSessionOpen && !_macro.Running)
        {
            AppLog.Line("Fishing not started: finish the fishing spot session first.");
            return;
        }
        if (OffsetsMatch == false && !_macro.Running)
        {
            AppLog.Line("Fishing not started: " + VersionStatus);
            return;
        }
        _macro.Toggle();
    }

    public string MacroHotkey
    {
        get => Settings.General.MacroHotkey;
        set
        {
            value = string.IsNullOrWhiteSpace(value) ? "F3" : value.Trim().ToUpperInvariant();
            Settings.General = Settings.General with { MacroHotkey = value };
            _hotkey = new HotkeyService(value);
            RegisterGlobalHotkey();
        }
    }

    public bool OverlayVisible
    {
        get => Settings.General.ShowOverlay;
        set
        {
            if (Settings.General.ShowOverlay == value) return;
            Settings.General = Settings.General with { ShowOverlay = value };
            OverlayVisibilityChanged?.Invoke(value);
        }
    }

    public event Action<bool>? OverlayVisibilityChanged;

    public void SetOverlayVisible(bool visible) => OverlayVisible = visible;

    /// <summary>Where the overlay sits over Roblox; setting it moves the overlay (<see cref="OverlayPlacementChanged"/>).</summary>
    public Core.Overlay.OverlayPlacement OverlayPlacement
    {
        get => Settings.General.Placement;
        set
        {
            Settings.General = Settings.General with
            {
                OverlayAnchor = value.Anchor, OverlayOffsetX = value.OffsetX, OverlayOffsetY = value.OffsetY,
            };
            OverlayPlacementChanged?.Invoke();
        }
    }

    public event Action? OverlayPlacementChanged;

    public void AttachRoblox()
    {
        var ok = _reader.TryAttach(out var status);
        if (ok) LoadSharedOffsets();
        AppLog.Line($"Attach: {status}");
        AppLog.Line(VersionStatus);
        if (ok) StatusChanged?.Invoke();
    }

    public string VersionStatus
    {
        get
        {
            if (!IsAttached) return "Version check: Roblox not attached.";
            string? live = _reader.GetRobloxVersion();
            if (string.IsNullOrEmpty(live)) return "Version check: Roblox version unknown.";
            if (!_offsets.HasVersionInfo)
                return $"Version check: offsets carry no version info (Roblox {live}).";
            return _offsets.MatchesRobloxVersion(live)
                ? $"Version check: offsets match Roblox {live}."
                : $"WARNING: no offsets for this Roblox version yet, run {SharedOffsets.DumpTool} (offsets target {_offsets.RobloxVersion}, Roblox is {live})";
        }
    }

    /// <summary>Running Roblox version, null when not attached or unreadable.</summary>
    public string? RobloxVersion => IsAttached && _reader.GetRobloxVersion() is { Length: > 0 } v ? v : null;

    /// <summary>True/false when the offsets' target version is known and compared; null otherwise.</summary>
    public bool? OffsetsMatch => RobloxVersion is { } live && _offsets.HasVersionInfo ? _offsets.MatchesRobloxVersion(live) : null;

    public int OffsetsCount => _offsets.Count;

    public void DetachRoblox() => _reader.Detach();

    /// <summary>Reads the offsets again: the shared dump for the running Roblox build, else SupaGPO's own file.</summary>
    public bool ReloadOffsets()
    {
        _sharedOffsets = null;
        if (LoadSharedOffsets()) return true;
        return ReloadOwnOffsets();
    }

    private bool ReloadOwnOffsets()
    {
        var loaded = OffsetsSnapshot.LoadFromFile(_offsetsFilePath);
        if (loaded is null) return false;
        UseOffsets(loaded, _offsetsFilePath);
        return true;
    }

    public async Task<(bool Ok, string Message)> UpdateAndSaveOffsetsAsync(string? url = null)
    {
        _sharedOffsets = null;
        if (LoadSharedOffsets()) return (true, $"Loaded {OffsetsCount} offsets for this Roblox version.");

        var target = string.IsNullOrWhiteSpace(url)
            ? Settings.Offsets.ProviderUrl
            : url;
        if (string.IsNullOrWhiteSpace(target))
            return (false, "No offsets URL configured.");
        var (ok, msg) = await _offsetsUpdate.TryUpdateAndSaveAsync(target, _offsetsFilePath);
        if (ok) ReloadOwnOffsets();
        if (!ok || OffsetsMatch == false)
            return (false, $"No offsets for this Roblox version yet. Join Dumper9000 once and run {SharedOffsets.DumpTool}.");
        return (ok, msg);
    }

    // Fishing setup / Auto Craft route / GUI dump

    private readonly string _settingsDir;
    private RecordedFishingRoute? _routeCache;
    private string? _routeCachePath;

    /// <summary>Roblox top-bar inset added to GUI AbsolutePosition when clicking (pixels).</summary>
    public int GuiInsetY
    {
        get => Settings.Fishing.GuiInsetY;
        set => Settings.Fishing = Settings.Fishing with { GuiInsetY = Math.Max(0, value) };
    }

    public string DefaultRoutePath => Path.Combine(_settingsDir, "fishing-crafting-route.json");

    private string RoutePath =>
        string.IsNullOrWhiteSpace(Settings.Fishing.CraftRoutePath) ? DefaultRoutePath : Settings.Fishing.CraftRoutePath;

    private System.Numerics.Vector3? CharacterPosition() =>
        _characterReader.Position is { } p ? new System.Numerics.Vector3((float)p.X, (float)p.Y, (float)p.Z) : null;

    private static readonly Lazy<RecordedFishingRoute?> BuiltInRoute = new(RecordedFishingRoute.LoadBuiltIn);

    /// <summary>
    /// The fishing → crafting route: the player's own recording (<see cref="RoutePath"/>) when it exists and parses,
    /// otherwise the one built into the app. The own file is cached per path; <see cref="InvalidateRoute"/> rereads it.
    /// </summary>
    public RecordedFishingRoute? LoadCraftRoute() => LoadOwnRoute() ?? BuiltInRoute.Value;

    /// <summary>The player's own recording, or null.</summary>
    private RecordedFishingRoute? LoadOwnRoute()
    {
        string path = RoutePath;
        if (_routeCachePath != path)
        {
            _routeCache = File.Exists(path) ? RecordedFishingRoute.LoadFromFile(path) : null;
            _routeCachePath = path;
        }
        return _routeCache;
    }

    public void InvalidateRoute() => _routeCachePath = null;

    /// <summary>
    /// Where Auto Craft walks from: the own route; the built-in one when the saved spot is on it; otherwise a path
    /// found from the spot (no setup needed, only a saved spot).
    /// </summary>
    public RouteSource Source
    {
        get
        {
            if (LoadOwnRoute() is not null) return RouteSource.Own;
            var spot = Settings.FishingSetup;
            var builtIn = BuiltInRoute.Value;
            if (spot is not null && (builtIn is null
                || builtIn.ValidateFishingSpot(new((float)spot.X, (float)spot.Y, (float)spot.Z)) is not null))
                return RouteSource.Auto;
            return builtIn is null ? RouteSource.None : RouteSource.BuiltIn;
        }
    }

    public string RouteSourceText => Source switch
    {
        RouteSource.Own => "Own route",
        RouteSource.BuiltIn => "Built in · nothing to set up",
        RouteSource.Auto => "Found automatically from your spot",
        _ => "No route: Auto Craft cannot run",
    };

    // Paths found by the pathfinder (when the built-in route does not fit the spot)

    private WorldGeometryReader _geometry = null!;
    private SenLocator _sen = null!;
    private System.Numerics.Vector3? _lastSen;

    /// <summary>How the next Auto Craft trip walks; null when there is no route and no saved spot.</summary>
    private ICraftPaths? CraftPaths() =>
        CraftPathChooser.Choose(LoadOwnRoute(), BuiltInRoute.Value, Settings.FishingSetup, CharacterPosition(),
            () => new PlannedCraftPaths(PlanPath, () => _lastSen = _sen.Find()));

    private NavPlan PlanPath(System.Numerics.Vector3 from, System.Numerics.Vector3 to)
    {
        var watch = Stopwatch.StartNew();
        const float margin = 60f;
        var min = new System.Numerics.Vector2(Math.Min(from.X, to.X) - margin, Math.Min(from.Z, to.Z) - margin);
        var max = new System.Numerics.Vector2(Math.Max(from.X, to.X) + margin, Math.Max(from.Z, to.Z) + margin);
        NavPlan plan;
        int parts = 0;
        try
        {
            var world = _geometry.Read(min, max, SenLocator.ModelPath);
            parts = world.Count;
            plan = NavPathfinder.Plan(world, from, to);
        }
        catch (Exception ex)
        {
            plan = new NavPlan(null, $"Path finding failed: {ex.Message}");
        }
        string leg = to == _lastSen ? "to Sen" : "back to spot";
        AppLog.Line(plan.Waypoints is { } w
            ? $"Path {leg}: {plan.Length:0} studs, {w.Count} waypoints, {parts} parts, {watch.ElapsedMilliseconds} ms"
            : $"Path {leg}: {plan.Error} ({parts} parts, {watch.ElapsedMilliseconds} ms)");
        WriteLastPath(from, to, plan);
        return plan;
    }

    private void WriteLastPath(System.Numerics.Vector3 from, System.Numerics.Vector3 to, NavPlan plan)
    {
        try
        {
            static string P(System.Numerics.Vector3 v) =>
                FormattableString.Invariant($"[{v.X:0.###},{v.Y:0.###},{v.Z:0.###}]");
            string dir = Path.Combine(_settingsDir, "debug");
            Directory.CreateDirectory(dir);
            string error = plan.Error is null ? "null" : System.Text.Json.JsonSerializer.Serialize(plan.Error);
            string points = string.Join(",", (plan.Waypoints ?? []).Select(P));
            File.WriteAllText(Path.Combine(dir, "last-path.json"),
                $"{{\"from\":{P(from)},\"to\":{P(to)},\"error\":{error},\"waypoints\":[{points}]}}");
        }
        catch (Exception ex) { AppLog.Line($"last-path.json not written: {ex.Message}"); }
    }

    /// <summary>Forgets the player's own route: Auto Craft goes back to the built-in one.</summary>
    public string UseBuiltInRoute()
    {
        try
        {
            if (File.Exists(DefaultRoutePath)) File.Delete(DefaultRoutePath);
        }
        catch (Exception ex) { return $"Could not remove the own route: {ex.Message}"; }
        if (!string.IsNullOrWhiteSpace(Settings.Fishing.CraftRoutePath))
            Settings.Fishing = Settings.Fishing with { CraftRoutePath = "" };
        InvalidateRoute();
        return Source switch
        {
            RouteSource.BuiltIn => "Using the built-in route.",
            RouteSource.Auto => "Own route removed. The path to Blacksmith Sen will be found from your spot.",
            _ => "Own route removed. No built-in route in this build.",
        };
    }

    // Route recording: walk from the fishing spot to Blacksmith Sen

    private SenCraftGui _senGui = null!;
    private readonly RouteRecorder _recorder = new();
    private readonly object _recordLock = new();
    private Timer? _recordTimer;

    public bool RecordingRoute => _recorder.Recording;
    public int RecordedPoints => _recorder.Count;

    /// <summary>Last result of a recording, for the Settings page (also set when it stops by itself at Sen).</summary>
    public string RouteRecordStatus { get; private set; } = "";

    /// <summary>Starts sampling the character's position every 100 ms; stops by itself at Sen's prompt.</summary>
    public string StartRouteRecording()
    {
        lock (_recordLock)
        {
            if (_macro.Running) return RouteRecordStatus = "Stop fishing first.";
            if (!IsAttached) return RouteRecordStatus = "Roblox is not attached.";
            if (_recorder.Recording) return RouteRecordStatus = "Already recording.";
            LocalPlayerForReel();
            if (CharacterPosition() is not { } at) return RouteRecordStatus = "Character not found: stand in the game first.";
            _recorder.Start(at, Environment.TickCount64);
            _recordTimer = new Timer(_ => RecordTick(), null, 100, 100);
            AppLog.Line("Route recording started.");
            return RouteRecordStatus = "Recording: walk from your fishing spot to Blacksmith Sen.";
        }
    }

    private void RecordTick()
    {
        bool atSen;
        lock (_recordLock)
        {
            if (!_recorder.Recording) return;
            try
            {
                if (CharacterPosition() is { } at) _recorder.Sample(at, Environment.TickCount64);
                atSen = _senGui.SenPromptVisible(out _);
            }
            catch (Exception ex) { AppLog.Line($"Route recording sample failed: {ex.Message}"); return; }
        }
        if (atSen) StopRouteRecording(save: true);
    }

    /// <summary>Stops recording; when <paramref name="save"/> the route becomes the own route (fishing spot → Sen).</summary>
    public string StopRouteRecording(bool save)
    {
        lock (_recordLock)
        {
            _recordTimer?.Dispose();
            _recordTimer = null;
            if (!_recorder.Recording) return RouteRecordStatus;
            if (!save)
            {
                _recorder.Cancel();
                return RouteRecordStatus = "Recording cancelled.";
            }
            try
            {
                int points = _recorder.Count;
                string json = _recorder.Finish();
                Directory.CreateDirectory(_settingsDir);
                File.WriteAllText(DefaultRoutePath, json);
                if (!string.IsNullOrWhiteSpace(Settings.Fishing.CraftRoutePath))
                    Settings.Fishing = Settings.Fishing with { CraftRoutePath = "" };
                InvalidateRoute();
                AppLog.Line($"Route recorded: {points} points → {DefaultRoutePath}");
                return RouteRecordStatus = $"Route saved ({points} points). Auto Craft uses it now.";
            }
            catch (InvalidOperationException ex)
            {
                _recorder.Cancel();
                return RouteRecordStatus = ex.Message;
            }
            catch (Exception ex)
            {
                _recorder.Cancel();
                AppLog.Error("Route save", ex);
                return RouteRecordStatus = $"Could not save the route: {ex.Message}";
            }
        }
    }

    /// <summary>
    /// Copies the newest fishing-crafting-route.json from the original macro's unpacked runtime
    /// (%LOCALAPPDATA%\AstroGpoTrickOrTreat\Runtime\*\map) into SupaGPO's settings folder.
    /// </summary>
    public string ImportRouteFromOriginal()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstroGpoTrickOrTreat", "Runtime");
        var source = Directory.Exists(root)
            ? Directory.GetFiles(root, "fishing-crafting-route.json", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;
        if (source is null) return "No recorded route found in the original macro's runtime folder.";
        if (RecordedFishingRoute.LoadFromFile(source) is not { } route) return $"Route at {source} is invalid.";
        Directory.CreateDirectory(_settingsDir);
        File.Copy(source, DefaultRoutePath, overwrite: true);
        _routeCachePath = null;
        if (!string.IsNullOrWhiteSpace(Settings.Fishing.CraftRoutePath))
            Settings.Fishing = Settings.Fishing with { CraftRoutePath = "" };
        return $"Route imported: {route.Samples.Count} samples, checkpoints {string.Join(", ", route.Checkpoints.Keys)}.";
    }

    /// <summary>Forgets the saved fishing spot: fishing then casts where the character stands.</summary>
    public string RemoveFishingSetup()
    {
        if (_macro.Running) return "Stop fishing before removing the fishing spot.";
        if (Settings.FishingSetup is null) return "No fishing spot saved.";
        Settings.FishingSetup = null;
        AppLog.Line("Fishing spot removed.");
        return "Fishing spot removed. Fishing will cast where you stand (Auto Craft needs a saved spot).";
    }

    /// <summary>Saves position, facing and camera as the fishing spot; (u, v) is the tapped point in the Roblox client area (0..1).</summary>
    public string SaveFishingSetup(double u, double v)
    {
        if (!IsAttached) return "Roblox not attached.";
        _characterReader.Refresh();
        if (_characterReader.Position is not { } p) return "Cannot read character position.";
        if (_characterReader.CameraLook is not { } cam) return "Cannot read fishing camera.";
        if (u is < 0 or > 1 || v is < 0 or > 1) return "Tap inside the Roblox window.";
        var look = _characterReader.CharacterLook ?? cam;
        var pose = _characterReader.CameraPose;
        Settings.FishingSetup = new FishingSetup(p.X, p.Y, p.Z, look.X, look.Z, cam.X, cam.Z, u, v, DateTime.UtcNow,
            _characterReader.CameraLook3?.Y, pose?.Distance);
        string msg = $"Fishing spot saved at ({p.X:0.0}, {p.Y:0.0}, {p.Z:0.0}), cursor {u:P0}/{v:P0}";
        msg += pose is { } cp
            ? $", camera tilt {cp.Pitch * 180 / Math.PI:0}° zoom {cp.Distance:0.0} studs."
            : ". Camera tilt/zoom could not be read (only its direction is restored).";
        if (LoadOwnRoute() is { } route && route.ValidateFishingSpot(new((float)p.X, (float)p.Y, (float)p.Z)) is { } warn)
            msg += " Auto Craft: " + warn + ".";
        else if (Source == RouteSource.Auto)
            msg += " Auto Craft will find the path to Blacksmith Sen from here.";
        AppLog.Line(msg);
        return msg;
    }

    private readonly object _spotLock = new();
    private int _spotRun;   // bumped to stop a running session loop

    /// <summary>The open fishing spot session: Save (tap the water) or Edit (walk back, move the circle).</summary>
    public SpotSessionKind SpotSession { get; private set; }
    public bool SpotSessionOpen => SpotSession != SpotSessionKind.None;
    public SpotEditSession SpotEdit => _spotEdit;

    /// <summary>The last session result for Home, with when it was set.</summary>
    public (string Text, DateTime At)? SpotMessage { get; private set; }

    /// <summary>Raised on any thread when a session opens, closes, or its step changes.</summary>
    public event Action? SpotSessionChanged;

    public string? CanStartSpotSession() =>
        !IsAttached ? "Roblox not attached."
        : _macro.Running ? "Stop fishing first."
        : SpotSessionOpen ? "Finish the fishing spot session first."
        : null;

    /// <summary>Opens the Save session; null when it opened, else why not.</summary>
    public string? OpenSpotSave()
    {
        if (CanStartSpotSession() is { } reason) return reason;
        SetSpotSession(SpotSessionKind.Save);
        return null;
    }

    /// <summary>Opens the Edit session and starts walking back to the saved spot; null when it started, else why not.</summary>
    public string? BeginSpotEdit()
    {
        if (CanStartSpotSession() is { } reason) return reason;
        if (Settings.FishingSetup is not { } spot) return "Save a fishing spot first.";
        if (!FocusRoblox()) return "Could not focus the Roblox window.";
        SetSpotSession(SpotSessionKind.Edit);
        RunSpotEdit(now => _spotEdit.Begin(spot, now));
        return null;
    }

    /// <summary>Casts once at (u, v) of the Roblox client area and takes the line back; only while adjusting.</summary>
    public bool TestCastSpot(double u, double v)
    {
        if (SpotSession != SpotSessionKind.Edit) return false;
        lock (_spotLock)
            if (!_spotEdit.TestCast(u, v)) return false;
        FocusRoblox();
        SpotSessionChanged?.Invoke();
        RunSpotEdit(null);
        return true;
    }

    /// <summary>
    /// Closes the session. With <paramref name="save"/>: Save stores the whole spot with (u, v) as its click point,
    /// Edit stores only the new click point.
    /// </summary>
    public void EndSpotSession(bool save = false, double u = 0, double v = 0)
    {
        if (!SpotSessionOpen) return;
        Interlocked.Increment(ref _spotRun);
        if (SpotSession == SpotSessionKind.Edit)
        {
            lock (_spotLock) _spotEdit.Cancel();
            if (save && Settings.FishingSetup is { } s)
            {
                Settings.FishingSetup = s with { CursorU = u, CursorV = v };
                string msg = $"Cast point moved to {u:P0}/{v:P0}.";
                AppLog.Line(msg);
                SpotMessage = (msg, DateTime.UtcNow);
            }
        }
        else if (save) SpotMessage = (SaveFishingSetup(u, v), DateTime.UtcNow);
        SetSpotSession(SpotSessionKind.None);
    }

    private void SetSpotSession(SpotSessionKind kind)
    {
        SpotSession = kind;
        SpotSessionChanged?.Invoke();
    }

    private bool FocusRoblox() =>
        _screen.GetClientRect(ProcessId) is { W: > 0, H: > 0 } && _input.TryFocusWindow(_screen.Handle, (uint)ProcessId);

    /// <summary>Steps the Edit session on a background loop until it waits for the player, fails or is closed.</summary>
    private void RunSpotEdit(Func<long, bool>? begin)
    {
        int run = Interlocked.Increment(ref _spotRun);
        Task.Run(async () =>
        {
            await Task.Delay(300);   // let Roblox take focus before keys and drags
            (SpotEditState, string) last = default;
            try
            {
                while (run == _spotRun)
                {
                    int wait;
                    lock (_spotLock)
                    {
                        if (run != _spotRun) break;
                        if (begin is not null) { begin(Environment.TickCount64); begin = null; wait = 10; }
                        else if (_spotEdit.State is SpotEditState.Adjust or SpotEditState.Failed
                                 or SpotEditState.Cancelled or SpotEditState.Idle) break;
                        else wait = _spotEdit.Step(Environment.TickCount64);
                    }
                    if ((_spotEdit.State, _spotEdit.Status) != last)
                    {
                        last = (_spotEdit.State, _spotEdit.Status);
                        SpotSessionChanged?.Invoke();
                    }
                    await Task.Delay(wait);
                }
            }
            catch (Exception ex)
            {
                AppLog.Line($"Fishing spot session failed: {ex}");
                SpotMessage = ($"Fishing spot session stopped: {ex.Message}", DateTime.UtcNow);
                EndSpotSession();
                return;
            }
            if (run == _spotRun) SpotSessionChanged?.Invoke();
        });
    }

    /// <summary>Saves the current position as the Common Fish Bait vendor spot (stand next to its E prompt).</summary>
    public string SaveBaitVendorSpot()
    {
        if (!IsAttached) return "Roblox not attached.";
        _characterReader.Refresh();
        if (_characterReader.Position is not { } p) return "Cannot read character position.";
        Settings.Fishing = Settings.Fishing with { BaitVendorX = p.X, BaitVendorZ = p.Z };
        return $"Bait vendor spot saved at ({p.X:0.0}, {p.Z:0.0}).";
    }

    /// <summary>Writes the LocalPlayer tree (PlayerGui, Backpack) to a text file for GUI-name calibration.</summary>
    public string DumpGui()
    {
        if (!IsAttached) return "Roblox not attached.";
        _characterReader.Refresh();
        long lp = _characterReader.LocalPlayer;
        if (lp == 0) return "LocalPlayer not found (check offsets).";
        string dir = Path.Combine(_settingsDir, "debug");
        Directory.CreateDirectory(dir);
        string stamp = $"{DateTime.Now:yyyyMMdd-HHmmss}";
        // Short dump of the GUIs the macro reads; the full (8000-node) tree goes to a separate file.
        string path = Path.Combine(dir, $"gui-dump-{stamp}.txt");
        File.WriteAllText(path, GuiTreeDumper.DumpFocused(_characterReader.Instances, lp));
        File.WriteAllText(Path.Combine(dir, $"gui-dump-full-{stamp}.txt"), GuiTreeDumper.Dump(_characterReader.Instances, lp));
        AppLog.Line($"GUI dump written: {path}");
        return $"GUI dump written: {path}";
    }

    /// <summary>
    /// Focuses Roblox and turns/zooms the camera back to the saved fishing spot's, the same step the
    /// macro runs before each cast.
    /// </summary>
    public async Task<string> RestoreCameraNowAsync()
    {
        if (!IsAttached) return "Roblox not attached.";
        if (_macro.Running) return "Stop fishing first (the macro restores the camera before casting).";
        if (Settings.FishingSetup is not { } s) return "Save a fishing spot first.";
        if (_screen.GetClientRect(ProcessId) is not PixelRect c || c.W <= 0 || c.H <= 0) return "Roblox window not found.";
        if (!_input.TryFocusWindow(_screen.Handle, (uint)ProcessId)) return "Could not focus the Roblox window.";
        int x = c.X + (int)Math.Round(s.CursorU * c.W), y = c.Y + (int)Math.Round(s.CursorV * c.H);
        return await Task.Run(async () =>
        {
            await Task.Delay(300); // let Roblox take focus before the right-drag
            _camera.Reset();
            var target = s.CameraTarget();
            for (int i = 0; i < 200; i++)
            {
                var state = _camera.Step(target, x, y);
                if (state != CameraAlignState.Working) break;
                await Task.Delay(CameraAligner.SettleMs);
            }
            string note = target.Pitch is null ? " (spot saved without tilt/zoom: save it again to restore them)" : "";
            AppLog.Line($"Camera restore test: {_camera.Status}");
            return _camera.Status + note;
        });
    }

    public async Task TestBaitRefillAsync()
    {
        AppLog.Line("TEST BAIT: === METHOD ENTRY ===");
        if (!IsAttached) { AppLog.Line("TEST BAIT: Roblox not attached"); return; }
        if (_macro.Running) { AppLog.Line("TEST BAIT: Macro is running, stop first"); return; }
        var s = Settings.Fishing with { AutoWalkToBait = false };
        if (!s.AutoRefillBait) { AppLog.Line("TEST BAIT: AutoRefillBait is disabled"); return; }
        AppLog.Line($"TEST BAIT: CharacterReader={_characterReader.GetHashCode()} (walk disabled for test)");
        var debug = new ReelDebugDumper(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SupaGPO", "debug"));
        var controller = new BaitRefillController(_input, _screen, () => s, _characterReader, _navigator, debug);
        long now = Environment.TickCount64; controller.Start(now);
        
        AppLog.Line("TEST BAIT: Calling Refresh...");
        _characterReader.Refresh();
        AppLog.Line("TEST BAIT: Refresh returned");
        var startPos = _characterReader.Position.HasValue ? (_characterReader.Position.Value.X, _characterReader.Position.Value.Z) : (0.0, 0.0);
        var camLook = _characterReader.CameraLook ?? (0.0, 0.0);
        AppLog.Line($"TEST BAIT: Start at ({startPos.Item1:0},{startPos.Item2:0}) CamLook=({camLook.Item1:F2},{camLook.Item2:F2}) HasData={_characterReader.HasData}");
        
        bool finished = false; int stepCount = 0;
        while (!finished && stepCount < 2000)
        {
            now = Environment.TickCount64;
            PixelRect? rect = _screen.GetClientRect(ProcessId);
            if (rect is not PixelRect r) { await Task.Delay(50); stepCount++; continue; }
            
            if (stepCount % 20 == 0)
            {
                _characterReader.Refresh();
                if (_characterReader.HasData)
                {
                    var pos = _characterReader.Position!.Value;
                    var look = _characterReader.CameraLook ?? (0.0, 0.0);
                    AppLog.Line($"TEST BAIT: Pos=({pos.X:F1},{pos.Z:F1}) Look=({look.Item1:F2},{look.Item2:F2}) State={controller.State}");
                }
                else
                {
                    AppLog.Line($"TEST BAIT: No character data! State={controller.State}");
                }
            }
            
            var (sleep, status) = controller.Step(now, r);
            if (stepCount % 20 == 0) AppLog.Line($"TEST BAIT: {controller.State} - {status}");
            if (controller.Finished)
            {
                finished = true;
                if (controller.FullBait) AppLog.Line("TEST BAIT: Bait penuh (teks merah), backoff");
                else if (controller.Failed) AppLog.Line("TEST BAIT: Gagal (timeout/tidak ada dialog)");
                else AppLog.Line("TEST BAIT: Selesai berhasil");
            }
            await Task.Delay(Math.Max(10, sleep)); stepCount++;
        }
        if (!finished) AppLog.Line("TEST BAIT: Timeout keseluruhan");
        _navigator.ReleaseAll();
    }

    /// <summary>Last fruit spawn notifier result, shown in the Webhook tab.</summary>
    public string FruitSpawnStatus { get; private set; } = "Fruit spawn notifier is off.";

    /// <summary>
    /// Original FruitSpawnNotifier: while this app is open, posts each named fruit spawn notice
    /// to the user's webhook. Runs independently of the fishing macro.
    /// </summary>
    private void PollFruitSpawns()
    {
        if (Interlocked.Exchange(ref _fruitPolling, 1) == 1) return;
        try
        {
            if (!Settings.Loot.FruitSpawnNotifier) { FruitSpawnStatus = "Fruit spawn notifier is off."; return; }
            if (!IsAttached) { FruitSpawnStatus = "Waiting for Roblox."; return; }
            // The macro thread refreshes the character reader while fishing; refresh it here otherwise.
            if (!_macro.Running || _characterReader.LocalPlayer == 0) _characterReader.Refresh();
            if (_characterReader.LocalPlayer == 0) { FruitSpawnStatus = "Waiting for local player."; return; }

            var spawns = _fruitNotifier.Poll(Environment.TickCount64);
            if (spawns.Count == 0)
            {
                if (!FruitSpawnStatus.StartsWith("Last:", StringComparison.Ordinal)) FruitSpawnStatus = "Watching spawn notifications.";
                return;
            }

            string url = Settings.Webhook.WebhookUrl;
            foreach (var spawn in spawns)
            {
                AppLog.Line($"Fruit spawned: {spawn}");
                FruitSpawnStatus = $"Last: {spawn} ({DateTime.Now:t})";
                if (!WebhookDispatcher.IsDiscordWebhookUrl(url)) continue;
                var embed = new DiscordEmbed($"Fruit spawned: {spawn.Fruit}",
                    spawn.Location is null ? spawn.Text : $"Location: {spawn.Location}",
                    color: 0xF5A623, timestamp: DateTime.UtcNow.ToString("o"));
                _ = SendFruitWebhookAsync(url, embed);
            }
        }
        catch (Exception ex)
        {
            AppLog.Line($"Fruit spawn notifier error: {ex.Message}");
        }
        finally
        {
            Volatile.Write(ref _fruitPolling, 0);
        }
    }

    private async Task SendFruitWebhookAsync(string url, DiscordEmbed embed)
    {
        try
        {
            bool ok = await _webhook.SendPayloadAsync(url, new DiscordWebhookPayload("", [embed]));
            if (!ok) AppLog.Line("Fruit spawn webhook rejected.");
        }
        catch (Exception ex)
        {
            AppLog.Line($"Fruit spawn webhook failed: {ex.Message}");
        }
    }

    private void PollHotkey()
    {
        EndSpotSessionIfRobloxGone();
        if (_globalHotkey is not null) return;   // Windows reports presses through GlobalHotkey
        if (HotkeyCaptureActive) { _hotkeyWasDown = _hotkey.IsHotkeyPressed(); return; }

        bool down = _hotkey.IsHotkeyPressed();
        if (down && !_hotkeyWasDown)
        {
            Toggle();
            AppLog.Line($"Hotkey toggled -> fishing={_macro.Running}");
        }
        _hotkeyWasDown = down;
    }

    private GlobalHotkey? _globalHotkey;

    /// <summary>
    /// Registers the Start / Stop hotkey with Windows, which catches the short taps remote-control apps send;
    /// falls back to polling (<see cref="PollHotkey"/>) when another app already holds the key.
    /// </summary>
    private void RegisterGlobalHotkey()
    {
        _globalHotkey?.Dispose();
        _globalHotkey = new GlobalHotkey(_hotkey.VirtualKey, OnGlobalHotkey);
        if (_globalHotkey.Registered) return;
        AppLog.Line($"Hotkey {_hotkey.HotkeyName} is used by another app: checking the key every 50 ms instead (short remote taps can be missed).");
        _globalHotkey.Dispose();
        _globalHotkey = null;
    }

    private void OnGlobalHotkey()
    {
        if (HotkeyCaptureActive) return;
        Toggle();
        AppLog.Line($"Hotkey toggled -> fishing={_macro.Running}");
    }

    private long _spotWindowCheckAt;

    /// <summary>Roblox closed or its window is gone: a session layer must not stay over the desktop.</summary>
    private void EndSpotSessionIfRobloxGone()
    {
        if (!SpotSessionOpen || Environment.TickCount64 < _spotWindowCheckAt) return;
        _spotWindowCheckAt = Environment.TickCount64 + 1000;
        if (IsAttached && RobloxWindowRect is not null) return;
        SpotMessage = ("Roblox closed: the fishing spot session ended.", DateTime.UtcNow);
        EndSpotSession();
    }

    private volatile bool _hotkeyWasDown;
    public volatile bool HotkeyCaptureActive;
    public event Action? StatusChanged;

    public void Dispose()
    {
        _fruitTimer.Dispose();
        _webhookTimer.Dispose();
        _recordTimer?.Dispose();
        _attachTimer.Dispose();
        _hotkeyTimer.Dispose();
        _globalHotkey?.Dispose();
        _macro.Stop();
        _autoSaver.Dispose();
        _reader.Dispose();
        _attacher.Dispose();
    }
}

/// <summary>Where the Auto Craft route comes from.</summary>
public enum RouteSource { Own, BuiltIn, Auto, None }

public enum SpotSessionKind { None, Save, Edit }
