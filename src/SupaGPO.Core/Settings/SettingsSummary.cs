using SupaGPO.Core.Fishing;
using SupaGPO.Core.Overlay;

namespace SupaGPO.Core.Settings;

/// <summary>One-line descriptions of the current settings, shown under each switch in the app.</summary>
public static class SettingsSummary
{
    public static string Refill(FishingSettings s) => s.RefillWhen == RefillTrigger.EveryCatches
        ? $"Buys at the vendor {Every(s.RefillEvery, lower: true)}"
        : $"Buys at the vendor when {s.RefillThreshold} or fewer are left";

    public static string Sell(FishingSettings s)
    {
        var names = new List<string>();
        if (s.SellCommon) names.Add("Common");
        if (s.SellRare) names.Add("Rare");
        if (s.SellEpic) names.Add("Epic");
        if (s.SellLegendary) names.Add("Legendary");
        return $"{Every(s.SellEveryCatches)} · {(names.Count == 0 ? "no rarity ticked" : string.Join(", ", names))}";
    }

    public static string Craft(FishingSettings s) => $"{Every(s.CraftEvery)} at Blacksmith Sen";

    /// <summary>"Every 25 catches", or "After every catch" when n is 1 (or less).</summary>
    private static string Every(int n, bool lower = false)
    {
        string text = n <= 1 ? "After every catch" : $"Every {n} catches";
        return lower ? char.ToLowerInvariant(text[0]) + text[1..] : text;
    }

    /// <summary>"Bottom center, 24 px from the edge" for a standard position, "Top right, moved" after a drag.</summary>
    public static string OverlayPosition(OverlayPlacement p)
    {
        string name = AnchorName(p.Anchor);
        if (p != OverlayPlacement.For(p.Anchor)) return $"{name}, moved";
        return p.Anchor == OverlayAnchor.Center ? name : $"{name}, {OverlayPlacement.EdgeMargin} px from the edge";
    }

    public static string AnchorName(OverlayAnchor a) => a switch
    {
        OverlayAnchor.TopLeft => "Top left",
        OverlayAnchor.TopCenter => "Top center",
        OverlayAnchor.TopRight => "Top right",
        OverlayAnchor.MiddleLeft => "Middle left",
        OverlayAnchor.Center => "Center",
        OverlayAnchor.MiddleRight => "Middle right",
        OverlayAnchor.BottomLeft => "Bottom left",
        OverlayAnchor.BottomCenter => "Bottom center",
        _ => "Bottom right",
    };

    public static string BaitName(BaitChoice b) => b switch
    {
        BaitChoice.Legendary => "Legendary",
        BaitChoice.Rare => "Rare",
        BaitChoice.Common => "Common",
        _ => "Auto (best first)",
    };
}
