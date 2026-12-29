using System.Numerics;
using SupaGPO.Core.Input;
using SupaGPO.Core.Settings;
using SupaGPO.Core.Visual;

namespace SupaGPO.Core.Fishing;

public enum CraftState
{
    Idle, PutAwayRod, WalkToCraft, Interact, Chat, WaitMenu, SelectBait, OpenSlot, PickFish, Craft, Confirm, ChooseAmount, AfterCraft,
    CloseMenu, WalkBack, Restore, EquipRod, Done, Failed
}

/// <summary>
/// Auto Craft trip to Blacksmith Sen ("Crafts Legendary bait at Sen, returns to your fishing spot, and resumes
/// fishing"). Walking follows the original: put the rod away, walk the recorded route to the "crafting" checkpoint
/// with a fixed camera, and back. At Sen (GPO UI verified live 2026-12-02): T at the "Blacksmith Sen · Interact"
/// prompt → Yes ("If you have Blueprints…") → close the "Take a look!" bar with "..." → Legendary Fish Bait →
/// + slot → pick a Legendary fish → CRAFT (Accept a confirmation if one shows) → repeat while Legendary fish
/// remain and the Legendary bait is under 300 → Close. Death/respawn aborts ("Crafting interrupted by death or
/// respawn"). For a stack of more than one fish CRAFT opens the amount window (craftCountSelector): the amount
/// (the stack, capped by the room under 300) is typed and checked, then "Craft Selected"; if the typed amount
/// cannot be confirmed, "Craft 1" instead, so no more is ever crafted than intended.
/// </summary>
public sealed class LegendaryCraftRunner
{
    private const long RodDelayMs = 600, StepMs = 600, MenuTimeoutMs = 8000, ConfirmWaitMs = 2500, AfterCraftMs = 1500;
    private const int MaxTries = 4, MaxBarClicks = 6, BaitCap = 300;
    // Sen's Yes shows about 1 s after T (every trip in the 2026-12-05 log).
    private const long AnswerTimeoutMs = 4000;
    private const int MaxInteractTries = 3;
    // The menu opens about 1.3 s after Yes (2026-12-05 log); Yes is clicked again when it has not by then.
    private const long YesRetryMs = 2000;
    private const int MaxYesClicks = 4;
    private int _yesClicks;
    private const long WalkRetryWaitMs = 1500;
    private const int MaxWalkBackRetries = 2;
    private int _walkBackRetries;

    private readonly IInput _input;
    private readonly RouteWalker _walker;
    private readonly Func<Vector3?> _position;
    private readonly Func<long> _characterId;
    private readonly Func<PixelRect?> _clientRect;
    private readonly ISenCraftGui _gui;
    private readonly GuiClicker _clicker;

    private ICraftPaths? _paths;
    private float _walkerRadius;
    private FishingSetup? _setup;
    private FishingSettings _settings = new();
    private long _since, _character, _nextAt;
    private int _tries, _barClicks, _baitRoom, _interactTries;
    // The fish this trip put in the slot; null = the slot holds nothing we chose (it can come back filled from the
    // last trip, "1/1" with no name or stack size), so a fish is picked again to learn the stack.
    private string? _craftingFish;
    private int _craftingCount;     // fish of that stack still to craft
    // A whole stack was crafted but the slot still reads "1/1" (live 2026-12-05): the fish list, once + opens it
    // again, must show that stack gone or smaller, else the craft did not happen and is taken back.
    private string? _verifyFish;
    private int _verifyCount, _verifyBatch;
    // Live 2026-12-05: fish caught since the last visit do not show, and + opens nothing, until Legendary Fish Bait
    // is clicked again, even while it is already selected. Clicked on every visit, and again when + stays shut.
    private bool _needRefresh;
    private int _refreshes;
    private const int MaxRefreshes = 3, PlusTriesBeforeRefresh = 2;
    private int _batch = 1;         // bait the pending craft makes
    private int _typeTries;
    private bool _amountSent;       // "Craft Selected" or "Craft 1" clicked
    public const int MaxTypeTries = 3;

