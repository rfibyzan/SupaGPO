using System.Numerics;
using SupaGPO.Core.Input;
using SupaGPO.Core.Settings;
using SupaGPO.Core.Visual;

namespace SupaGPO.Core.Fishing;

/// <summary>Locates the crafting menu's "Craft Selected" button on screen; null while the menu is closed.</summary>
public interface ICraftMenu
{
    PixelRect? FindCraftButton();
}

public enum CraftState
{
    Idle, PutAwayRod, WalkToCraft, Interact, WaitMenu, ClickDown, ClickUp, AfterClick,
    WalkBack, Restore, EquipRod, Done, Failed
}

/// <summary>
/// Auto Craft trip, following the original's status sequence ("Crafts Legendary bait at Sen, returns to
/// your fishing spot, and resumes fishing"): put rod away → walk the recorded route to crafting →
/// E at Sen → wait for crafting menu → click "Craft Selected" → walk back → restore the saved cast
/// cursor (camera was never turned) → re-equip rod. Death/respawn mid-trip aborts
/// ("Crafting interrupted by death or respawn").
/// Not yet reproduced: reading/scrolling the legendary fish list and verifying that the fish count
/// decreased — those GUI names still need live confirmation (see GuiTreeDumper).
/// </summary>
public sealed class LegendaryCraftRunner
{
    private const long RodDelayMs = 600, InteractDelayMs = 400, MenuTimeoutMs = 6000, ClickHoldMs = 60, AfterClickMs = 900;

    private readonly IInput _input;
    private readonly RouteWalker _walker;
    private readonly Func<Vector3?> _position;
    private readonly Func<long> _characterId;
    private readonly Func<PixelRect?> _clientRect;
    private readonly ICraftMenu _menu;

    private RecordedFishingRoute? _route;
    private FishingSetup? _setup;
    private FishingSettings _settings = new();
    private long _since, _character;
    private int _clicks, _interactTries;

    public CraftState State { get; private set; } = CraftState.Idle;
    public string? FailureReason { get; private set; }
    public bool Finished => State is CraftState.Done or CraftState.Failed;

    public LegendaryCraftRunner(IInput input, RouteWalker walker, Func<Vector3?> position, Func<long> characterId,
        Func<PixelRect?> clientRect, ICraftMenu menu)
    {
        _input = input;
        _walker = walker;
        _position = position;
        _characterId = characterId;
        _clientRect = clientRect;
        _menu = menu;
    }

    /// <summary>Null when the trip can start, otherwise the reason it cannot.</summary>
    public static string? Validate(RecordedFishingRoute? route, FishingSetup? setup, Vector3? position)
    {
        if (route is null) return "Crafting route is empty";
        if (!route.Checkpoints.ContainsKey("crafting") || !route.Checkpoints.ContainsKey("fishing")) return "Invalid crafting checkpoint";
        if (setup is null) return "Fishing camera not saved";
        if (route.ValidateFishingSpot(new Vector3((float)setup.X, (float)setup.Y, (float)setup.Z)) is { } spot) return spot;
        if (position is null) return "Cannot read character position";
        return route.ValidateStart(position.Value);
    }

    public bool Start(RecordedFishingRoute? route, FishingSetup? setup, FishingSettings settings, long now)
    {
        FailureReason = Validate(route, setup, _position());
        if (FailureReason is not null) { State = CraftState.Failed; return false; }
        _route = route;
        _setup = setup;
        _settings = settings;
        _character = _characterId();
        _clicks = 0;
        _interactTries = 0;
        _input.TapKey(RodKey(settings));
        Enter(CraftState.PutAwayRod, now);
        return true;
    }

