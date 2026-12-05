using SupaGPO.Core.Diagnostics;
using SupaGPO.Core.Input;
using SupaGPO.Core.Roblox;
using SupaGPO.Core.Settings;
using SupaGPO.Core.Visual;

namespace SupaGPO.Core.Fishing;

public enum FishingPhase { Idle, EquipRod, CastDown, CastUp, WaitBite, Reel, Cooldown, Refill, Craft, WalkToSpot, StartRefill }

/// <summary>
/// Macro fishing GPO (rekonstruksi Grand Piece.exe): cast = klik singkat; tunggu bite
/// (minigame muncul sendiri, waktu tidak pasti); kendalikan garis putih menjauhi zona biru
/// dengan tahan/lepas klik; ulangi. Input hanya saat jendela Roblox foreground.
/// Self-heal equip: tap slot rod hanya saat start dan tiap timeout bite genap (toggle).
/// </summary>
public sealed class GpoFishingMacro
{
    public const int SearchPollMs = 50;
    public const int ReelPollMs = 15;
    public const int MinReelMs = 800;       // reel lebih singkat = deteksi palsu, tak dihitung
    private const int BiteSettleMs = 250;   // jeda setelah cast sebelum cek bite
    private const int ReelLostMs = 600;     // bar hilang sejauh ini = minigame selesai
    private const int ReelRelocateMs = 200; // ROI gagal → scan penuh

    private readonly IInput _input;
    private readonly IGameScreen _screen;
    private readonly Func<FishingSettings> _settings;
    private readonly Func<uint> _processId;
    private readonly Func<long> _now;
    private readonly ReelDebugDumper? _debug;
    private readonly MouseHoldGuard _hold = new();
    private CraftState _craftLoggedState;
    private string? _craftLoggedStatus;
    private readonly object _gate = new();
    private readonly ReelController _controller = new();
    private readonly BaitRefillController _refill;
    private readonly GpoCharacterReader? _characterReader;
    private readonly GpoNavigator? _navigator;
    private readonly LegendaryCraftRunner? _craft;
    private readonly Func<RecordedFishingRoute?> _craftRoute;     // the spot walk follows it when near
    private readonly Func<ICraftPaths?>? _craftPaths;            // how Auto Craft trips walk; null: along _craftRoute
    private readonly Func<FishingSetup?> _setup;
    private readonly Action _refreshCharacter;
    // Counted on TotalCatches, which a Stop/Start keeps: 140 of 150 catches before a stop leaves 10 to go.
    private int _catchesAtCraft;
    private int _refillSkipTriggers; // bait penuh → lewati sejumlah trigger refill
    private int _catchesAtRefill;
    private Thread? _thread;
    private volatile bool _stop;
    private bool _leftDown;
    private PixelRect? _roi;
    private long _lastSeen, _biteSince, _reelSince, _cooldownUntil, _startedAt, _lastElapsed;
    private int _biteTimeouts;

    // Original reel path (memory UI + PerfectVisualReelController).
    private readonly Func<FishingUiReading?>? _fishingUi;
    private readonly PerfectVisualReelController _reel = new();
    private bool _memReel;
    private bool _memUiSeen; // FishingUIBill seen once: stop using pixel bite detection
    private bool _gatePending;
    private long _gateInactiveSince = -1, _nextCastAt;
    private readonly FishingBaitSelector? _baitSelector;
    private readonly CommonBaitRefill? _commonRefill;
    private readonly Func<bool?>? _rodEquipped; // null result = unknown
    private readonly RouteWalker? _spotWalker;           // walks to the saved fishing spot on start
    private readonly Func<System.Numerics.Vector3?>? _position;
    private bool _spotChecked;
    private readonly BaitVendorLocator? _baitVendors;
    private readonly FishSellRunner? _fishSell;
    private readonly FishBuyerLocator? _fishBuyer;
    private readonly CameraAligner? _camera;
    private readonly FacingAligner? _facing;   // turns the character to the camera before a cast
    private bool _facingReported;
    private long _facingRetryAt;   // after a failure: no Shift presses until the next walk or for CameraRetryMs
    private long _facingHintUntil;
    private long _aimUntil;   // cursor moved back after shift lock; cast once Roblox has seen it
    private long _aimReadyAt, _strayCheckAt;
    private int _aimShifts;

    /// <summary>How long the facing failure stays on screen before the cast.</summary>
    public const int FacingHintMs = 1500;

    /// <summary>After shift lock parked the cursor at screen centre: wait this long after aiming so the click lands there.</summary>
    public const int AimSettleMs = CastAim.SettleMs;
    private long _cameraRetryAt;
    /// <summary>After a failed camera restore, fish as is and try again this much later.</summary>
    public const int CameraRetryMs = 60_000;
    private bool _npcIsBuyer;       // the NPC walk targets the Fish Buyer (else the bait vendor)
    private int _purchasesSeen;     // bait purchases already followed up with a sale
    private int _sellFirstAt = -1;  // Minigames when fish were last sold first because the Peli was short
    private long _buyerRetryAt;
    private bool _walkingToVendor;
    private bool _startRefillDone;
    private long _startRefillSince;
    /// <summary>Give up waiting for the bait counts at start after this long and fish anyway.</summary>
    public const int StartRefillTimeoutMs = 15_000;
    /// <summary>Vendor walks get this close unless the E prompt shows first.</summary>
    public const float VendorArriveStuds = 1f;
    private long _vendorRetryAt;
    private long _nextDriftCheckAt;
    /// <summary>Farther than this from the saved spot between casts = walk back first.</summary>
    public const float DriftStuds = 5f;
    public const int DriftCheckMs = 500;
    private int _equipAttempts;
    private long _equipRetryAt;
    public const int EquipRetryMs = 1000;
    public const int CatchDebounceMs = 300;      // original cast gate: UI gone this long = catch finished
    public const int RecastAfterCatchMs = 3000;  // next cast 3 s after the UI disappeared
    private long _reelBill, _frozenSince, _recoverUntil, _readFailSince;
    private float _frozenPlayerY, _frozenGoalY;
    public const int TrackPollMs = 8;            // original Task.Delay(8) while tracking
    public const int FrozenUiMs = 8000;          // no UI movement this long = frozen
    public const int FrozenRecoverMs = 500;      // release + reset tracker for this long
    public const int RecoverPollMs = 25;
    private const float FrozenEpsilon = 0.0001f;
    public string LastReelMode { get; private set; } = "";

    public event Action? StatusChanged;
    public event Action? MinigameCompleted;
    public event Action<bool>? RunningChanged;

