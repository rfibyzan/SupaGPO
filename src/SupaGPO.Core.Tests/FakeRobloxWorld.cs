using System.Text;
using SupaGPO.Core.Offsets;
using SupaGPO.Core.Roblox;

namespace SupaGPO.Core.Tests;

/// <summary>
/// Byte-addressed fake process memory laid out like a real Roblox client (offsets from the
/// RbxDumper schema used by SupaGPO): name containers, class descriptors, child vectors of
/// 16-byte slots, MSVC std::string (inline ≤15 / heap otherwise), primitives, camera.
/// </summary>
public sealed class FakeRobloxWorld : IRobloxMemory
{
    public const long NameContainer = 104, ChildrenStart = 112, ChildrenEnd = 8, Parent = 96,
        ClassDescriptor = 24, ClassName = 8, StringLength = 16,
        LocalPlayerOff = 280, ModelInstance = 672, Primitive = 376, PrimPosition = 212, PrimRotation = 176, PrimSize = 452, PrimFlags = 446,
        CamRotation = 192, CamPosition = 228, GuiText = 3592, GuiVisible = 1397, PromptAction = 152,
        GuiPosition = 680, GuiSize = 712, AbsPosition = 244, PromptObject = 184, PromptRange = 272;

    private readonly Dictionary<long, byte> _mem = new();
    private long _next = 0x1000_0000;

    public OffsetsSnapshot Offsets { get; } = OffsetsSnapshot.Load($$"""
        {"Instance":{"NameContainer":{{NameContainer}},"Name":0,"ChildrenStart":{{ChildrenStart}},"ChildrenEnd":{{ChildrenEnd}},
          "Parent":{{Parent}},"ClassDescriptor":{{ClassDescriptor}},"ClassName":{{ClassName}} },
         "Misc":{"StringLength":{{StringLength}} },
         "Player":{"LocalPlayer":{{LocalPlayerOff}},"ModelInstance":{{ModelInstance}} },
         "BasePart":{"Primitive":{{Primitive}} },"Primitive":{"Position":{{PrimPosition}},"Rotation":{{PrimRotation}},"Size":{{PrimSize}},"Flags":{{PrimFlags}} },"PrimitiveFlags":{"CanCollide":8},
         "Camera":{"Rotation":{{CamRotation}},"Position":{{CamPosition}} },
         "GuiObject":{"Text":{{GuiText}},"Visible":{{GuiVisible}},"Position":{{GuiPosition}},"Size":{{GuiSize}} },
         "GuiBase2D":{"AbsolutePosition":{{AbsPosition}} },
         "ProximityPrompt":{"ActionText":{{PromptAction}},"ObjectText":{{PromptObject}},"MaxActivationDistance":{{PromptRange}} } }
        """);

    public long Alloc(int size)
    {
        long a = _next;
        _next += (size + 0xFFF) & ~0xFFF;
        for (int i = 0; i < size; i++) _mem[a + i] = 0;
        return a;
    }

    public void WriteBytes(long a, byte[] b) { for (int i = 0; i < b.Length; i++) _mem[a + i] = b[i]; }
    public void WritePtr(long a, long v) => WriteBytes(a, BitConverter.GetBytes(v));
    public void WriteI32(long a, int v) => WriteBytes(a, BitConverter.GetBytes(v));
    public void WriteF32(long a, float v) => WriteBytes(a, BitConverter.GetBytes(v));

