using SupaGPO.Core.Fishing;
using SupaGPO.Core.Overlay;
using SupaGPO.Core.Settings;
using Xunit;

namespace SupaGPO.Core.Tests;

public class SettingsSummaryTests
{
    [Fact]
    public void Refill_Threshold() => Assert.Equal("Buys at the vendor when 50 or fewer are left",
        SettingsSummary.Refill(new FishingSettings(RefillWhen: RefillTrigger.CommonAtOrBelow, RefillThreshold: 50)));

    [Fact]
    public void Refill_EveryN() => Assert.Equal("Buys at the vendor every 10 catches",
        SettingsSummary.Refill(new FishingSettings(RefillWhen: RefillTrigger.EveryCatches, RefillEvery: 10)));

    [Fact]
    public void Sell() => Assert.Equal("Every 25 catches · Common, Rare, Epic",
        SettingsSummary.Sell(new FishingSettings(SellEveryCatches: 25)));

    [Fact]
    public void Sell_ListsTheTickedRarities()
    {
        Assert.Equal("Every 25 catches · Epic, Legendary",
            SettingsSummary.Sell(new FishingSettings(SellCommon: false, SellRare: false, SellLegendary: true)));
        Assert.Equal("Every 25 catches · no rarity ticked",
            SettingsSummary.Sell(new FishingSettings(SellCommon: false, SellRare: false, SellEpic: false)));
    }

    [Fact]
    public void Craft() => Assert.Equal("Every 50 catches at Blacksmith Sen",
        SettingsSummary.Craft(new FishingSettings(CraftEvery: 50)));

    [Fact]
    public void EveryOneCatch_ReadsAfterEveryCatch()
    {
        Assert.Equal("After every catch at Blacksmith Sen", SettingsSummary.Craft(new FishingSettings(CraftEvery: 1)));
        Assert.Equal("After every catch · Common, Rare, Epic", SettingsSummary.Sell(new FishingSettings(SellEveryCatches: 1)));
        Assert.Equal("Buys at the vendor after every catch",
            SettingsSummary.Refill(new FishingSettings(RefillWhen: RefillTrigger.EveryCatches, RefillEvery: 1)));
    }

    [Fact]
    public void Overlay_Default() => Assert.Equal("Bottom center, 24 px from the edge",
        SettingsSummary.OverlayPosition(OverlayPlacement.Default));

    [Fact]
    public void Overlay_Moved() => Assert.Equal("Top right, moved",
        SettingsSummary.OverlayPosition(new OverlayPlacement(OverlayAnchor.TopRight, 20, 30)));

    [Fact]
    public void Overlay_Center_HasNoEdge() => Assert.Equal("Center",
        SettingsSummary.OverlayPosition(OverlayPlacement.For(OverlayAnchor.Center)));

    [Theory]
    [InlineData(BaitChoice.Auto, "Auto (best first)")]
    [InlineData(BaitChoice.Legendary, "Legendary")]
    [InlineData(BaitChoice.Rare, "Rare")]
    [InlineData(BaitChoice.Common, "Common")]
    public void BaitNames(BaitChoice bait, string name) => Assert.Equal(name, SettingsSummary.BaitName(bait));
}