    public GpoFishingMacro(IInput input, IGameScreen screen, Func<FishingSettings> settings,
        Func<uint> processId, Func<long>? now = null, bool autoThread = true,
        ReelDebugDumper? debug = null,
        GpoCharacterReader? characterReader = null, GpoNavigator? navigator = null,
        LegendaryCraftRunner? craft = null, Func<RecordedFishingRoute?>? craftRoute = null,
        Func<FishingSetup?>? setup = null, Action? refreshCharacter = null,
        Func<FishingUiReading?>? fishingUi = null, FishingBaitSelector? baitSelector = null,
        CommonBaitRefill? commonRefill = null, Func<bool?>? rodEquipped = null,
        RouteWalker? spotWalker = null, Func<System.Numerics.Vector3?>? position = null,
        BaitVendorLocator? baitVendors = null, FishSellRunner? fishSell = null, FishBuyerLocator? fishBuyer = null,
        CameraAligner? camera = null, Func<ICraftPaths?>? craftPaths = null, FacingAligner? facing = null)
    {
        _input = input;
        _screen = screen;
        _settings = settings;
        _processId = processId;
        _now = now ?? (() => Environment.TickCount64);
        _autoThread = autoThread;
        _debug = debug;
        _characterReader = characterReader;
        _navigator = navigator;
        _refill = new BaitRefillController(input, screen, settings, characterReader, navigator, debug);
        _craft = craft;
        _craftRoute = craftRoute ?? (() => null);
        _craftPaths = craftPaths;
        _setup = setup ?? (() => null);
        _refreshCharacter = refreshCharacter ?? (() => characterReader?.Refresh());
        _fishingUi = fishingUi;
        _baitSelector = baitSelector;
        _commonRefill = commonRefill;
        _rodEquipped = rodEquipped;
        _spotWalker = spotWalker;
        _position = position;
        _baitVendors = baitVendors;
        _fishSell = fishSell;
        _fishBuyer = fishBuyer;
        _camera = camera;
        _facing = facing;
    }

    private readonly bool _autoThread;

    private FishingSettings S => _settings();

    public bool Running { get; private set; }
    public FishingPhase Phase { get; private set; } = FishingPhase.Idle;
    public string StatusText { get; private set; } = "Fishing ready";
    /// <summary>Catches since this Start (the session shown on Home and the overlay).</summary>
    public int Minigames { get; private set; }
    /// <summary>Catches since the app opened, kept across Stop/Start: Auto Craft, Refill and Sell count on it.</summary>
    public int TotalCatches { get; private set; }
    public double LastProgress { get; private set; }
    public TimeSpan Elapsed => TimeSpan.FromMilliseconds(Running ? Math.Max(0, _now() - _startedAt) : _lastElapsed);
    public string SessionText => $"{Elapsed:hh\\:mm\\:ss} · {Minigames} minigames";

    public void Toggle() { if (Running) Stop(); else Start(); }

