using System.Text;
using SupaGPO.Core.Offsets;

namespace SupaGPO.Core.Roblox;

/// <summary>Minimal memory surface used by <see cref="RobloxInstances"/>; faked in tests.</summary>
public interface IRobloxMemory
{
    OffsetsSnapshot Offsets { get; }
    bool TryReadPointer(long address, out long value);
    bool TryReadInt32(long address, out int value);
    bool TryReadFloat(long address, out float value);
    bool TryReadByte(long address, out byte value);
    bool TryReadBytes(long address, int count, out byte[] value);
}

/// <summary>
/// Roblox instance tree reader (same layout as SupaZero's proven InstanceReader):
/// name = std::string at [inst+NameContainer]+Name; class = [inst+ClassDescriptor]+ClassName;
/// children = [inst+ChildrenStart] → {begin@0, end@ChildrenEnd}, 16-byte shared_ptr slots.
/// Strings are MSVC std::string (UTF-8): inline when length ≤ 15, else heap pointer at +0.
/// All reads are tolerant: missing offset or bad address → empty / 0.
/// </summary>
public sealed class RobloxInstances(IRobloxMemory memory)
{
    public const int MaxChildren = 5000;
    private const int MaxStringLength = 4096;

    public IRobloxMemory Memory => memory;
    private OffsetsSnapshot Off => memory.Offsets;

    public static bool IsValid(long address) => RobloxMemoryReader.IsValidInstance(address);

    private int LengthOffset =>
        Off.TryResolve("Misc.StringLength", out long o) && o is > 0 and <= 0x100 ? (int)o : 0x10;

    public string ReadStdString(long address)
    {
        if (!IsValid(address)) return string.Empty;
        if (!memory.TryReadInt32(address + LengthOffset, out int len) || len <= 0 || len > MaxStringLength)
            return string.Empty;
        long data = address;
        if (len > 15 && !memory.TryReadPointer(address, out data)) return string.Empty;
        if (!memory.TryReadBytes(data, len, out var raw)) return string.Empty;
        string s = Encoding.UTF8.GetString(raw);
        foreach (char c in s) if (c < 0x20 && c is not ('\t' or '\n' or '\r')) return string.Empty;
        return s;
    }

    public string GetName(long inst)
    {
        if (!IsValid(inst)) return string.Empty;
        if (!Off.TryResolve("Instance.NameContainer", out long containerOff)
            || !memory.TryReadPointer(inst + containerOff, out long container)) return string.Empty;
        long nameOff = Off.TryResolve("Instance.Name", out long n) ? n : 0;
        return ReadStdString(container + nameOff);
    }

    public string GetClassName(long inst)
    {
        if (!IsValid(inst)) return string.Empty;
        if (!Off.TryResolve("Instance.ClassDescriptor", out long descOff)
            || !memory.TryReadPointer(inst + descOff, out long desc)) return string.Empty;
        long nameOff = Off.TryResolve("Instance.ClassName", out long n) ? n : 8;
        string s = ReadStdString(desc + nameOff);
        if (s.Length != 0) return s;
        return memory.TryReadPointer(desc + nameOff, out long p) ? ReadStdString(p) : string.Empty;
    }

    public long GetParent(long inst) =>
        IsValid(inst) && Off.TryResolve("Instance.Parent", out long off) && memory.TryReadPointer(inst + off, out long p) ? p : 0;

    public List<long> GetChildren(long inst, int max = MaxChildren)
    {
        var result = new List<long>();
        if (!IsValid(inst)) return result;
        if (!Off.TryResolve("Instance.ChildrenStart", out long startOff)
            || !Off.TryResolve("Instance.ChildrenEnd", out long endOff)) return result;
        if (!memory.TryReadPointer(inst + startOff, out long container)
            || !memory.TryReadPointer(container, out long begin)
            || !memory.TryReadPointer(container + endOff, out long end)) return result;
        long span = end - begin;
        if (span <= 0 || span > 0x100000 || span % 0x10 != 0) return result;
        long count = Math.Min(span / 0x10, max);
        for (long i = 0; i < count; i++)
        {
            if (!memory.TryReadPointer(begin + i * 0x10, out long child)) break;
            if (IsValid(child)) result.Add(child);
        }
        return result;
    }

    public long FindChild(long parent, string name)
    {
        foreach (long c in GetChildren(parent))
            if (GetName(c).Equals(name, StringComparison.OrdinalIgnoreCase)) return c;
        return 0;
    }

    public long FindChildOfClass(long parent, string className)
    {
        foreach (long c in GetChildren(parent))
            if (GetClassName(c).Equals(className, StringComparison.OrdinalIgnoreCase)) return c;
        return 0;
    }

    /// <summary>Breadth-first search below <paramref name="root"/> for the first instance matching <paramref name="match"/>.</summary>
    public long FindDescendant(long root, Func<long, bool> match, int maxNodes = 20000)
    {
        if (!IsValid(root)) return 0;
        var queue = new Queue<long>();
        var seen = new HashSet<long> { root };
        queue.Enqueue(root);
        int visited = 0;
        while (queue.Count > 0 && visited++ < maxNodes)
        {
            foreach (long c in GetChildren(queue.Dequeue()))
            {
                if (!seen.Add(c)) continue;
                if (match(c)) return c;
                queue.Enqueue(c);
            }
        }
        return 0;
    }

    public long FindDescendantNamed(long root, string name, int maxNodes = 20000) =>
        FindDescendant(root, c => GetName(c).Equals(name, StringComparison.OrdinalIgnoreCase), maxNodes);