    public CraftState State { get; private set; } = CraftState.Idle;
    public string? FailureReason { get; private set; }
    public bool Finished => State is CraftState.Done or CraftState.Failed;
    public int Crafted { get; private set; }
    /// <summary>The trip found no Legendary fish to craft (the macro backs off before the next trip).</summary>
    public bool NothingToCraft { get; private set; }

    public LegendaryCraftRunner(IInput input, RouteWalker walker, Func<Vector3?> position, Func<long> characterId,
        Func<PixelRect?> clientRect, ISenCraftGui gui, GuiClicker clicker)
    {
        _input = input;
        _walker = walker;
        _position = position;
        _characterId = characterId;
        _clientRect = clientRect;
        _gui = gui;
        _clicker = clicker;
    }

    /// <summary>Null when the trip can start, otherwise the reason (wording follows the original macro).</summary>
    public static string? Validate(ICraftPaths? paths, FishingSetup? setup, Vector3? position)
    {
        if (paths is null) return "Crafting route is empty";
        if (setup is null) return "Fishing camera not saved";
        if (position is null) return "Cannot read character position";
        return paths.Validate(position.Value);
    }

    /// <summary>A trip along a recorded route (the player's own; the original macro's behaviour).</summary>
    public bool Start(RecordedFishingRoute? route, FishingSetup? setup, FishingSettings settings, long now) =>
        Start(route is null ? null : new RouteCraftPaths(route, CraftPathKind.OwnRoute), setup, settings, now);

    /// <summary>
    /// Waypoint radius while walking a planned path. Its waypoints are corners: passing them at the route's 3.5
    /// studs would cut each corner toward the wall the path bends around.
    /// </summary>
    public const float PlannedWaypointRadius = 1.5f;

    public bool Start(ICraftPaths? paths, FishingSetup? setup, FishingSettings settings, long now)
    {
        FailureReason = Validate(paths, setup, _position());
        if (FailureReason is not null) { State = CraftState.Failed; return false; }
        _paths = paths;
        _walkerRadius = _walker.WaypointRadius;
        if (paths!.Kind == CraftPathKind.Planned) _walker.WaypointRadius = PlannedWaypointRadius;
        _setup = setup;
        _settings = settings;
        _character = _characterId();
        Crafted = 0;
        NothingToCraft = false;
        _interactTries = 0;
        _walkBackRetries = 0;
        _craftingFish = null;
        _craftingCount = 0;
        _verifyFish = null;
        _needRefresh = true;
        _refreshes = 0;
        // The bait count is only readable while the rod is held, so take it before putting the rod away.
        _baitRoom = BaitCap - (_gui.LegendaryBaitCount() ?? 0);
        _input.TapKey(RodKey(settings)); // put the rod away before walking
        Enter(CraftState.PutAwayRod, now);
        return true;
    }