    /// <summary>Writes an MSVC std::string at <paramref name="a"/> (32 bytes).</summary>
    public void WriteStdString(long a, string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s);
        if (bytes.Length <= 15) WriteBytes(a, bytes.Concat(new byte[16 - bytes.Length]).ToArray());
        else { long heap = Alloc(bytes.Length + 1); WriteBytes(heap, bytes); WritePtr(a, heap); }
        WriteI32(a + StringLength, bytes.Length);
    }

    private readonly Dictionary<long, List<long>> _children = new();

    public long NewInstance(string name, string className, long parent = 0)
    {
        long inst = Alloc(4096);
        long nameStr = Alloc(32); WriteStdString(nameStr, name); WritePtr(inst + NameContainer, nameStr);
        long desc = Alloc(64); WriteStdString(desc + ClassName, className); WritePtr(inst + ClassDescriptor, desc);
        long container = Alloc(16); WritePtr(inst + ChildrenStart, container);
        _children[inst] = new();
        SyncChildren(inst);
        if (parent != 0) AddChild(parent, inst);
        return inst;
    }

    public void AddChild(long parent, long child)
    {
        _children[parent].Add(child);
        WritePtr(child + Parent, parent);
        SyncChildren(parent);
    }

    public void RemoveChild(long parent, long child) { _children[parent].Remove(child); SyncChildren(parent); }

    private void SyncChildren(long inst)
    {
        var list = _children[inst];
        long begin = Alloc(Math.Max(16, list.Count * 16));
        for (int i = 0; i < list.Count; i++) WritePtr(begin + i * 16, list[i]);
        ReadPointerRaw(inst + ChildrenStart, out long container);
        WritePtr(container, begin);
        WritePtr(container + ChildrenEnd, begin + list.Count * 16);
    }

    public void SetPart(long part, float x, float y, float z, float lookX = 0, float lookZ = -1)
    {
        if (!ReadPointerRaw(part + Primitive, out long prim) || prim == 0) { prim = Alloc(512); WritePtr(part + Primitive, prim); }
        WriteF32(prim + PrimPosition, x); WriteF32(prim + PrimPosition + 4, y); WriteF32(prim + PrimPosition + 8, z);
        WriteRotation(prim + PrimRotation, lookX, lookZ);
    }

    /// <summary>An axis-aligned part: identity rotation, center, size and the CanCollide flag.</summary>
    public void SetBox(long part, System.Numerics.Vector3 center, System.Numerics.Vector3 size, bool canCollide = true)
    {
        SetPart(part, center.X, center.Y, center.Z);
        ReadPointerRaw(part + Primitive, out long prim);
        float[] identity = [1, 0, 0, 0, 1, 0, 0, 0, 1];
        for (int i = 0; i < 9; i++) WriteF32(prim + PrimRotation + i * 4, identity[i]);
        WriteF32(prim + PrimSize, size.X); WriteF32(prim + PrimSize + 4, size.Y); WriteF32(prim + PrimSize + 8, size.Z);
        WriteBytes(prim + PrimFlags, [(byte)(canCollide ? 8 : 0)]);
    }

    public void SetCameraLook(long cam, float lookX, float lookZ) => WriteRotation(cam + CamRotation, lookX, lookZ);

    /// <summary>Row-major 3x3 with -Z column = (lookX, 0, lookZ) normalized.</summary>
    private void WriteRotation(long a, float lookX, float lookZ)
    {
        float len = MathF.Sqrt(lookX * lookX + lookZ * lookZ);
        lookX /= len; lookZ /= len;
        WriteF32(a + 8, -lookX); WriteF32(a + 20, 0); WriteF32(a + 32, -lookZ);
    }

    private bool ReadPointerRaw(long a, out long v)
    {
        var b = new byte[8];
        for (int i = 0; i < 8; i++) { if (!_mem.TryGetValue(a + i, out b[i])) { v = 0; return false; } }
        v = BitConverter.ToInt64(b);
        return true;
    }

    public bool TryReadBytes(long address, int count, out byte[] value)
    {
        value = new byte[count];
        for (int i = 0; i < count; i++)
            if (!_mem.TryGetValue(address + i, out value[i])) { value = Array.Empty<byte>(); return false; }
        return true;
    }

    public bool TryReadPointer(long address, out long value) { value = 0; if (!TryReadBytes(address, 8, out var b)) return false; value = BitConverter.ToInt64(b); return true; }
    public bool TryReadInt32(long address, out int value) { value = 0; if (!TryReadBytes(address, 4, out var b)) return false; value = BitConverter.ToInt32(b); return true; }
    public bool TryReadFloat(long address, out float value) { value = 0; if (!TryReadBytes(address, 4, out var b)) return false; value = BitConverter.ToSingle(b); return true; }
    public bool TryReadByte(long address, out byte value) => _mem.TryGetValue(address, out value);
}
