using System.Numerics;
using SupaGPO.Core.Navigation;
using SupaGPO.Core.Roblox;

namespace SupaGPO.Core.Tests;

public class WorldGeometryReaderTests
{
    private readonly FakeRobloxWorld _w = new();
    private readonly long _workspace;

    public WorldGeometryReaderTests() => _workspace = _w.NewInstance("Workspace", "Workspace");

    private long Folder(string name, long parent) => _w.NewInstance(name, "Folder", parent);

    private long Part(string name, long parent, Vector3 center, Vector3 size, bool collide = true, string cls = "Part")
    {
        long p = _w.NewInstance(name, cls, parent);
        _w.SetBox(p, center, size, collide);
        return p;
    }

    private IReadOnlyList<WorldBox> Read(string? exclude = null) =>
        new WorldGeometryReader(new RobloxInstances(_w), () => _workspace).Read(new(-50, -50), new(50, 50), exclude);

    [Fact]
    public void Read_KeepsCollidableParts_InTheBox()
    {
        long island = Folder("A", Folder("Islands", _workspace));
        Part("Floor", island, new(0, -0.5f, 0), new(40, 1, 40));
        Part("Glass", island, new(5, 2, 5), new(2, 4, 2), collide: false);
        Part("FarAway", island, new(500, 0, 500), new(4, 4, 4));

        var boxes = Read();

        var floor = Assert.Single(boxes);
        Assert.Equal("Islands/A/Floor", floor.Path);
        Assert.Equal(new Vector3(0, -0.5f, 0), floor.Center);
        Assert.Equal(new Vector3(20, 0.5f, 20), floor.HalfSize);
        Assert.Equal([1f, 0, 0, 0, 1, 0, 0, 0, 1], floor.Rotation);
    }

    [Fact]
    public void Read_SkipsCharactersAndCamera()
    {
        Part("Torso", _w.NewInstance("Bob", "Model", Folder("PlayerCharacters", _workspace)), new(0, 3, 0), new(2, 2, 1));
        Part("Lens", _w.NewInstance("Camera", "Camera", _workspace), new(0, 3, 0), new(1, 1, 1));
        Part("Rock", Folder("Env", _workspace), new(3, 1, 3), new(2, 2, 2), cls: "MeshPart");

        Assert.Equal(["Env/Rock"], Read().Select(b => b.Path));
    }

    [Fact]
    public void Read_ExcludesTheTargetModel()
    {
        long npcs = Folder("NPCs", _workspace);
        Part("UpperTorso", _w.NewInstance("Blacksmith Sen", "Model", npcs), new(0, 3, 0), new(2, 2, 1), cls: "MeshPart");
        Part("UpperTorso", _w.NewInstance("Romi", "Model", npcs), new(5, 3, 0), new(2, 2, 1), cls: "MeshPart");

        Assert.Equal(["NPCs/Romi/UpperTorso"], Read(SenLocator.ModelPath).Select(b => b.Path));
    }

    [Fact]
    public void Read_IgnoresNonPartClasses()
    {
        long model = _w.NewInstance("House", "Model", _workspace);
        _w.NewInstance("Attach", "Attachment", model);
        Folder("Empty", model);

        Assert.Empty(Read());
    }

    [Fact]
    public void SenLocator_FindsSen_OrNull()
    {
        var locator = new SenLocator(new RobloxInstances(_w), () => _workspace);
        Assert.Null(locator.Find());

        long sen = _w.NewInstance("Blacksmith Sen", "Model", Folder("NPCs", _workspace));
        long hrp = _w.NewInstance("HumanoidRootPart", "Part", sen);
        _w.SetPart(hrp, 93.7f, 11.2f, -1284.7f);

        Assert.Equal(new Vector3(93.7f, 11.2f, -1284.7f), locator.Find());
    }
}