    public (int SleepMs, string Status) Step(long now)
    {
        if (Finished || State == CraftState.Idle) return (100, StatusText());
        if (_characterId() != _character) return Fail("Crafting interrupted by death or respawn");
        if (now < _nextAt) return (Math.Max(10, (int)(_nextAt - now)), StatusText());
        PixelRect client = _clientRect() ?? new PixelRect(0, 0, 0, 0);

        switch (State)
        {
            case CraftState.PutAwayRod:
                if (now - _since < RodDelayMs) return (50, "Auto Craft · putting the rod away");
                if (_paths!.ToSen(_position() ?? default) is not { } toSen) return Fail(PathFailure("to Blacksmith Sen"));
                _walker.Start(toSen, now);
                Enter(CraftState.WalkToCraft, now);
                return (20, "Auto Craft · walking to Blacksmith Sen");

            case CraftState.WalkToCraft:
                switch (_walker.Step(now))
                {
                    case RouteWalkStatus.Walking:
                        if (_gui.SenPromptVisible(out _)) { _walker.Cancel(); Enter(CraftState.Interact, now); return (300, "Auto Craft · at Blacksmith Sen"); }
                        return (30, $"Auto Craft · to Blacksmith Sen ({_walker.WaypointIndex + 1}/{_walker.WaypointCount})");
                    case RouteWalkStatus.Arrived:
                        Enter(CraftState.Interact, now);
                        return (300, "Auto Craft · at Blacksmith Sen");
                    default:
                        return Fail(WalkFailure("to Blacksmith Sen"));
                }

            case CraftState.Interact:
                if (_gui.Menu() is not null) { Enter(CraftState.WaitMenu, now); return (50, "Auto Craft · menu open"); }
                if (_gui.Chat() is { } open && open.Text.Contains("Blueprints", StringComparison.OrdinalIgnoreCase))
                {
                    Enter(CraftState.Chat, now);   // the click on the prompt opened him
                    return (50, "Auto Craft · Blacksmith Sen answered");
                }
                if (!_gui.SenPromptVisible(out ushort key))
                {
                    if (now - _since > 3000) return Fail("Auto Craft · the Blacksmith Sen prompt did not show");
                    return (100, "Auto Craft · waiting for the Blacksmith Sen prompt");
                }
                _input.TapKey(key);
                _interactTries++;
                Enter(CraftState.Chat, now);
                _nextAt = now + StepMs;
                return (100, "Auto Craft · talking to Blacksmith Sen");

            case CraftState.Chat:
            {
                if (_gui.Menu() is not null) { Enter(CraftState.WaitMenu, now); return (50, "Auto Craft · menu open"); }
                var c = _gui.Chat();
                if (c?.Go is GuiRect yes && c.Text.Contains("Blueprints", StringComparison.OrdinalIgnoreCase))
                {
                    _clicker.Click(client, yes);
                    _yesClicks = 1;
                    Enter(CraftState.WaitMenu, now);
                    _nextAt = now + 800;
                    return (100, "Auto Craft · Yes");
                }
                if (now - _since > AnswerTimeoutMs)
                {
                    string seen = SenSeen(c);
                    if (_interactTries >= MaxInteractTries) return Fail($"Auto Craft · Blacksmith Sen did not answer ({seen})");
                    Enter(CraftState.Interact, now);
                    // Live 2026-12-05: T at the prompt opened nothing, twice. A click in the game takes the keyboard
                    // back from a focused text box (the chat bar), and a clickable prompt opens him by itself.
                    if (c is null && _gui.SenPromptRect() is GuiRect prompt && _clicker.Click(client, prompt))
                    {
                        _nextAt = now + StepMs;
                        return (100, $"Auto Craft · clicking the Blacksmith Sen prompt ({seen})");
                    }
                    return (100, $"Auto Craft · retrying interact ({seen})");
                }
                return (100, "Auto Craft · waiting for Blacksmith Sen");
            }

            case CraftState.WaitMenu:
                if (_gui.Menu() is null)
                {
                    // Live 2026-12-05 (both accounts): Yes was clicked, yet the dialogue stayed open with Yes still
                    // showing and the menu never came. While Sen still asks, click Yes again.
                    var c = _gui.Chat();
                    if (now - _since > YesRetryMs && _yesClicks < MaxYesClicks
                        && c?.Go is GuiRect yes && c.Text.Contains("Blueprints", StringComparison.OrdinalIgnoreCase))
                    {
                        _clicker.Click(client, yes);
                        _yesClicks++;
                        Enter(CraftState.WaitMenu, now);
                        return (100, $"Auto Craft · Yes again ({_yesClicks}), the menu did not open");
                    }
                    if (now - _since > MenuTimeoutMs) return Fail($"Auto Craft · waiting for crafting menu timed out ({SenSeen(c)})");
                    return (100, "Auto Craft · waiting for the crafting menu");
                }
                if (CloseDialogueBar(now, client)) return (100, "Auto Craft · closing the dialogue bar");
                Enter(CraftState.SelectBait, now);
                return (50, "Auto Craft · crafting menu open");

            case CraftState.SelectBait:
            {
                if (_gui.Menu() is not { } m) return Fail("Auto Craft · crafting menu closed");
                if (CloseDialogueBar(now, client)) return (100, "Auto Craft · closing the dialogue bar");
                if (m.LegendarySelected && !_needRefresh) { Enter(CraftState.OpenSlot, now); return (50, "Auto Craft · Legendary Fish Bait selected"); }
                if (++_tries > MaxTries || m.LegendaryBait is not GuiRect entry) return Fail("Auto Craft · could not select Legendary Fish Bait");
                if (m.BlueprintList is GuiRect list && !list.Contains(entry.CenterX, entry.CenterY))
                {
                    _clicker.Scroll(client, list, entry.CenterY > list.CenterY ? -120 : 120);
                    _nextAt = now + 300;
                    return (100, "Auto Craft · scrolling to Legendary Fish Bait");
                }
                _clicker.Click(client, entry);
                if (_needRefresh) { _needRefresh = false; _refreshes++; }
                _nextAt = now + StepMs;
                return (100, _refreshes > 1 ? "Auto Craft · clicking Legendary Fish Bait again to refresh the fish list"
                    : "Auto Craft · selecting Legendary Fish Bait");
            }

            case CraftState.OpenSlot:
            {
                if (_gui.Menu() is not { } m) return Fail("Auto Craft · crafting menu closed");
                if (_baitRoom <= 0) { Enter(CraftState.CloseMenu, now); return (50, "Auto Craft · Legendary bait is full (300)"); }
                if (m.SlotFilled && _craftingFish is not null) { Enter(CraftState.Craft, now); return (50, "Auto Craft · fish in the slot"); }
                if (m.Fish.Count > 0) { Enter(CraftState.PickFish, now); return (50, "Auto Craft · choosing a Legendary fish"); }
                if (_tries >= PlusTriesBeforeRefresh && _refreshes < MaxRefreshes)
                {
                    // + stays shut: the fish list is stale until Legendary Fish Bait is clicked again.
                    _needRefresh = true;
                    Enter(CraftState.SelectBait, now);
                    return (50, "Auto Craft · the fish list did not open · refreshing");
                }
                if (++_tries > MaxTries || m.Slot is not GuiRect slot)
                {
                    if (m.SlotFilled && Crafted == 0)
                    {
                        // A slot filled from before whose list will not open: craft it without knowing the stack.
                        _craftingFish = "";
                        _craftingCount = 1;
                        Enter(CraftState.Craft, now);
                        return (50, "Auto Craft · fish in the slot");
                    }
                    // The + slot opens no list: no Legendary fish left.
                    NothingToCraft = Crafted == 0;
                    Enter(CraftState.CloseMenu, now);
                    return (50, Crafted == 0 ? "Auto Craft · no Legendary fish to craft" : $"Auto Craft · crafted {Crafted}");
                }
                _clicker.Click(client, slot);
                _nextAt = now + StepMs;
                return (100, "Auto Craft · opening the fish slot (+)");
            }

            case CraftState.PickFish:
            {
                if (_gui.Menu() is not { } m) return Fail("Auto Craft · crafting menu closed");
                if (m.SlotFilled && _craftingFish is not null) { Enter(CraftState.Craft, now); return (50, "Auto Craft · fish in the slot"); }
                if (_verifyFish is not null && m.Fish.Count > 0)
                {
                    var again = m.Fish.FirstOrDefault(f => f.Name == _verifyFish);
                    _verifyFish = null;
                    if (again is not null && again.Count >= _verifyCount)
                    {
                        Crafted -= _verifyBatch;
                        _baitRoom += _verifyBatch;
                        NothingToCraft = false;
                        Enter(CraftState.CloseMenu, now);
                        return (50, $"Auto Craft · {again.Name} is still x{again.Count}: craft did not complete · closing");
                    }
                }
                // x1 first: those craft without the amount window.
                var fish = m.Fish.Where(f => f.Count > 0 && f.Button is not null).OrderBy(f => f.Count == 1 ? 0 : 1).FirstOrDefault();
                if (fish is null)
                {
                    NothingToCraft = Crafted == 0;
                    Enter(CraftState.CloseMenu, now);
                    return (50, Crafted == 0 ? "Auto Craft · no Legendary fish to craft" : $"Auto Craft · crafted {Crafted}");
                }
                if (++_tries > MaxTries) return Fail($"Auto Craft · could not put {fish.Name} in the slot");
                _craftingFish = fish.Name;
                _craftingCount = fish.Count;
                _clicker.Click(client, fish.Button!.Value);
                _nextAt = now + StepMs;
                return (100, $"Auto Craft · choosing {fish.Name}");
            }

            case CraftState.Craft:
            {
                if (_gui.Menu() is not { } m) return Fail("Auto Craft · crafting menu closed");
                if (!m.SlotFilled) { Enter(CraftState.OpenSlot, now); return (50, "Auto Craft · slot empty"); }
                if (m.Craft is not GuiRect craft) return Fail("Auto Craft · CRAFT button not found");
                _clicker.Click(client, craft);
                _batch = 1;
                _typeTries = 0;
                _amountSent = false;
                Enter(CraftState.Confirm, now);
                _nextAt = now + 400;
                return (100, $"Auto Craft · CRAFT ({_craftingFish})");
            }

            case CraftState.ChooseAmount:
                return ChooseAmount(now, client);

            case CraftState.Confirm:
            {
                if (!_amountSent && _gui.CountSelector() is not null) { Enter(CraftState.ChooseAmount, now); return (50, "Auto Craft · choosing the amount"); }
                if (_gui.Confirmation() is { Accept: GuiRect accept }) _clicker.Click(client, accept);
                else if (now - _since < ConfirmWaitMs && _gui.Menu() is { SlotFilled: true }) return (100, "Auto Craft · waiting for the craft");
                Enter(CraftState.AfterCraft, now);
                _nextAt = now + AfterCraftMs;
                return (100, "Auto Craft · crafting");
            }

            case CraftState.AfterCraft:
            {
                if (_gui.Menu() is not { } m) return Fail("Auto Craft · crafting menu closed");
                int left = _craftingCount - _batch;
                if (m.SlotFilled)
                {
                    // Part of a stack crafted: the rest of it stays in the slot (live 2026-12-05). With the fish list
                    // open, the stack must have shrunk; an unchanged stack means the craft did not happen.
                    var stack = _craftingFish is null ? null : m.Fish.FirstOrDefault(f => f.Name == _craftingFish);
                    bool shrank = stack is null || stack.Count < _craftingCount;
                    if (_craftingFish is null || !shrank)
                    {
                        Enter(CraftState.CloseMenu, now);
                        return (50, "Auto Craft · craft did not complete · closing");
                    }
                    if (left > 0) _craftingCount = left;
                    else
                    {
                        // The whole stack went in, yet the slot can still read "1/1": check it in the list after +.
                        _verifyFish = _craftingFish;
                        _verifyCount = _craftingCount;
                        _verifyBatch = _batch;
                        _craftingFish = null;
                    }
                }
                else _craftingFish = null;    // the stack is used up: the next fish is picked from the list
                Crafted += _batch;
                _baitRoom -= _batch;
                Enter(CraftState.OpenSlot, now);
                return (50, $"Auto Craft · crafted {Crafted} Legendary bait");
            }

            case CraftState.CloseMenu:
            {
                // Capped: a menu that still reads as open after X (2026-12-03: GPO disables the Crafting ScreenGui
                // and leaves Main Visible) must not keep the macro clicking forever.
                if (_tries < MaxTries && _gui.Confirmation() is { Decline: GuiRect no }) { _tries++; _clicker.Click(client, no); _nextAt = now + 500; return (100, "Auto Craft · closing"); }
                if (_tries < MaxTries && _gui.Menu() is { Close: GuiRect x }) { _tries++; _clicker.Click(client, x); _nextAt = now + StepMs; return (100, "Auto Craft · closing the menu"); }
                if (_gui.Chat() is { } c && now - _since < 6000)
                {
                    if ((c.EndChat ?? c.Stop) is GuiRect end) _clicker.Click(client, end);
                    _nextAt = now + StepMs;
                    return (100, "Auto Craft · closing the dialogue");
                }
                var spot = new Vector3((float)_setup!.X, (float)_setup.Y, (float)_setup.Z);
                if (_paths!.Back(_position() ?? default, spot) is not { } back) return Fail(PathFailure("back to fishing spot"));
                _walker.Start(back, now);
                Enter(CraftState.WalkBack, now);
                return (20, "Auto Craft · returning to saved fishing spot");
            }

            case CraftState.WalkBack:
                switch (_walker.Step(now))
                {
                    case RouteWalkStatus.Walking:
                        return (30, $"Auto Craft · returning to saved fishing spot ({_walker.WaypointIndex + 1}/{_walker.WaypointCount})");
                    case RouteWalkStatus.Arrived:
                        Enter(CraftState.Restore, now);
                        return (100, "Auto Craft · back at fishing spot");
                    case RouteWalkStatus.Stuck when _walkBackRetries < MaxWalkBackRetries:
                        // Live 2026-12-05 (RDP account): right after the menu closed the character did not move for
                        // 3 s and the trip stopped at Sen. Wait, close whatever is still open, and walk again.
                        _walkBackRetries++;
                        Enter(CraftState.CloseMenu, now);
                        _nextAt = now + WalkRetryWaitMs;
                        return (100, $"Auto Craft · not moving yet, walking back again ({_walkBackRetries}/{MaxWalkBackRetries})");
                    default:
                        return Fail(WalkFailure("back to fishing spot"));
                }

            case CraftState.Restore:
                if (_clientRect() is PixelRect c2)
                    _input.MoveCursor(c2.X + (int)Math.Round(_setup!.CursorU * c2.W), c2.Y + (int)Math.Round(_setup.CursorV * c2.H));
                _input.TapKey(RodKey(_settings));
                Enter(CraftState.EquipRod, now);
                return ((int)RodDelayMs, "Auto Craft · restoring fishing camera");

            case CraftState.EquipRod:
                if (now - _since < RodDelayMs) return (50, "Auto Craft · re-equipping fishing rod");
                Enter(CraftState.Done, now);
                return (100, Crafted > 0 ? $"Auto Craft complete · {Crafted} Legendary bait crafted" : "Auto Craft complete · resuming fishing");
        }
        return (100, StatusText());
    }

