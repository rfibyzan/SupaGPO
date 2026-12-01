using System.Collections.Generic;
using System.Numerics;

namespace SupaGPO.Core.Fishing;

public class FishingRouteConfig
{
    public Vector3 FishingSpot { get; set; }
    public float FishingYaw { get; set; }
    public bool HasFishingSpot { get; set; }

    public Vector3 CommonBaitSpot { get; set; }
    public bool HasCommonBaitSpot { get; set; }

    public Vector3 SellFishSpot { get; set; }
    public bool HasSellFishSpot { get; set; }

    public Vector3 CraftBaitSpot { get; set; }
    public bool HasCraftBaitSpot { get; set; }

    public List<Vector3> WaypointsToBait { get; set; } = new();
    public List<Vector3> WaypointsToSell { get; set; } = new();
    public List<Vector3> WaypointsToCraft { get; set; } = new();

    public float InteractRadius { get; set; } = 4.0f;
}

/// <summary>
/// Common Fish Bait vendor location. The original macro has no built-in vendor coordinates:
/// it requires the player to stand by the vendor's E prompt ("stand by the Common Fish Bait
/// E prompt", "Requires the Common Fish Bait vendor nearby"). Walking is therefore only
/// possible to a spot the user saved themselves.
/// </summary>
public static class BaitShopPositions
{
    public static FishingRouteConfig DefaultRoute { get; } = new();

    public static bool TryGetSavedVendor(out (double X, double Z) vendor)
    {
        if (DefaultRoute.HasCommonBaitSpot)
        {
            vendor = (DefaultRoute.CommonBaitSpot.X, DefaultRoute.CommonBaitSpot.Z);
            return true;
        }
        vendor = default;
        return false;
    }
}
