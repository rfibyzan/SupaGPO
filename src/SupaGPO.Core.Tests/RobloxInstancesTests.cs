using SupaGPO.Core.Roblox;
using Xunit;

namespace SupaGPO.Core.Tests;

public class RobloxInstancesTests
{
    private sealed class World
    {
        public readonly FakeRobloxWorld Mem = new();
        public readonly long DataModel, Workspace, Players, LocalPlayer, Character, Hrp, Camera;

        public World()
        {
            DataModel = Mem.NewInstance("Game", "DataModel");
            Workspace = Mem.NewInstance("Workspace", "Workspace", DataModel);
            Players = Mem.NewInstance("Players", "Players", DataModel);
            LocalPlayer = Mem.NewInstance("SomePlayerName", "Player", Players);
            Mem.WritePtr(Players + FakeRobloxWorld.LocalPlayerOff, LocalPlayer);
            Character = Mem.NewInstance("SomePlayerName", "Model", Workspace);
            Mem.NewInstance("Humanoid", "Humanoid", Character);
            Hrp = Mem.NewInstance("HumanoidRootPart", "Part", Character);
            Mem.SetPart(Hrp, 66.99f, 4.21f, -1396.23f, lookX: 1, lookZ: 0);
            Mem.WritePtr(LocalPlayer + FakeRobloxWorld.ModelInstance, Character);
            Camera = Mem.NewInstance("Camera", "Camera", Workspace);
            Mem.SetCameraLook(Camera, 0, -1);
        }

        public GpoCharacterReader CharacterReader(Func<bool>? attached = null) =>
            new(new RobloxInstances(Mem), attached ?? (() => true), () => DataModel, () => Camera);
    }

    [Fact]
    public void NamesClassesAndChildren_FollowRobloxLayout()
    {
        var w = new World();
        var inst = new RobloxInstances(w.Mem);
        Assert.Equal("Players", inst.GetName(w.Players));
        Assert.Equal("Players", inst.GetClassName(w.Players));
        Assert.Equal(2, inst.GetChildren(w.Character).Count); // Humanoid + HumanoidRootPart
        Assert.Equal(w.Hrp, inst.FindChild(w.Character, "humanoidrootpart"));
        Assert.Equal(w.Players, inst.FindChildOfClass(w.DataModel, "Players"));
        Assert.Equal(w.DataModel, inst.GetParent(w.Players));
    }

    [Fact]
    public void LongNames_AreReadFromHeapBuffer()
    {
        var w = new World();
        long gui = w.Mem.NewInstance("Common Fish Bait Counter", "TextLabel", w.Workspace);
        var inst = new RobloxInstances(w.Mem);
        Assert.Equal("Common Fish Bait Counter", inst.GetName(gui));
        Assert.Equal(gui, inst.FindDescendantNamed(w.DataModel, "Common Fish Bait Counter"));
    }

    [Fact]
    public void GuiTextVisibleAndPrompt_AreRead()
    {
        var w = new World();
        long label = w.Mem.NewInstance("Amount", "TextLabel", w.Workspace);
        w.Mem.WriteStdString(label + FakeRobloxWorld.GuiText, "x12");
        w.Mem.WriteBytes(label + FakeRobloxWorld.GuiVisible, [1]);
        long prompt = w.Mem.NewInstance("ProximityPrompt", "ProximityPrompt", w.Workspace);
        w.Mem.WriteStdString(prompt + FakeRobloxWorld.PromptAction, "Interact");
        var inst = new RobloxInstances(w.Mem);
        Assert.Equal("x12", inst.GetGuiText(label));
        Assert.True(inst.GetGuiVisible(label));
        Assert.Equal("Interact", inst.GetPromptActionText(prompt));
    }

    [Fact]
    public void CharacterReader_ResolvesPositionAndLooks()
    {
        var w = new World();
        var reader = w.CharacterReader();
        reader.Refresh();
        Assert.True(reader.HasData);
        var p = reader.Position!.Value;
        Assert.Equal(66.99, p.X, 2);
        Assert.Equal(-1396.23, p.Z, 2);
        Assert.Equal(1.0, reader.CharacterLook!.Value.X, 3);
        Assert.Equal(-1.0, reader.CameraLook!.Value.Z, 3);
    }

    [Fact]
    public void CharacterReader_FollowsRespawnAndHandlesMissingCharacter()
    {
        var w = new World();
        var reader = w.CharacterReader();
        reader.Refresh();
        Assert.True(reader.HasData);

        w.Mem.WritePtr(w.LocalPlayer + FakeRobloxWorld.ModelInstance, 0); // dead / respawning
        reader.Refresh();
        Assert.False(reader.HasData);

        long newChar = w.Mem.NewInstance("SomePlayerName", "Model", w.Workspace);
        long newHrp = w.Mem.NewInstance("HumanoidRootPart", "Part", newChar);
        w.Mem.SetPart(newHrp, 10, 5, 20);
        w.Mem.WritePtr(w.LocalPlayer + FakeRobloxWorld.ModelInstance, newChar);
        reader.Refresh();
        Assert.Equal(10, reader.Position!.Value.X, 3);
        Assert.Equal(newChar, reader.Character);
    }

    [Fact]
    public void CharacterReader_DetachedClearsState()
    {
        var w = new World();
        bool attached = true;
        var reader = w.CharacterReader(() => attached);
        reader.Refresh();
        attached = false;
        reader.Refresh();
        Assert.False(reader.HasData);
        Assert.Null(reader.CameraLook);
    }
}