    public (int SleepMs, string Status) Step(long now)
    {
        if (Finished || State == CraftState.Idle) return (100, StatusText());
        if (_characterId() != _character) return Fail("Crafting interrupted by death or respawn");

        switch (State)
        {
            case CraftState.PutAwayRod:
                if (now - _since < RodDelayMs) return (50, "Auto Craft: putting rod away");
                _walker.Start(_route!.PathToCheckpoint(_position()!.Value, "crafting")!, now);
                Enter(CraftState.WalkToCraft, now);
                return (20, "Auto Craft: walking to crafting");

            case CraftState.WalkToCraft:
                switch (_walker.Step(now))
                {
                    case RouteWalkStatus.Walking:
                        return (30, $"Auto Craft: to crafting ({_walker.WaypointIndex + 1}/{_walker.WaypointCount})");
                    case RouteWalkStatus.Arrived:
                        Enter(CraftState.Interact, now);
                        return ((int)InteractDelayMs, "Auto Craft: crafting location reached");
                    default:
                        return Fail(WalkFailure("to crafting"));
                }

            case CraftState.Interact:
                _input.TapKey(0x45); // E at Blacksmith Sen
                _interactTries++;
                Enter(CraftState.WaitMenu, now);
                return (200, "Auto Craft: waiting for crafting menu");

            case CraftState.WaitMenu:
                if (_menu.FindCraftButton() is not null) { Enter(CraftState.ClickDown, now); return (100, "Auto Craft: crafting menu open"); }
                if (now - _since < MenuTimeoutMs) return (100, "Auto Craft: waiting for crafting menu");
                if (_interactTries < 2) { Enter(CraftState.Interact, now); return (100, "Auto Craft: retrying interact"); }
                return Fail("Auto Craft: waiting for crafting menu timed out");

            case CraftState.ClickDown:
            {
                if (_menu.FindCraftButton() is not PixelRect b) return Fail("Auto Craft: Craft Selected button disappeared");
                _input.MoveCursor(b.X + b.W / 2, b.Y + b.H / 2);
                _input.LeftDown();
                Enter(CraftState.ClickUp, now);
                return ((int)ClickHoldMs, "Auto Craft: Craft Selected");
            }

            case CraftState.ClickUp:
                _input.LeftUp();
                _clicks++;
                Enter(CraftState.AfterClick, now);
                return ((int)AfterClickMs, "Auto Craft: verifying craft completed");

            case CraftState.AfterClick:
                if (now - _since < AfterClickMs) return (50, "Auto Craft: verifying craft completed");
                if (_clicks < Math.Max(1, _settings.CraftClicks) && _menu.FindCraftButton() is not null)
                {
                    Enter(CraftState.ClickDown, now);
                    return (50, "Auto Craft: Craft Selected");
                }
                var back = new List<Vector3>(_route!.PathToCheckpoint(_position() ?? default, "fishing")!)
                {
                    new((float)_setup!.X, (float)_setup.Y, (float)_setup.Z)
                };
                _walker.Start(back, now);
                Enter(CraftState.WalkBack, now);
                return (20, "Auto Craft: returning to saved fishing spot");

            case CraftState.WalkBack:
                switch (_walker.Step(now))
                {
                    case RouteWalkStatus.Walking:
                        return (30, $"Auto Craft: returning to saved fishing spot ({_walker.WaypointIndex + 1}/{_walker.WaypointCount})");
                    case RouteWalkStatus.Arrived:
                        Enter(CraftState.Restore, now);
                        return (100, "Auto Craft: back at fishing spot");
                    default:
                        return Fail(WalkFailure("back to fishing spot"));
                }

            case CraftState.Restore:
                if (_clientRect() is PixelRect c)
                    _input.MoveCursor(c.X + (int)Math.Round(_setup!.CursorU * c.W), c.Y + (int)Math.Round(_setup.CursorV * c.H));
                _input.TapKey(RodKey(_settings));
                Enter(CraftState.EquipRod, now);
                return ((int)RodDelayMs, "Auto Craft: restoring fishing camera");

            case CraftState.EquipRod:
                if (now - _since < RodDelayMs) return (50, "Auto Craft: re-equipping fishing rod");
                Enter(CraftState.Done, now);
                return (100, "Auto Craft complete; resuming fishing");
        }
        return (100, StatusText());
    }

    public void Cancel()
    {
        _walker.Cancel();
        if (State is CraftState.ClickUp) _input.LeftUp();
        State = CraftState.Idle;
    }

    private string WalkFailure(string leg) => _walker.Status switch
    {
        RouteWalkStatus.Stuck => $"Auto Craft: stuck walking {leg}; stopped (no camera turning or jumping)",
        RouteWalkStatus.NoPosition => $"Auto Craft: lost character position walking {leg}",
        _ => $"Auto Craft: walking {leg} failed",
    };

    private (int, string) Fail(string reason)
    {
        _walker.Cancel();
        _input.LeftUp();
        FailureReason = reason;
        State = CraftState.Failed;
        return (100, reason);
    }

    private void Enter(CraftState s, long now) { State = s; _since = now; }

    private static ushort RodKey(FishingSettings s) => (ushort)(0x30 + Math.Clamp(s.RodSlot, 1, 9));

    private string StatusText() => State switch
    {
        CraftState.Done => "Auto Craft complete",
        CraftState.Failed => FailureReason ?? "Auto Craft stopped",
        _ => "Auto Craft",
    };
}
