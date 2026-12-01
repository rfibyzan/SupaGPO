using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using SupaGPO.Core.Fishing;
using SupaGPO.Core.Roblox;
using SupaGPO.Core.Diagnostics;
using SupaGPO.Core.Input;
using SupaGPO.Core.Settings;
using SupaGPO.Core.Visual;
using SupaGPO.Core.Process;
using SupaGPO.Core.Net;
using SupaGPO.Core.Offsets;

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
    private readonly GdiGameScreen _screen = new();
    private readonly RobloxMemoryReader _reader;
    private readonly GpoCharacterReader _characterReader;
    private readonly GpoNavigator _navigator;
    private readonly IFishingSensors _sensors;
    private readonly GpoFishingMacro _macro;
    private HotkeyService _hotkey;
    private readonly Timer _hotkeyTimer;
    private readonly Timer _attachTimer;

    public AppSettings Settings { get; }
    public ProcessAttacher Attacher => _attacher;
    public InputDriver Input => _input;
    public WebhookDispatcher Webhook => _webhook;
    public Core.Overlay.OverlayViewModel OverlayVm => _overlayVm;
    public OffsetsSnapshot Offsets => _offsets;
    public OffsetsUpdateService OffsetsUpdateService => _offsetsUpdate;
    public string OffsetsFilePath => _offsetsFilePath;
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

        _offsets = OffsetsSnapshot.LoadFromFile(_offsetsFilePath)
            ?? OffsetsSnapshot.Load("{}");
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
        var craftMenu = new GuiCraftMenu(_characterReader.Instances, () => _characterReader.LocalPlayer,
            () => _screen.GetClientRect(ProcessId), () => GuiInsetY);
        var craft = new LegendaryCraftRunner(_input, walker, CharacterPosition, () => _characterReader.Character,
            () => _screen.GetClientRect(ProcessId), craftMenu);
        _macro = new GpoFishingMacro(_input, _screen, () => Settings.Fishing,
            () => (uint)Math.Max(0, ProcessId), () => Environment.TickCount64,
            autoThread: true, debug: debug,
            characterReader: _characterReader, navigator: _navigator,
            craft: craft, craftRoute: LoadCraftRoute, setup: () => Settings.FishingSetup);
        _macro.StatusChanged += () =>
        {
            double v = _macro.Phase == FishingPhase.Reel ? _macro.LastProgress * 100 : -1;
            _overlayVm.Set("FISH", _macro.StatusText, false, v);
        };

        _hotkey = new HotkeyService(Settings.General.MacroHotkey);

        _hotkeyTimer = new Timer(_ => PollHotkey(), null, Timeout.Infinite, Timeout.Infinite);
        _hotkeyTimer.Change(0, 50);

        AttachRoblox();

        _attachTimer = new Timer(_ => TryAutoAttach(), null, 2000, 2000);
    }

    private void MigratePrefs()
    {
        if (Settings.PrefsVersion >= 1) return;
        if (Settings.General.MacroHotkey == "F1")
            Settings.General = Settings.General with { MacroHotkey = "F3" };
        if (Settings.Fishing.EquipOnStart)
            Settings.Fishing = Settings.Fishing with { EquipOnStart = false };
        Settings.PrefsVersion = 1;
        AppLog.Line("Preferences migrated (hotkey F3, equip-on-start off).");
    }

    private void TryAutoAttach()
    {
        if (IsAttached) return;
        if (_reader.TryAttach(out _))
        {
            AppLog.Line($"Auto-attach OK. {VersionStatus}");
            StatusChanged?.Invoke();
        }
    }

    public void Toggle() => _macro.Toggle();

    public string MacroHotkey
    {
        get => Settings.General.MacroHotkey;
        set
        {
            value = string.IsNullOrWhiteSpace(value) ? "F3" : value.Trim().ToUpperInvariant();
            Settings.General = Settings.General with { MacroHotkey = value };
            _hotkey = new HotkeyService(value);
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

    public void AttachRoblox()
    {
        var ok = _reader.TryAttach(out var status);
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
                : $"WARNING: Roblox version changed - update offsets! (offsets target {_offsets.RobloxVersion}, Roblox is {live})";
        }
    }

    public void DetachRoblox() => _reader.Detach();

    public bool ReloadOffsets()
    {
        var loaded = OffsetsSnapshot.LoadFromFile(_offsetsFilePath);
        if (loaded is null) return false;
        _offsets = loaded;
        _reader.OffsetsSnapshot = loaded;
        AppLog.Line($"Offsets reloaded from {_offsetsFilePath} ({loaded.Count} entries).");
        AppLog.Line(VersionStatus);
        return true;
    }

    public async Task<(bool Ok, string Message)> UpdateAndSaveOffsetsAsync(string? url = null)
    {
        var target = string.IsNullOrWhiteSpace(url)
            ? Settings.Offsets.ProviderUrl
            : url;
        if (string.IsNullOrWhiteSpace(target))
            return (false, "No offsets URL configured.");
        var (ok, msg) = await _offsetsUpdate.TryUpdateAndSaveAsync(target, _offsetsFilePath);
        if (ok) ReloadOffsets();
        return (ok, msg);
    }

    // ===== Fishing setup / Auto Craft route / GUI dump =====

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

    /// <summary>Loads (and caches) the recorded fishing → crafting route.</summary>
    public RecordedFishingRoute? LoadCraftRoute()
    {
        string path = RoutePath;
        if (_routeCachePath != path) { _routeCache = RecordedFishingRoute.LoadFromFile(path); _routeCachePath = path; }
        return _routeCache;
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

    /// <summary>Saves the current position, facing, camera look and cursor as the fishing spot.</summary>
    public string SaveFishingSetup()
    {
        if (!IsAttached) return "Roblox not attached.";
        _characterReader.Refresh();
        if (_characterReader.Position is not { } p) return "Cannot read character position.";
        if (_characterReader.CameraLook is not { } cam) return "Cannot read fishing camera.";
        if (_screen.GetClientRect(ProcessId) is not PixelRect c || c.W <= 0 || c.H <= 0) return "Roblox window not found.";
        if (_input.GetCursorPosition() is not { } cur) return "Cannot read cursor position.";
        double u = (cur.X - c.X) / (double)c.W, v = (cur.Y - c.Y) / (double)c.H;
        if (u is < 0 or > 1 || v is < 0 or > 1) return "Move cursor over your fishing cast position (inside the Roblox window).";
        var look = _characterReader.CharacterLook ?? cam;
        Settings.FishingSetup = new FishingSetup(p.X, p.Y, p.Z, look.X, look.Z, cam.X, cam.Z, u, v, DateTime.UtcNow);
        string msg = $"Fishing spot saved at ({p.X:0.0}, {p.Y:0.0}, {p.Z:0.0}), cursor {u:P0}/{v:P0}.";
        if (LoadCraftRoute() is { } route && route.ValidateFishingSpot(new((float)p.X, (float)p.Y, (float)p.Z)) is { } warn)
            msg += " Auto Craft: " + warn + ".";
        AppLog.Line(msg);
        return msg;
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
        string text = GuiTreeDumper.Dump(_characterReader.Instances, lp);
        string dir = Path.Combine(_settingsDir, "debug");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"gui-dump-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        File.WriteAllText(path, text);
        AppLog.Line($"GUI dump written: {path}");
        return $"GUI dump written: {path}";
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

    private void PollHotkey()
    {
        if (HotkeyCaptureActive) { _hotkeyWasDown = _hotkey.IsHotkeyPressed(); return; }

        bool down = _hotkey.IsHotkeyPressed();
        if (down && !_hotkeyWasDown)
        {
            Toggle();
            AppLog.Line($"Hotkey toggled -> fishing={_macro.Running}");
        }
        _hotkeyWasDown = down;
    }

    private volatile bool _hotkeyWasDown;
    public volatile bool HotkeyCaptureActive;
    public event Action? StatusChanged;

    public void Dispose()
    {
        _attachTimer.Dispose();
        _hotkeyTimer.Dispose();
        _macro.Stop();
        _autoSaver.Dispose();
        _reader.Dispose();
        _attacher.Dispose();
    }
}