    private bool CloseDialogueBar(long now, PixelRect client)
    {
        if (_barClicks >= MaxBarClicks || _gui.Chat() is not { EndChat: GuiRect dots }) return false;
        _clicker.Click(client, dots);
        _barClicks++;
        _nextAt = now + StepMs;
        return true;
    }

    public void Cancel()
    {
        _walker.Cancel();
        if (_paths is not null) _walker.WaypointRadius = _walkerRadius;
        _input.LeftUp();
        State = CraftState.Idle;
    }

    private string WalkFailure(string leg) => WithHint(_walker.Status switch
    {
        RouteWalkStatus.Stuck => $"Auto Craft · stuck walking {leg}; stopped (no camera turning or jumping)",
        RouteWalkStatus.NoPosition => $"Auto Craft · lost character position walking {leg}",
        _ => $"Auto Craft · walking {leg} failed",
    });

    private string PathFailure(string leg) => WithHint($"Auto Craft · no walkable path {leg}");

    /// <summary>A planned path that fails tells the player how to get past it.</summary>
    private string WithHint(string reason) =>
        _paths?.Kind == CraftPathKind.Planned ? $"{reason}. {PlannedCraftPaths.RecordHint}" : reason;

    /// <summary>
    /// The amount window after CRAFT on a stack: type the stack (capped by the room under 300), check that the box
    /// holds it, then "Craft Selected". One fish wanted, or the amount still unconfirmed after
    /// <see cref="MaxTypeTries"/> tries: "Craft 1". Back to <see cref="CraftState.Confirm"/> once the window closes.
    /// </summary>
    private (int, string) ChooseAmount(long now, PixelRect client)
    {
        if (_gui.CountSelector() is not { } sel)
        {
            _amountSent = true;
            Enter(CraftState.Confirm, now);
            return (50, "Auto Craft · crafting");
        }
        if (_amountSent)
        {
            if (now - _since > MenuTimeoutMs) return Fail("Auto Craft · the amount window did not close");
            return (100, "Auto Craft · waiting for the amount window to close");
        }
        int want = Math.Clamp(Math.Min(_craftingCount, _baitRoom), 1, 9999);
        string text = want.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (want > 1 && _typeTries > 0 && _gui.AmountTextIs(text) && sel.CraftSelected is GuiRect selected)
            return SendAmount(client, selected, want, now, $"Auto Craft · Craft Selected ({want} {_craftingFish})");
        if (want == 1 || _typeTries >= MaxTypeTries || sel.Amount is not GuiRect box)
        {
            if (sel.CraftOne is not GuiRect one) return Fail("Auto Craft · Craft 1 button not found");
            return SendAmount(client, one, 1, now, $"Auto Craft · Craft 1 ({_craftingFish})");
        }
        // On a retry, click the label beside the box first: a box that keeps its focus does not clear itself.
        _clicker.TypeInto(client, box, text, _typeTries > 0 ? sel.Label : null, selectAll: true);
        _typeTries++;
        _nextAt = now + 500;
        return (100, $"Auto Craft · typing the amount {want}");
    }

