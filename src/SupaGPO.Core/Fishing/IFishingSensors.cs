using System.Numerics;

namespace SupaGPO.Core.Fishing;

/// <summary>
/// Sensor contract for fishing state. Production = RobloxFishingSensors (reads Roblox memory);
/// tests use an in-memory fake.
/// </summary>
public interface IFishingSensors
{
    bool ReelActive { get; }
    int BaitCount { get; }
    string? PreferredBait { get; }
    string[] Fruits { get; }
    string[] SpawnNotices { get; }
    bool AutoOpenChests { get; }
    bool AutoStoreFruits { get; }
    string? LastChestRemoved { get; }
    (float X, float Y, float Z)? CameraPosition { get; }

    // Kontrak Navigasi & Logistik dengan Default Implementation (bebas error CS0535)
    Vector3? GetCharacterPosition() => CameraPosition is { } c ? new Vector3(c.X, c.Y, c.Z) : null;
    float? GetCharacterYaw() => null;
    bool IsProximityPromptVisible(string? expectedActionText = null) => false;
    bool IsDialogOrShopOpen() => false;
    bool HasLegendaryFishInInventory() => false;
    int GetCommonBaitCount() => BaitCount;
}