    /// <summary>Resolves a dotted child path ("Main.Fishing.Bait") below <paramref name="root"/>.</summary>
    public long ResolvePath(long root, string path)
    {
        long cur = root;
        foreach (var seg in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            cur = FindChild(cur, seg);
            if (cur == 0) return 0;
        }
        return cur;
    }

    // ===== BasePart / Camera / Gui =====

    private static bool Sane(float v) => float.IsFinite(v) && MathF.Abs(v) < 1e6f;

    private bool TryReadVec3(long address, out (float X, float Y, float Z) v)
    {
        v = default;
        if (!memory.TryReadFloat(address, out float x) || !memory.TryReadFloat(address + 4, out float y)
            || !memory.TryReadFloat(address + 8, out float z) || !Sane(x) || !Sane(y) || !Sane(z)) return false;
        v = (x, y, z);
        return true;
    }

    private long Primitive(long part) =>
        Off.TryResolve("BasePart.Primitive", out long po) && memory.TryReadPointer(part + po, out long prim) && IsValid(prim) ? prim : 0;

    public bool TryGetPartPosition(long part, out (float X, float Y, float Z) pos)
    {
        pos = default;
        long prim = Primitive(part);
        return prim != 0 && Off.TryResolve("Primitive.Position", out long pp) && TryReadVec3(prim + pp, out pos);
    }

    /// <summary>LookVector (-Z column of the row-major 3x3 rotation) at <paramref name="rotation"/>.</summary>
    private bool TryReadLook(long rotation, out (float X, float Y, float Z) look)
    {
        look = default;
        if (!memory.TryReadFloat(rotation + 8, out float r02) || !memory.TryReadFloat(rotation + 20, out float r12)
            || !memory.TryReadFloat(rotation + 32, out float r22)) return false;
        if (!Sane(r02) || !Sane(r12) || !Sane(r22) || MathF.Abs(r02 * r02 + r12 * r12 + r22 * r22 - 1) > 0.05f) return false;
        look = (-r02, -r12, -r22);
        return true;
    }

    public bool TryGetPartLook(long part, out (float X, float Y, float Z) look)
    {
        look = default;
        long prim = Primitive(part);
        return prim != 0 && Off.TryResolve("Primitive.Rotation", out long ro) && TryReadLook(prim + ro, out look);
    }

    public bool TryGetCameraLook(long camera, out (float X, float Y, float Z) look)
    {
        look = default;
        return IsValid(camera) && Off.TryResolve("Camera.Rotation", out long ro) && TryReadLook(camera + ro, out look);
    }

    public bool TryGetCameraPosition(long camera, out (float X, float Y, float Z) pos)
    {
        pos = default;
        return IsValid(camera) && Off.TryResolve("Camera.Position", out long po) && TryReadVec3(camera + po, out pos);
    }

    public string GetGuiText(long gui) =>
        IsValid(gui) && Off.TryResolve("GuiObject.Text", out long to) ? ReadStdString(gui + to) : string.Empty;

    public bool? GetGuiVisible(long gui) =>
        IsValid(gui) && Off.TryResolve("GuiObject.Visible", out long vo) && memory.TryReadByte(gui + vo, out byte b) ? b != 0 : null;

    /// <summary>
    /// GUI rectangle in Roblox GUI space (AbsolutePosition/AbsoluteSize, Vector2 floats).
    /// Some dumps report AbsoluteSize as 0; Roblox stores it right after AbsolutePosition, so +8 is used then (inference).
    /// </summary>
    public bool TryGetGuiRect(long gui, out (float X, float Y, float W, float H) rect)
    {
        rect = default;
        if (!IsValid(gui) || !Off.TryResolve("GuiBase2D.AbsolutePosition", out long po)) return false;
        long so = Off.TryResolve("GuiBase2D.AbsoluteSize", out long s) && s > 0 ? s : po + 8;
        if (!memory.TryReadFloat(gui + po, out float x) || !memory.TryReadFloat(gui + po + 4, out float y)
            || !memory.TryReadFloat(gui + so, out float w) || !memory.TryReadFloat(gui + so + 4, out float h)) return false;
        if (!Sane(x) || !Sane(y) || !Sane(w) || !Sane(h) || w <= 0 || h <= 0) return false;
        rect = (x, y, w, h);
        return true;
    }

    /// <summary>
    /// True when the GUI object and every GuiObject ancestor are Visible and the owning ScreenGui is Enabled.
    /// Null when visibility cannot be read.
    /// </summary>
    public bool? IsGuiShown(long gui, int maxDepth = 64)
    {
        long cur = gui;
        for (int depth = 0; depth < maxDepth && IsValid(cur); depth++)
        {
            string cls = GetClassName(cur);
            if (cls is "PlayerGui" or "CoreGui" or "StarterGui") return true;
            if (cls is "ScreenGui")
            {
                if (!Off.TryResolve("GuiObject.ScreenGui_Enabled", out long eo)) return true;
                return memory.TryReadByte(cur + eo, out byte en) ? en != 0 : null;
            }
            if (cls is not "Folder" and not "UIListLayout" and not "UIGridLayout")
            {
                bool? v = GetGuiVisible(cur);
                if (v is null) return null;
                if (v == false) return false;
            }
            cur = GetParent(cur);
        }
        return null;
    }

    public string GetPromptActionText(long prompt) =>
        IsValid(prompt) && Off.TryResolve("ProximityPrompt.ActionText", out long o) ? ReadStdString(prompt + o) : string.Empty;

    public string GetPromptObjectText(long prompt) =>
        IsValid(prompt) && Off.TryResolve("ProximityPrompt.ObjectText", out long o) ? ReadStdString(prompt + o) : string.Empty;
}
