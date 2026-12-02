using SupaGPO.Core.Roblox;

namespace SupaGPO.Core.Fishing;

/// <summary>
/// Reads the text of one Roblox TextBox. TextBox.Text does not sit at the TextLabel offset: like the original,
/// scan std::strings from GuiObject.Text − 0x400 to + 0x1000 (8-byte steps) for the value just typed and
/// remember the hits for later reads. The hits are forgotten when the box changes.
/// </summary>
public sealed class TextBoxText(RobloxInstances inst)
{
    private long _box;
    private readonly List<long> _offsets = new();

    private void Use(long box)
    {
        if (box == _box) return;
        _box = box;
        _offsets.Clear();
    }

    public string Read(long box)
    {
        Use(box);
        if (box == 0 || !inst.Memory.Offsets.TryResolve("GuiObject.Text", out long baseOff)) return "";
        foreach (long off in _offsets)
        {
            string s = inst.ReadStdString(box + off);
            if (s.Length > 0) return s;
        }
        return inst.ReadStdString(box + baseOff);
    }

    public bool Is(long box, string expected)
    {
        Use(box);
        if (box == 0 || !inst.Memory.Offsets.TryResolve("GuiObject.Text", out long baseOff)) return false;
        if (_offsets.Any(o => inst.ReadStdString(box + o) == expected)) return true;
        _offsets.Clear();
        for (long o = Math.Max(0, baseOff - 0x400); o <= baseOff + 0x1000; o += 8)
            if (inst.ReadStdString(box + o) == expected) _offsets.Add(o);
        return _offsets.Count > 0;
    }
}
