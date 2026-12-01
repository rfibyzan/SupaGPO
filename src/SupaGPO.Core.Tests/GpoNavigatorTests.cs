using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using SupaGPO.Core.Fishing;
using Xunit;

namespace SupaGPO.Core.Tests;

public class GpoNavigatorTests
{
    private sealed class NavTestSensors : IFishingSensors
    {
        public bool ReelActive => false;
        public int BaitCount => 10;
        public string? PreferredBait => null;
        public string[] Fruits => Array.Empty<string>();
        public string[] SpawnNotices => Array.Empty<string>();
        public bool AutoOpenChests => false;
        public bool AutoStoreFruits => false;
        public string? LastChestRemoved => null;
        public (float X, float Y, float Z)? CameraPosition => null;

        public Vector3? CharacterPositionMock { get; set; } = Vector3.Zero;
        public float? CharacterYawMock { get; set; } = 0f;
        public bool ProximityPromptVisibleMock { get; set; } = false;

        public Vector3? GetCharacterPosition() => CharacterPositionMock;
        public float? GetCharacterYaw() => CharacterYawMock;
        public bool IsProximityPromptVisible(string? expectedActionText = null) => ProximityPromptVisibleMock;
        public bool IsDialogOrShopOpen() => false;
        public bool HasLegendaryFishInInventory() => true;
        public int GetCommonBaitCount() => BaitCount;
    }

    private sealed class SimulatedWorldInput : INavInputBackend
    {
        private readonly NavTestSensors _sensors;
        public float StepSpeed { get; set; } = 2.0f;

        public Vector3 CurrentPosition
        {
            get => _sensors.CharacterPositionMock ?? Vector3.Zero;
            set => _sensors.CharacterPositionMock = value;
        }

        public float CurrentYaw
        {
            get => _sensors.CharacterYawMock ?? 0f;
            set => _sensors.CharacterYawMock = value;
        }

        public SimulatedWorldInput(NavTestSensors sensors, Vector3 startPos, float startYaw = 0f)
        {
            _sensors = sensors;
            CurrentPosition = startPos;
            CurrentYaw = startYaw;
        }

        public void KeyDown(ushort virtualKey)
        {
            if (virtualKey == GpoNavigator.VK_W)
            {
                float stepX = MathF.Sin(CurrentYaw) * StepSpeed;
                float stepZ = MathF.Cos(CurrentYaw) * StepSpeed;
                CurrentPosition += new Vector3(stepX, 0f, stepZ);
            }
        }

        public void KeyUp(ushort virtualKey) { }

        public void MoveMouseRelative(int dx, int dy)
        {
            CurrentYaw = GpoNavigator.NormalizeAngle(CurrentYaw + (dx / 400.0f));
        }

        public void RightMouseDown() { }
        public void RightMouseUp() { }
    }

    [Fact]
    public void TickBasedWalkToAndUpdate_ReachesTargetAndReleasesKeys()
    {
        var sensors = new NavTestSensors();
        var sim = new SimulatedWorldInput(sensors, new Vector3(0, 5, 0), startYaw: 0f);
        var settings = new GpoNavigationSettings { MaxMouseDeltaPx = 5000 };
        var navigator = new GpoNavigator(sensors, sim, settings);

        navigator.WalkTo(0, 12, arriveRadius: 3.0);

        bool arrived = false;
        for (int i = 0; i < 20 && !arrived; i++)
        {
            arrived = navigator.Update(1000 + i * 50);
        }

        Assert.True(arrived);
        Assert.False(navigator.IsWalking);
    }

    [Fact]
    public async Task SupplyCycle_WalksToBait_Sell_Craft_AndReturnsToFishingSpot()
    {
        var sensors = new NavTestSensors();
        var sim = new SimulatedWorldInput(sensors, new Vector3(0, 10, 0), startYaw: 0f);

        var settings = new GpoNavigationSettings
        {
            ArrivalRadius = 3.5f,
            TickIntervalMs = 1,
            MouseSensitivity = 400.0f,
            MaxMouseDeltaPx = 5000
        };

        var navigator = new GpoNavigator(sensors, sim, settings);

        bool boughtBait = false;
        bool soldFish = false;
        bool craftedLegendary = false;

        var runner = new GpoSupplyCycleRunner(
            navigator,
            getPosition: () => sensors.GetCharacterPosition(),
            getYaw: () => sensors.GetCharacterYaw(),
            onBuyCommonBaitInteract: () => { boughtBait = true; return Task.CompletedTask; },
            onSellFishInteract: () => { soldFish = true; return Task.CompletedTask; },
            onCraftLegendaryBaitInteract: () => { craftedLegendary = true; return Task.CompletedTask; });

        Assert.True(runner.SetCurrentLocationAsFishingSpot());
        runner.SetCommonBaitLocation(new Vector3(15, 10, 0));
        runner.SetSellFishLocation(new Vector3(15, 10, 15));
        runner.SetCraftBaitLocation(new Vector3(0, 10, 15));

        bool ok = await runner.RunCycleAsync(
            buyCommonBait: true,
            sellFish: true,
            craftLegendaryBait: true,
            ct: CancellationToken.None);

        Assert.True(ok);
        Assert.True(boughtBait);
        Assert.True(soldFish);
        Assert.True(craftedLegendary);

        float distFromStart = GpoPathPlanner.HorizontalDistance(sim.CurrentPosition, new Vector3(0, 10, 0));
        Assert.True(distFromStart <= settings.ArrivalRadius);
    }

    [Fact]
    public async Task SupplyCycle_SkipsWalking_WhenProximityPromptAlreadyVisibleAtSpot()
    {
        var sensors = new NavTestSensors
        {
            ProximityPromptVisibleMock = true
        };
        var sim = new SimulatedWorldInput(sensors, new Vector3(10, 5, 10));

        var navigator = new GpoNavigator(sensors, sim, new GpoNavigationSettings { TickIntervalMs = 1 });

        bool boughtBait = false;
        var runner = new GpoSupplyCycleRunner(
            navigator,
            getPosition: () => sensors.GetCharacterPosition(),
            getYaw: () => sensors.GetCharacterYaw(),
            onBuyCommonBaitInteract: () => { boughtBait = true; return Task.CompletedTask; });

        runner.SetCurrentLocationAsFishingSpot();
        runner.SetCommonBaitLocation(new Vector3(100, 5, 100));

        bool ok = await runner.RunCycleAsync(buyCommonBait: true, sellFish: false, craftLegendaryBait: false);

        Assert.True(ok);
        Assert.True(boughtBait);
        Assert.Equal(new Vector3(10, 5, 10), sim.CurrentPosition);
    }
}