    private (int, string) SendAmount(PixelRect client, GuiRect button, int batch, long now, string status)
    {
        _clicker.Click(client, button);
        _batch = batch;
        _amountSent = true;
        _since = now;
        _nextAt = now + StepMs;
        return (100, status);
    }

    /// <summary>
    /// What was on screen when Sen gave no Blueprints question, for the log: no dialogue with the prompt still up
    /// means T did not reach him; a dialogue is quoted so other words from him can be told apart.
    /// </summary>
    private string SenSeen(NpcChat? chat)
    {
        if (chat is null)
            return _gui.SenPromptVisible(out _) ? "no dialogue, Interact prompt still showing" : "no dialogue, no Interact prompt";
        string text = chat.Text.Trim();
        if (text.Length > 80) text = text[..80] + "…";
        return $"dialogue \"{text}\"{(chat.Go is null ? ", no Yes button" : "")}";
    }

    private (int, string) Fail(string reason)
    {
        _walker.Cancel();
        if (_paths is not null) _walker.WaypointRadius = _walkerRadius;
        _input.LeftUp();
        FailureReason = reason;
        State = CraftState.Failed;
        return (100, reason);
    }

    private void Enter(CraftState s, long now)
    {
        if (s == CraftState.Done) _walker.WaypointRadius = _walkerRadius;
        if (s != State) { _tries = 0; if (s == CraftState.WaitMenu) _barClicks = 0; }
        State = s;
        _since = now;
    }

    private static ushort RodKey(FishingSettings s) => (ushort)(0x30 + Math.Clamp(s.RodSlot, 1, 9));

    private string StatusText() => State switch
    {
        CraftState.Done => "Auto Craft complete",
        CraftState.Failed => FailureReason ?? "Auto Craft failed",
        _ => $"Auto Craft · {State}",
    };
}
