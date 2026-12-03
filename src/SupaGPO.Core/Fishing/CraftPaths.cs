using System.Numerics;
using SupaGPO.Core.Navigation;
using SupaGPO.Core.Settings;

namespace SupaGPO.Core.Fishing;

public enum CraftPathKind { OwnRoute, BuiltInRoute, Planned }

/// <summary>How an Auto Craft trip walks to Blacksmith Sen and back to the saved fishing spot.</summary>
public interface ICraftPaths
{
    CraftPathKind Kind { get; }

    /// <summary>Null when the trip can start from <paramref name="position"/>, otherwise the reason.</summary>
    string? Validate(Vector3 position);

    IReadOnlyList<Vector3>? ToSen(Vector3 from);

    /// <summary>The walk back; ends at <paramref name="spot"/>.</summary>
    IReadOnlyList<Vector3>? Back(Vector3 from, Vector3 spot);
}

/// <summary>A recorded route with "fishing" and "crafting" checkpoints (the original macro's behaviour).</summary>
public sealed class RouteCraftPaths(RecordedFishingRoute route, CraftPathKind kind) : ICraftPaths
{
    public CraftPathKind Kind => kind;

    public string? Validate(Vector3 position) =>
        !route.Checkpoints.ContainsKey("crafting") || !route.Checkpoints.ContainsKey("fishing")
            ? "Invalid crafting checkpoint"
            : route.ValidateStart(position);

    public IReadOnlyList<Vector3>? ToSen(Vector3 from) => route.PathToCheckpoint(from, "crafting");

    public IReadOnlyList<Vector3>? Back(Vector3 from, Vector3 spot) =>
        route.PathToCheckpoint(from, "fishing") is { } path ? [.. path, spot] : null;
}

/// <summary>Paths found by <see cref="NavPathfinder"/> to Sen (found live) and back to the saved spot.</summary>
public sealed class PlannedCraftPaths(Func<Vector3, Vector3, NavPlan> plan, Func<Vector3?> sen) : ICraftPaths
{
    public const string SenMissing = "Blacksmith Sen not found nearby";
    public const string NoPath = "No walkable path to Blacksmith Sen from your spot. Record a route in Settings → Advanced.";
    public const string RecordHint = "Record a route in Settings → Advanced.";

    private IReadOnlyList<Vector3>? _toSen;

    public CraftPathKind Kind => CraftPathKind.Planned;

    /// <summary>The last plan made (for the log).</summary>
    public NavPlan? LastPlan { get; private set; }

    public string? Validate(Vector3 position)
    {
        _toSen = null;
        if (sen() is not { } target) return SenMissing;
        LastPlan = plan(position, target);
        if (LastPlan.Waypoints is null) return NoPath;
        _toSen = LastPlan.Waypoints;
        return null;
    }

    public IReadOnlyList<Vector3>? ToSen(Vector3 from) => _toSen;

    public IReadOnlyList<Vector3>? Back(Vector3 from, Vector3 spot)
    {
        LastPlan = plan(from, spot);
        return LastPlan.Waypoints is { } path ? [.. path, spot] : null;
    }
}

/// <summary>Which paths an Auto Craft trip uses: own route, then the built-in route when it fits, then pathfinding.</summary>
public static class CraftPathChooser
{
    public static ICraftPaths? Choose(RecordedFishingRoute? own, RecordedFishingRoute? builtIn, FishingSetup? setup,
        Vector3? position, Func<ICraftPaths> planned)
    {
        if (own is not null) return new RouteCraftPaths(own, CraftPathKind.OwnRoute);
        if (setup is null)   // the trip cannot start; the built-in route lets it say the spot is missing
            return builtIn is null ? null : new RouteCraftPaths(builtIn, CraftPathKind.BuiltInRoute);
        var spot = new Vector3((float)setup.X, (float)setup.Y, (float)setup.Z);
        if (builtIn is not null && position is { } p
            && builtIn.ValidateFishingSpot(spot) is null && builtIn.ValidateStart(p) is null)
            return new RouteCraftPaths(builtIn, CraftPathKind.BuiltInRoute);
        return planned();
    }
}