    public void Start()
    {
        lock (_gate)
        {
            if (Running) return;
            Running = true;
            _stop = false;
            Minigames = 0;
            _biteTimeouts = 0;
            _refillSkipTriggers = 0;
            _lastSeen = 0;
            _memReel = false;
            _gatePending = false;
            _gateInactiveSince = -1;
            _nextCastAt = 0;
            _commonRefill?.Reset();
            _equipAttempts = 0;
            _equipRetryAt = 0;
            _spotChecked = false;
            _facing?.Reset();
            _facingReported = false;
            _facingRetryAt = _facingHintUntil = _aimUntil = _aimReadyAt = _strayCheckAt = 0;
            _aimShifts = 0;
            _camera?.Reset();
            _cameraRetryAt = 0;
            _walkingToVendor = false;
            _vendorRetryAt = 0;
            _startRefillDone = false;
            _purchasesSeen = _commonRefill?.Purchases ?? 0;
            _sellFirstAt = -1;
            _npcIsBuyer = false;
            _buyerRetryAt = 0;
            _fishSell?.Reset();
            _fishSell?.Request();
            if (_spotWalker is not null) _spotWalker.ArriveRadius = FishingSpotApproach.ArriveStuds;
            _reelBill = 0;
            _roi = null;
            _controller.Reset();
            _debug?.ResetRun();
            _startedAt = _now();
            Phase = FishingPhase.Idle;
            if (_autoThread)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "GpoFishingMacro" };
                _thread.Start();
            }
        }
        RunningChanged?.Invoke(true);
        StatusChanged?.Invoke();
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!Running) return;
            _stop = true;
            _thread?.Join(1500);
            _thread = null;
            Running = false;
            _facing?.Abort();
            _craft?.Cancel();
            _spotWalker?.Cancel();
            if (_spotWalker is not null) _spotWalker.ArriveRadius = FishingSpotApproach.ArriveStuds;
            _lastElapsed = _now() - _startedAt;
            ReleaseLeft();
            Phase = FishingPhase.Idle;
            SetStatus("Fishing ready");
        }
        RunningChanged?.Invoke(false);
        StatusChanged?.Invoke();
    }

    private void Run()
    {
        while (!_stop)
        {
            int sleep;
            try { sleep = Step(_now()); }
            catch (Exception ex) { AppLog.Error("Macro step", ex); sleep = 250; }
            if (_stop) break;
            Thread.Sleep(Math.Max(5, sleep));
        }
    }

    internal int Step(long now)
    {
        uint pid = _processId();
        if (pid == 0) { SetStatus("Waiting for Roblox…"); ReleaseLeft(); return 500; }

        if (!_input.IsProcessForeground(pid))
        {
            if (Phase is FishingPhase.Reel or FishingPhase.CastDown) ReleaseLeft();
            if (Phase == FishingPhase.WalkToSpot)
            {
                // Stop walking while unfocused; the walk is planned again from the new position.
                _spotWalker?.Cancel();
                _spotChecked = false;
                _walkingToVendor = false;
                if (_spotWalker is not null) _spotWalker.ArriveRadius = FishingSpotApproach.ArriveStuds;
                Phase = FishingPhase.Idle;
            }
            SetStatus("Paused: focus the Roblox window (hover your fishing spot)");
            return 400;
        }

        PixelRect? rectOrNull = _screen.GetClientRect((int)pid);
        if (rectOrNull is not PixelRect rect) { SetStatus("Roblox window not found"); ReleaseLeft(); return 500; }

        switch (Phase)
        {
            case FishingPhase.Idle:
                // On start: check the Common bait first (buying at the nearest vendor when low), then walk to
                // the saved fishing spot, then cast. The bait GUI only exists while the rod is held.
                if (!_startRefillDone && (_commonRefill is not null && S.AutoRefillBait || _fishSell is not null && S.AutoSellFish)
                    && _fishingUi?.Invoke() is not null)
                {
                    if (EnsureRodEquipped(now) is int rodWait) return rodWait;
                    _startRefillSince = now;
                    Enter(FishingPhase.StartRefill, now);
                    return 50;
                }
                // With a saved fishing spot: read where the character is and walk there first.
                if (!_spotChecked)
                {
                    _spotChecked = true;
                    if (TryStartSpotWalk(now)) return 50;
                }
                // Equip rod dulu bila diaktifkan: mulai dengan rod TIDAK dipegang,
                // karena menekan slot yang sama di GPO melepas rod (toggle).
                // When the rod can be read from memory the cast step equips it only if needed.
                if (S.EquipOnStart && _rodEquipped?.Invoke() is null)
                {
                    _input.TapKey((ushort)(0x30 + Math.Clamp(S.RodSlot, 1, 9)));
                    Enter(FishingPhase.CastDown, now);
                    SetStatus("Equipping rod…");
                    _debug?.Log(now, "EQUIP-START");
                    return 400;
                }
                Enter(FishingPhase.CastDown, now);
                goto case FishingPhase.CastDown;

            case FishingPhase.EquipRod:
                _input.TapKey((ushort)(0x30 + Math.Clamp(S.RodSlot, 1, 9)));
                Enter(FishingPhase.CastDown, now);
                return 400;

            case FishingPhase.WalkToSpot:
                return StepSpotWalk(now);

            case FishingPhase.StartRefill:
                return StepStartRefill(now, rect);

            case FishingPhase.CastDown:
                // Moved off the saved spot since the last cast (e.g. a movement key was pressed): walk back first.
                if (DriftedFromSpot() && TryStartSpotWalk(now, "Moved away from the saved fishing spot · walking back")) return 50;
                if (CloseStrayDialog(now, rect) is int dialogWait) return dialogWait;
                if (!_memUiSeen && _fishingUi?.Invoke() is not null) _memUiSeen = true;
                if (EnsureRodEquipped(now) is int equipWait) return equipWait;
                // Original pre-cast step: the chosen bait (Auto: Legendary, then Common) must be selected.
                if (_memUiSeen && _baitSelector is not null && !_baitSelector.Ready(now, rect))
                {
                    SetStatus(_baitSelector.Status);
                    return 100;
                }
                if (RestoreFishingCamera(now, rect) is int cameraWait) return cameraWait;
                if (FaceCamera(now) is int facingWait) return facingWait;
                if (AimAfterShiftLock(now, rect) is int aimWait) return aimWait;
                RestoreCastingCursor(rect);
                _reelBill = 0; // original clears the tracked FishingUIBill when casting
                _input.LeftDown();
                _leftDown = true;
                _debug?.Log(now, $"CAST memUi={_memUiSeen}");
                Enter(FishingPhase.CastUp, now);
                SetStatus("Fishing · casting");
                return Math.Max(10, S.CastClickMs);

            case FishingPhase.CastUp:
                ReleaseLeft();
                _facing?.Reset();   // the next cast checks the facing again
                _aimUntil = _aimReadyAt = 0;
                _aimShifts = 0;
                _facingReported = false;
                _biteSince = now;
                // "350 ms cast dispatched · 17-second bite watchdog armed"
                _nextCastAt = now + (long)S.BiteTimeoutSec * 1000;
                _gatePending = false;
                Enter(FishingPhase.WaitBite, now);
                return BiteSettleMs;

            case FishingPhase.WaitBite when _memUiSeen:
                return StepMemoryWait(_fishingUi?.Invoke(), now, rect);

            case FishingPhase.WaitBite:
            {
                if (now - _biteSince < BiteSettleMs) return SearchPollMs;
                // Original: the minigame starts when GPO shows FishingUIBill; read from memory.
                FishingUiReading? ui = _fishingUi?.Invoke();
                // FishingUIBill only exists while the minigame runs, so a readable PlayerGui (any
                // non-null reading) is enough to use the original memory path; the screen is only
                // used when the game cannot be read at all.
                if (ui is not null)
                {
                    _memUiSeen = true;
                    return StepMemoryWait(ui, now, rect);
                }
                var reading = Detect(rect, full: true);
                if (reading is not null)
                {
                    _biteTimeouts = 0;
                    _controller.Reset();
                    _lastSeen = now;
                    _reelSince = now;
                    _debug?.Log(now, $"BITE capMs={_lastCaptureMs}");
                    Enter(FishingPhase.Reel, now);
                    return StepReel(reading, now);
                }
                if (now - _biteSince > (long)S.BiteTimeoutSec * 1000)
                {
                    _biteTimeouts++;
                    _debug?.Log(now, $"TIMEOUT n={_biteTimeouts}");
                    SetStatus($"No bite after {S.BiteTimeoutSec}s · recasting ({_biteTimeouts})");
                    // Self-heal equip hanya bila user memilih toggle-equip (EquipOnStart).
                    Enter(_biteTimeouts % 2 == 0 && S.EquipOnStart ? FishingPhase.EquipRod : FishingPhase.CastDown, now);
                    return 300;
                }
                SetStatus($"Fishing · waiting for bite {(now - _biteSince) / 1000}s");
                return SearchPollMs;
            }

            case FishingPhase.Reel when _memReel:
                return StepMemoryWait(_fishingUi?.Invoke(), now, rect);

            case FishingPhase.Reel:
            {
                ReelReading? reading = null;
                bool roiFailed = false;
                if (_roi is null) reading = Detect(rect, full: true);
                else (reading, roiFailed) = DetectRoi(rect);

                if (reading is null)
                {
                    ReleaseLeft();
                    if (now - _lastSeen > ReelLostMs)
                    {
                        if (now - _reelSince >= MinReelMs)
                        {
                            Minigames++;
                            TotalCatches++;
                            MinigameCompleted?.Invoke();
                            _debug?.Log(now, $"END minigames={Minigames} lastProgress={LastProgress:F2}");
                        }
                        else
                        {
                            _debug?.Log(now, $"FALSE-POSITIVE reelMs={now - _reelSince}");
                        }
                        _cooldownUntil = now + Math.Max(500, S.AfterCatchMs);
                        Enter(FishingPhase.Cooldown, now);
                        return 100;
                    }
                    if (roiFailed && now - _lastSeen > ReelRelocateMs && Detect(rect, full: true) is { } relocated)
                    {
                        _lastSeen = now;
                        return StepReel(relocated, now);
                    }
                    return ReelPollMs;
                }
                return StepReel(reading, now);
            }

            case FishingPhase.Cooldown:
                if (now >= _cooldownUntil)
                {
                    if (TryStartCraft(now)) return 100;

                    // Isi ulang bait: tiap N catches sejak isi ulang terakhir (bait tak bisa dibaca
                    // dari memori). Bait penuh (teks merah) → lewati beberapa trigger.
                    bool due = S.AutoRefillBait && !(_memUiSeen && _commonRefill is not null) &&
                        TotalCatches - _catchesAtRefill >= Math.Max(1, S.RefillEvery);
                    if (due)
                    {
                        _catchesAtRefill = TotalCatches;
                        if (_refillSkipTriggers > 0)
                            _refillSkipTriggers--;
                        else
                        {
                            _refill.Start(now);
                            Enter(FishingPhase.Refill, now);
                            _debug?.Log(now, $"REFILL-START minigames={Minigames}");
                            return 100;
                        }
                    }
                    Enter(FishingPhase.CastDown, now);
                    return 100;
                }
                SetStatus("Minigame done, recasting soon");
                return 200;

            case FishingPhase.Refill:
            {
                var (sleep, status) = _refill.Step(now, rect);
                SetStatus(status);
                if (!_refill.Finished) return sleep;
                if (_refill.FullBait) _refillSkipTriggers = 3; // backoff: coba lagi ~3 trigger nanti
                _debug?.Log(now, $"REFILL-END state={_refill.State} failed={_refill.Failed} " +
                    $"full={_refill.FullBait} minigames={Minigames}");
                Enter(FishingPhase.CastDown, now);
                return 100;
            }

            case FishingPhase.Craft:
            {
                _refreshCharacter();
                var (sleep, status) = _craft!.Step(now);
                SetStatus(status);
                // Every craft step goes to the app log, like "Sell:"; walking only when the leg changes.
                bool walking = _craft.State is CraftState.WalkToCraft or CraftState.WalkBack;
                if (walking ? _craft.State != _craftLoggedState : status != _craftLoggedStatus)
                    AppLog.Line($"Craft: [{_craft.State}] {status}");
                _craftLoggedState = _craft.State;
                _craftLoggedStatus = status;
                if (!_craft.Finished) return sleep;
                _debug?.Log(now, $"CRAFT-END state={_craft.State} reason={_craft.FailureReason}");
                if (_craft.State == CraftState.Failed)
                {
                    AppLog.Line($"Auto Craft stopped: {_craft.FailureReason}");
                    // Original stops rather than fishing from an unknown spot after a failed trip.
                    StopFromMacroThread(_craft.FailureReason ?? "Auto Craft stopped");
                    return 100;
                }
                Enter(FishingPhase.CastDown, now);
                return 300;
            }

            default:
                return 200;
        }
    }

    /// <summary>Starts an Auto Craft trip every <c>CraftEvery</c> catches (since the last trip) when enabled and configured.</summary>
    private bool TryStartCraft(long now)
    {
        if (_craft is null || !S.AutoCraft || TotalCatches - _catchesAtCraft < Math.Max(1, S.CraftEvery)) return false;
        _catchesAtCraft = TotalCatches;
        _refreshCharacter();
        var paths = _craftPaths is not null ? _craftPaths()
            : _craftRoute() is { } route ? new RouteCraftPaths(route, CraftPathKind.OwnRoute) : null;
        if (!_craft.Start(paths, _setup(), S, now))
        {
            AppLog.Line($"Auto Craft skipped: {_craft.FailureReason}");
            SetStatus($"Auto Craft skipped: {_craft.FailureReason}");
            return false;
        }
        ReleaseLeft();
        Enter(FishingPhase.Craft, now);
        _debug?.Log(now, $"CRAFT-START minigames={Minigames}");
        return true;
    }

    /// <summary>
    /// Original RestoreFishingCamera: before casting, turn and zoom the camera back to the saved spot's
    /// (it changes when you move the camera, or after a walk to a vendor or Sen). Returns the wait in ms
    /// while aligning; null once aligned, or when it failed (then it fishes as is and retries later).
    /// </summary>
    private int? RestoreFishingCamera(long now, PixelRect client)
    {
        if (_camera is null || !S.RestoreCamera || _setup() is not { } s || now < _cameraRetryAt) return null;
        int x = client.X + (int)Math.Round(s.CursorU * client.W), y = client.Y + (int)Math.Round(s.CursorV * client.H);
        switch (_camera.Step(s.CameraTarget(), x, y))
        {
            case CameraAlignState.Working:
                SetStatus(_camera.Status);
                return CameraAligner.SettleMs;
            case CameraAlignState.Failed:
                AppLog.Line($"Camera: {_camera.Status}");
                _debug?.Log(now, $"CAMERA failed: {_camera.Status}");
                _cameraRetryAt = now + CameraRetryMs;
                SetStatus($"{_camera.Status} · fishing anyway");
                return null;
            default:
                return null;
        }
    }

    /// <summary>
    /// Turns the character to the restored camera before casting (after a walk it faces the last key's way).
    /// Returns the wait in ms while turning; null once it faces the water, or when it failed (it casts anyway).
    /// </summary>
    private int? FaceCamera(long now)
    {
        if (_facing is null || _setup() is null) return null;
        if (now < _facingHintUntil) return (int)(_facingHintUntil - now);   // keep the failure readable
        if (now < _facingRetryAt) return null;
        switch (_facing.Step(now))
        {
            case FacingState.Working:
                SetStatus(_facing.Status);
                return _facing.WaitMs;
            case FacingState.Failed when !_facingReported:
                _facingReported = true;
                _facingRetryAt = now + CameraRetryMs;
                _facingHintUntil = now + FacingHintMs;
                AppLog.Line($"Facing: {_facing.Status}");
                _debug?.Log(now, $"FACING failed: {_facing.Status}");
                SetStatus($"{_facing.Status} · fishing anyway");
                return FacingHintMs;
            default:
                return null;
        }
    }

    /// <summary>
    /// Shift lock parked the cursor at screen centre: move it back to the cast point and give Roblox a moment, or the
    /// click lands at the centre (on a nearby proximity prompt, for one). Returns the wait in ms, null once aimed.
    /// </summary>
    private int? AimAfterShiftLock(long now, PixelRect client)
    {
        if (_facing is not { PressedShift: true } || _setup() is not { } s) return null;
        if (now < _aimReadyAt) return (int)(_aimReadyAt - now);
        int x = client.X + (int)Math.Round(s.CursorU * client.W), y = client.Y + (int)Math.Round(s.CursorV * client.H);
        if (_aimUntil == 0)
        {
            CastAim.Aim(_input, x, y);
            _aimUntil = now + AimSettleMs;
        }
        if (now < _aimUntil) return (int)(_aimUntil - now);
        if (!CastAim.LockedAtCentre(_input.GetCursorPosition(), x, y, client)) return null;
        if (_aimShifts >= CastAim.MaxExtraShifts)
        {
            if (_aimShifts++ == CastAim.MaxExtraShifts)
                AppLog.Line("Shift lock stays on (the cursor is held at screen centre): the cast may miss the water");
            return null;
        }
        // Shift lock stayed on (a Shift press was lost): turn it off, then aim again.
        _aimShifts++;
        AppLog.Line("Shift lock was still on (cursor held at screen centre) · pressing Shift again");
        _debug?.Log(now, $"AIM shift lock still on, extra Shift {_aimShifts}");
        _input.TapKey(FacingAligner.ShiftKey);
        _aimUntil = 0;
        _aimReadyAt = now + FacingAligner.SettleMs;
        return FacingAligner.SettleMs;
    }

    public const int StrayDialogCheckMs = 500;

    /// <summary>
    /// A GPO dialogue the macro did not open (a click that hit the bait vendor prompt) blocks fishing: close it.
    /// Skipped while a bait purchase or a fish sale is using the dialogue. Returns the wait in ms after closing one.
    /// </summary>
    private int? CloseStrayDialog(long now, PixelRect client)
    {
        if (_commonRefill is null || _fishSell is { Busy: true } || now < _strayCheckAt) return null;
        _strayCheckAt = now + StrayDialogCheckMs;
        if (_commonRefill.CloseStrayDialog(client) is not { } text) return null;
        AppLog.Line($"Closed a dialog the macro did not open: \"{text}\"");
        _debug?.Log(now, $"STRAY-DIALOG closed \"{text}\"");
        SetStatus("Closed a dialog the macro did not open");
        return StrayDialogCheckMs;
    }

    /// <summary>Original RestoreCastingCursor: put the cursor back on the saved cast position before casting.</summary>
    private void RestoreCastingCursor(PixelRect client)
    {
        if (_setup() is not { } s) return;
        _input.MoveCursor(client.X + (int)Math.Round(s.CursorU * client.W), client.Y + (int)Math.Round(s.CursorV * client.H));
    }

    /// <summary>
    /// Original "Equip fishing rod in slot N": press the rod slot only while no rod is held, three tries.
    /// Returns the wait in ms while equipping, or null once the rod is held (or cannot be read).
    /// </summary>
    private int? EnsureRodEquipped(long now)
    {
        if (_rodEquipped?.Invoke() != false) { _equipAttempts = 0; return null; }
        if (now < _equipRetryAt) return 100;
        if (_equipAttempts >= 3)
        {
            StopFromMacroThread("Equip failed after 3 attempts");
            return 100;
        }
        _equipAttempts++;
        _input.TapKey((ushort)(0x30 + Math.Clamp(S.RodSlot, 1, 9)));
        _equipRetryAt = now + EquipRetryMs;
        SetStatus($"Equip fishing rod in slot {Math.Clamp(S.RodSlot, 1, 9)} · attempt {_equipAttempts}");
        return 100;
    }

    /// <summary>
    /// Bait and fish as one errand. While the Peli pays for the Common bait it is bought first, then fish are sold
    /// so the Peli climbs back towards the cap. Only when the Peli is short are fish sold first, once per catch
    /// count, so an empty fish bag does not send the character to the Fish Buyer over and over. Null when there
    /// is nothing to do; otherwise the wait in ms (casting waits meanwhile).
    /// </summary>
    private int? StepBaitAndFish(long now, PixelRect rect)
    {
        bool sell = _fishSell is not null && S.AutoSellFish;
        bool refill = _commonRefill is not null && S.AutoRefillBait;
        if (refill && _commonRefill!.Purchases != _purchasesSeen)
        {
            _purchasesSeen = _commonRefill.Purchases;
            // Bought first: sell now. After a sell-first purchase the sale has already been made.
            if (sell && _sellFirstAt != Minigames) _fishSell!.Request();
        }
        // Finish what has started: a purchase, or a sale (with its walk to the Fish Buyer).
        if (refill && _commonRefill!.Busy && StepRefill(now, rect) is int buying) return buying;
        if (sell && (_fishSell!.Busy || _fishSell.WaitingForBuyerPrompt) && StepFishSell(now, rect) is int selling) return selling;
        if (refill)
        {
            if (sell && _sellFirstAt != Minigames && _commonRefill!.DueButShort(now))
            {
                _sellFirstAt = Minigames;
                _fishSell!.Request();
                AppLog.Line("Not enough Peli for the Common bait · selling fish first");
                if (StepFishSell(now, rect) is int sellFirst) return sellFirst;
            }
            if (StepRefill(now, rect) is int bait) return bait;
        }
        return sell ? StepFishSell(now, rect) : null;
    }

    /// <summary>One tick of the Common bait refill; null when it has nothing to do (walks to a vendor when needed).</summary>
    private int? StepRefill(long now, PixelRect rect)
    {
        if (!_commonRefill!.Tick(now, rect)) return null;
        if (_commonRefill.WaitingForVendorPrompt && TryStartVendorWalk(now)) return 50;
        SetStatus(_commonRefill.Status);
        return 50;
    }

    /// <summary>
    /// One tick of the fish sale. Null when it has nothing to do; otherwise the wait in ms (walking to the
    /// Fish Buyer when its prompt is not on screen).
    /// </summary>
    private int? StepFishSell(long now, PixelRect rect)
    {
        if (!_fishSell!.Tick(now, rect)) return null;
        if (_fishSell.WaitingForBuyerPrompt && TryStartBuyerWalk(now)) return 50;
        SetStatus(_fishSell.Status);
        return 50;
    }

    /// <summary>Walk to the Fish Buyer NPC (Workspace/NPCs/Fish Buyer); the walk stops once its T prompt shows.</summary>
    private bool TryStartBuyerWalk(long now)
    {
        if (_spotWalker is null || _position is null || _fishBuyer is null || now < _buyerRetryAt) return false;
        _refreshCharacter();
        if (_position() is not { } from || _fishBuyer.Find() is not { } buyer)
        {
            _buyerRetryAt = now + 5_000;
            return false;
        }
        var target = new System.Numerics.Vector3(buyer.Position.X, from.Y, buyer.Position.Z);
        var (path, error) = FishSpotPlan(from, target);
        if (path is null || path.Count == 0)
        {
            _buyerRetryAt = now + 10_000;
            if (error is not null) AppLog.Line($"Fish Buyer: {error}");
            return false;
        }
        ReleaseLeft();
        _walkingToVendor = true;
        _npcIsBuyer = true;
        _spotWalker.ArriveRadius = VendorArriveStuds;
        _spotWalker.Start(path, now);
        AppLog.Line($"Selling fish · walking to the Fish Buyer at ({buyer.Position.X:0.0}, {buyer.Position.Z:0.0})");
        Enter(FishingPhase.WalkToSpot, now);
        SetStatus("Selling fish · walking to the Fish Buyer");
        return true;
    }

    private static (IReadOnlyList<System.Numerics.Vector3>? Path, string? Error) FishSpotPlan(System.Numerics.Vector3 from, System.Numerics.Vector3 to) =>
        FishingSpotApproach.Plan(from, to, null);

    /// <summary>
    /// Start-up errand: buys the Common bait and sells fish (see <see cref="StepBaitAndFish"/>) until there is
    /// nothing left to do, then hands over to the saved-spot walk and the first cast.
    /// </summary>
    private int StepStartRefill(long now, PixelRect rect)
    {
        if (StepBaitAndFish(now, rect) is int wait)
        {
            if (Phase != FishingPhase.StartRefill) return wait;   // walking to a vendor or the Fish Buyer
            bool working = _commonRefill is { Busy: true } or { WaitingForVendorPrompt: true }
                || _fishSell is { Busy: true } or { WaitingForBuyerPrompt: true };
            if (working) _startRefillSince = now;
            // Waiting without doing anything (bait counts unreadable) for too long: fish anyway; the errand
            // keeps running between casts.
            else if (now - _startRefillSince > StartRefillTimeoutMs)
            {
                AppLog.Line($"Start bait check skipped: {_commonRefill?.Status}");
                _startRefillDone = true;
                Enter(FishingPhase.Idle, now);
                return 50;
            }
            return wait;
        }
        _startRefillDone = true;
        _debug?.Log(now, "START bait check done");
        Enter(FishingPhase.Idle, now);
        return 50;
    }

    /// <summary>True when a saved spot exists and the character is more than <see cref="DriftStuds"/> away from it.</summary>
    private bool DriftedFromSpot()
    {
        if (_spotWalker is null || _position is null || _setup() is not { } spot) return false;
        _refreshCharacter();
        return _position() is { } p
            && GpoPathPlanner.HorizontalDistance(p, new System.Numerics.Vector3((float)spot.X, (float)spot.Y, (float)spot.Z)) > DriftStuds;
    }

    /// <summary>Plans and starts the walk to the saved fishing spot; false when no walk is needed.</summary>
    private bool TryStartSpotWalk(long now, string? reason = null)
    {
        if (_spotWalker is null || _position is null || _setup() is not { } spot) return false;
        _refreshCharacter();
        if (_position() is not { } from)
        {
            StopFromMacroThread("Cannot read character position");
            return true;
        }
        var target = new System.Numerics.Vector3((float)spot.X, (float)spot.Y, (float)spot.Z);
        var (path, error) = FishingSpotApproach.Plan(from, target, _craftRoute());
        if (error is not null)
        {
            StopFromMacroThread(error);
            return true;
        }
        if (path!.Count == 0)
        {
            _debug?.Log(now, "SPOT already at saved fishing spot");
            return false;
        }
        ReleaseLeft();
        _spotWalker.Start(path, now);
        if (reason is not null) { AppLog.Line(reason); _debug?.Log(now, "SPOT drift"); }
        _debug?.Log(now, $"SPOT walk start from=({from.X:F1},{from.Z:F1}) waypoints={path.Count}");
        Enter(FishingPhase.WalkToSpot, now);
        return true;
    }

    /// <summary>
    /// Bait purchase due but no E prompt on screen: walk to the nearest Common Fish Bait vendor
    /// (Workspace/BuyableItems). False when there is no vendor or it cannot be reached.
    /// </summary>
    private bool TryStartVendorWalk(long now)
    {
        if (_spotWalker is null || _position is null || _baitVendors is null || now < _vendorRetryAt) return false;
        _refreshCharacter();
        if (_position() is not { } from || _baitVendors.Nearest(from) is not { } vendor)
        {
            _vendorRetryAt = now + 5_000;
            return false;
        }
        // Walk at the vendor itself; the walk stops once its E prompt appears (see StepSpotWalk).
        var target = new System.Numerics.Vector3(vendor.Position.X, from.Y, vendor.Position.Z);
        var (path, error) = FishingSpotApproach.Plan(from, target, null);
        if (error is not null || path!.Count == 0)
        {
            // Too far, or already standing there without a visible prompt: retry later.
            _vendorRetryAt = now + 10_000;
            if (error is not null) AppLog.Line($"Bait vendor: {error}");
            return false;
        }
        ReleaseLeft();
        _walkingToVendor = true;
        _npcIsBuyer = false;
        _spotWalker.ArriveRadius = VendorArriveStuds;
        _spotWalker.Start(path, now);
        AppLog.Line($"Bait low · walking to the Common Fish Bait vendor at ({vendor.Position.X:0.0}, {vendor.Position.Z:0.0})");
        Enter(FishingPhase.WalkToSpot, now);
        SetStatus("Bait low · walking to the Common Fish Bait vendor");
        return true;
    }

    private int StepSpotWalk(long now)
    {
        _refreshCharacter();
        var status = _spotWalker!.Step(now);
        if (_walkingToVendor)
        {
            // Stop as soon as the vendor's E prompt shows (it appears only inside its activation range);
            // blocked by the vendor model = as close as we can get, so try the purchase from there.
            if (status == RouteWalkStatus.Walking
                && (_npcIsBuyer ? _fishSell?.PromptVisible() : _commonRefill?.PromptVisible()) == true)
            {
                _spotWalker.Cancel();
                status = RouteWalkStatus.Arrived;
            }
            else if (status == RouteWalkStatus.Stuck) status = RouteWalkStatus.Arrived;
        }
        switch (status)
        {
            case RouteWalkStatus.Walking when _walkingToVendor && _npcIsBuyer:
                SetStatus($"Selling fish · walking to the Fish Buyer ({_spotWalker.WaypointIndex + 1}/{_spotWalker.WaypointCount})");
                return 30;
            case RouteWalkStatus.Walking when _walkingToVendor:
                SetStatus($"Bait low · walking to the Common Fish Bait vendor ({_spotWalker.WaypointIndex + 1}/{_spotWalker.WaypointCount})");
                return 30;
            case RouteWalkStatus.Walking:
                string left = _position?.Invoke() is { } p && _setup() is { } s
                    ? $" · {GpoPathPlanner.HorizontalDistance(p, new System.Numerics.Vector3((float)s.X, (float)s.Y, (float)s.Z)):0} studs"
                    : "";
                SetStatus($"Walking to saved fishing spot ({_spotWalker.WaypointIndex + 1}/{_spotWalker.WaypointCount}){left}");
                return 30;
            case RouteWalkStatus.Arrived when _walkingToVendor:
                // At the vendor: the refill sees the E prompt and buys; afterwards the back-to-spot
                // check walks to the saved spot before the next cast.
                _walkingToVendor = false;
                _spotWalker.ArriveRadius = FishingSpotApproach.ArriveStuds;
                _debug?.Log(now, "VENDOR arrived");
                _gatePending = false;
                _nextCastAt = 0;
                _memUiSeen = true;
                Enter(_startRefillDone ? FishingPhase.WaitBite : FishingPhase.StartRefill, now);
                SetStatus(_npcIsBuyer ? "At the Fish Buyer" : "At the Common Fish Bait vendor");
                _npcIsBuyer = false;
                return 250;
            case RouteWalkStatus.Arrived:
                _debug?.Log(now, "SPOT arrived");
                Enter(FishingPhase.Idle, now);
                SetStatus("At saved fishing spot");
                return 250; // let the character stop before equipping and casting
            case RouteWalkStatus.Stuck:
                StopFromMacroThread(_walkingToVendor
                    ? (_npcIsBuyer ? "Could not reach the Fish Buyer (stuck)" : "Could not reach the Common Fish Bait vendor (stuck)")
                    : "Could not reach the saved fishing spot (stuck)");
                return 100;
            default:
                StopFromMacroThread("Could not reach the saved fishing spot (character position lost)");
                return 100;
        }
    }

    private void StopFromMacroThread(string reason)
    {
        _stop = true;
        Running = false;
        _lastElapsed = _now() - _startedAt;
        ReleaseLeft();
        _spotWalker?.Cancel();
        if (_spotWalker is not null) _spotWalker.ArriveRadius = FishingSpotApproach.ArriveStuds;
        Phase = FishingPhase.Idle;
        SetStatus($"Fishing stopped · {reason}");
        RunningChanged?.Invoke(false);
    }

    // original reel path

    private static double Seconds(long ms) => ms / 1000.0;

    /// <summary>
    /// One loop of the original engine between casts (0x14051F973 – 0x1405202E3): track while the
    /// fishing UI is active; otherwise release and wait for the cast gate.
    /// </summary>
    private int StepMemoryWait(FishingUiReading? ui, long now, PixelRect rect)
    {
        TraceUi(ui, now);
        if (ui is null)
        {
            ReleaseLeft();
            SetStatus("Reconnecting fishing reader after repeated read failures");
            return 250;
        }

        if (ui.Active)
        {
            if (ui.Bill != _reelBill)
            {
                // A new FishingUIBill since the cast: count it and restart the controller (0x14051FABB).
                _reelBill = ui.Bill;
                Minigames++;
                TotalCatches++;
                _biteTimeouts = 0;
                _reelSince = now;
                _reel.Reset(Seconds(now));
                _hold.Reset();
                _frozenSince = 0;
                _recoverUntil = 0;
                _debug?.Log(now, $"BITE source=memory minigames={Minigames}");
            }
            _gatePending = true;
            _gateInactiveSince = -1;
            _memReel = true;
            if (Phase != FishingPhase.Reel) Enter(FishingPhase.Reel, now);
            return StepMemoryReel(ui, now);
        }

        ReleaseLeft();
        if (_reelBill != 0) _reel.Reset(Seconds(now));
        _frozenSince = 0;
        // Original: the Common bait refill runs first and blocks casting while busy (0x14051F995); the fish
        // sale joins it as one errand. Both run before the back-to-spot check so a visit to an NPC is not abandoned.
        if (StepBaitAndFish(now, rect) is int errand) return errand;
        // While waiting for a bite (no catch pending), moving off the spot cancels the cast in GPO:
        // walk back right away instead of waiting for the 17-second watchdog.
        if (_reelBill == 0 && now >= _nextDriftCheckAt)
        {
            _nextDriftCheckAt = now + DriftCheckMs;
            if (DriftedFromSpot() && TryStartSpotWalk(now, "Moved away from the saved fishing spot · walking back"))
            {
                _gatePending = false;
                _nextCastAt = 0;
                return 50;
            }
        }
        if (CastGateReady(now))
        {
            _memReel = false;
            if (_reelBill != 0)
            {
                MinigameCompleted?.Invoke();
                _debug?.Log(now, $"END source=memory minigames={Minigames} reelMs={now - _reelSince}");
            }
            else
            {
                _biteTimeouts++;
                _debug?.Log(now, $"TIMEOUT n={_biteTimeouts}");
            }
            _cooldownUntil = now;
            Enter(FishingPhase.Cooldown, now);
            return 1;
        }
        if (Phase != FishingPhase.WaitBite) Enter(FishingPhase.WaitBite, now);
        SetStatus("Fishing · waiting for bite");
        return TrackPollMs;
    }

    /// <summary>
    /// Original cast gate (0x140521FE0). After a minigame the UI must stay gone for 300 ms (flicker
    /// debounce), then the next cast is 3 s after it disappeared; without a minigame the cast's
    /// 17-second watchdog decides.
    /// </summary>
    private bool CastGateReady(long now)
    {
        if (_gatePending)
        {
            if (_gateInactiveSince < 0) _gateInactiveSince = now;
            if (now - _gateInactiveSince < CatchDebounceMs) return false;
            _gatePending = false;
            _nextCastAt = _gateInactiveSince + RecastAfterCatchMs;
        }
        return now >= _nextCastAt;
    }

    /// <summary>
    /// One tracking tick: frozen-UI watchdog (8 s without movement → release and reset for 500 ms),
    /// then <see cref="PerfectVisualReelController.Decide"/>; the button only changes when the decision does.
    /// </summary>
    private int StepMemoryReel(FishingUiReading ui, long now)
    {
        if (_frozenSince == 0 || Math.Abs(ui.PlayerY - _frozenPlayerY) > FrozenEpsilon || Math.Abs(ui.GoalY - _frozenGoalY) > FrozenEpsilon)
        {
            _frozenSince = now;
            _frozenPlayerY = ui.PlayerY;
            _frozenGoalY = ui.GoalY;
        }
        if (now - _frozenSince >= FrozenUiMs)
        {
            _recoverUntil = now + FrozenRecoverMs;
            _frozenSince = now;
            _reel.Reset(Seconds(now));
            AppLog.Line("Frozen fishing UI · releasing input and resetting tracker");
        }
        if (now < _recoverUntil)
        {
            ReleaseLeft();
            SetStatus("Fishing · recovering tracker");
            return RecoverPollMs;
        }

        var decision = _reel.Decide(ui.Metrics, PerfectVisualReelTuning.Engine, Seconds(now));
        LastReelMode = decision.Mode;
        LastProgress = Math.Clamp(1 - Math.Abs(decision.Error), 0, 1);
        switch (_hold.Step(now, decision.Held, _leftDown, ui.Metrics.Bar, ui.PlayerHeight))
        {
            case HoldAction.Press:
                _input.LeftDown();
                _leftDown = true;
                break;
            case HoldAction.Release:
                if (decision.Held) _debug?.Log(now, "HOLD-LOST bar not rising while held · pressing again");
                else if (!_leftDown) _debug?.Log(now, "RELEASE-LOST bar not falling while released · releasing again");
                _input.LeftUp();
                _leftDown = false;
                break;
        }
        _debug?.Log(now, $"TRACK mode={decision.Mode} bar={ui.Metrics.Bar:F4} fish={ui.Metrics.Fish:F4} " +
            $"size={ui.PlayerHeight:F4} err={decision.Error:F4} u={decision.Control:F2} hold={decision.Held} down={_leftDown}");
        SetStatus("Fishing · tracking");
        return TrackPollMs;
    }


    private int StepReel(ReelReading reading, long now)
    {
        _lastSeen = now;
        LastProgress = reading.Progress;
        bool onFish = reading.CursorY is not null && !reading.CursorInBlue;
        // AREA AMAN (TargetY) yang digerakkan klik; garis putih (CursorY) = target ikan.
        bool hold = _controller.Update(reading.TargetY, reading.CursorY, now);
        if (hold && !_leftDown) { _input.LeftDown(); _leftDown = true; }
        else if (!hold && _leftDown) { _input.LeftUp(); _leftDown = false; }
        int pct = (int)Math.Round(reading.Progress * 100);
        _debug?.Log(now, $"REEL zone={reading.TargetY?.ToString() ?? "-"} fish={reading.CursorY?.ToString() ?? "-"} " +
            $"offFish={!onFish} progress={reading.Progress:F2} hold={hold} capMs={_lastCaptureMs} " +
            $"holdUp={_controller.HoldMovesUp}");
        SetStatus(reading.CursorY is null
            ? $"Reeling… cursor lost ({pct}%)"
            : $"Reeling… {pct}% · {(onFish ? "on fish" : "OFF FISH")}");
        return ReelPollMs;
    }

    // deteksi & ROI

    private long _lastCaptureMs;

    private ReelReading? Detect(PixelRect client, bool full)
    {
        PixelRect area = full ? SearchArea(client) : Clamp(_roi ?? SearchArea(client), client);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var frame = _screen.Capture(area);
        sw.Stop();
        _lastCaptureMs = sw.ElapsedMilliseconds;
        if (frame is null) return null;
        var reading = ReelBarAnalyzer.Analyze(frame, client.H);
        if (reading is not null)
        {
            int mx = Math.Max(30, client.H * 6 / 100), my = Math.Max(40, client.H * 8 / 100);
            int x0 = area.X + Math.Min(reading.LeftX, reading.RightX) - mx;
            int y0 = area.Y + Math.Min(reading.Top, reading.RightTop) - my;
            int x1 = area.X + Math.Max(reading.LeftX, reading.RightX) + mx;
            int y1 = area.Y + Math.Max(reading.Bottom, reading.RightBottom) + my;
            _roi = Clamp(new PixelRect(x0, y0, x1 - x0, y1 - y0), client);
            if (Phase == FishingPhase.Reel)
                _debug?.DumpFrame(now: Environment.TickCount64, frame, area);
        }
        return reading;
    }

    private (ReelReading? Reading, bool RoiFailed) DetectRoi(PixelRect client)
    {
        var reading = Detect(client, full: false);
        return (reading, reading is null);
    }

    private static PixelRect SearchArea(PixelRect c) =>
        new(c.X + c.W * 15 / 100, c.Y + c.H * 10 / 100, c.W * 70 / 100, c.H * 80 / 100);

    private static PixelRect Clamp(PixelRect r, PixelRect c)
    {
        int x0 = Math.Max(c.X, r.X), y0 = Math.Max(c.Y, r.Y);
        int x1 = Math.Min(c.Right, r.Right), y1 = Math.Min(c.Bottom, r.Bottom);
        return new PixelRect(x0, y0, Math.Max(8, x1 - x0), Math.Max(8, y1 - y0));
    }

    private void Enter(FishingPhase phase, long now)
    {
        Phase = phase;
        if (phase is FishingPhase.WalkToSpot or FishingPhase.Craft) _facingRetryAt = 0;   // a walk turns the character again
        SetStatus(phase switch
        {
            FishingPhase.EquipRod => "Equipping rod…",
            FishingPhase.CastDown or FishingPhase.CastUp => "Casting…",
            FishingPhase.WaitBite => "Waiting for bite…",
            FishingPhase.Reel => "Reeling…",
            FishingPhase.Refill => "Refilling bait…",
            FishingPhase.Craft => "Auto Craft…",
            FishingPhase.WalkToSpot => "Walking to saved fishing spot…",
            FishingPhase.StartRefill => "Checking Common bait…",
            _ => StatusText,
        });
    }

    private void SetStatus(string text)
    {
        if (StatusText == text) return;
        StatusText = text;
        // Outside the reel (which updates every frame) every status goes to the reel log, so a stall between
        // casts (bait selector, camera, errands) shows up there.
        if (Phase != FishingPhase.Reel) _debug?.Log(_now(), $"STATUS [{Phase}] {text}");
        StatusChanged?.Invoke();
    }

    private string? _uiState;

    /// <summary>Logs when the memory reading of the minigame UI changes kind (unreadable / no UI / idle / running).</summary>
    private void TraceUi(FishingUiReading? ui, long now)
    {
        string state = ui is null ? "unreadable" : ui.Active ? "running" : ui.HasUi ? "idle" : "no FishingUIBill";
        if (state == _uiState) return;
        _uiState = state;
        _debug?.Log(now, $"UI {state} [{Phase}]");
    }

    private void ReleaseLeft()
    {
        if (_leftDown) { _input.LeftUp(); _leftDown = false; }
    }
}
