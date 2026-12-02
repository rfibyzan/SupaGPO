using System.Globalization;
using SupaGPO.Core.Input;
using SupaGPO.Core.Roblox;
using SupaGPO.Core.Visual;

namespace SupaGPO.Core.Fishing;

/// <summary>A GUI rectangle in Roblox client pixels (AbsolutePosition / AbsoluteSize).</summary>
public readonly record struct GuiRect(float X, float Y, float W, float H)
{
    public float CenterX => X + 0.5f * W;
    public float CenterY => Y + 0.5f * H;
    public bool Contains(float x, float y) => x >= X && X + W > x && y >= Y && Y + H > y;
}

/// <summary>The bait the original would fish with, read from the fishing bait GUI.</summary>
public sealed record FishingBaitChoice(string Name, GuiRect? Button, int Count, bool Selected);

/// <summary>Which bait the macro fishes with. Auto is the original order: Legendary while any is left, then Common.</summary>
public enum BaitChoice { Auto, Legendary, Rare, Common }

/// <summary>
/// Outcome of reading the bait GUI; <see cref="Error"/> is the original's wait message.
/// <see cref="Missing"/> names the chosen bait when none of it is left (null in Auto mode).
/// </summary>
public sealed record FishingBaitRead(FishingBaitChoice? Choice, string? Error, string? Missing = null)
{
    public bool NoBait => Choice is null && Error is null;
}

/// <summary>
/// Reads GPO's fishing bait GUI from memory exactly like the original:
/// PlayerGui/FishingBaitGui/Main/List, entry per bait with Item / ItemCount / backGroundSelect.
/// Legendary Fish Bait is preferred while any is left, then Common Fish Bait.
/// </summary>
public sealed class FishingBaitGui(RobloxInstances inst, Func<long> localPlayer)
{
    public const string Legendary = "Legendary Fish Bait";
    public const string Rare = "Rare Fish Bait";
    public const string Common = "Common Fish Bait";
    private const string Title = "Fishing Baits";
    private const string NoEntryHint = "Craft more bait types";

    private long Path(params string[] names)
    {
        long cur = localPlayer();
        foreach (string n in names)
        {
            if (cur == 0) return 0;
            cur = inst.FindChild(cur, n);
        }
        return cur;
    }

    /// <summary>0x14050CE10: count of one bait, or null when it cannot be read.</summary>
    public int? CountOf(string bait)
    {
        long main = Path("PlayerGui", "FishingBaitGui", "Main");
        if (main == 0) return null;
        long title = inst.FindChild(main, "Title");
        if (title == 0 || inst.GetGuiText(title) != Title) return null;
        long list = inst.FindChild(main, "List");
        if (list == 0) return null;
        long entry = inst.FindChild(list, bait);
        if (entry == 0)
        {
            // No entry for this bait: the list shows the "Craft more bait types" hint → zero.
            long hint = inst.FindChild(list, "hint");
            string hintText = hint == 0 ? "" : inst.GetGuiText(hint);
            return hintText.Contains(NoEntryHint, StringComparison.Ordinal) ? 0 : null;
        }
        long item = inst.FindChild(entry, "Item");
        if ((item == 0 ? "" : inst.GetGuiText(item)) != bait) return null;
        long count = inst.FindChild(entry, "ItemCount");
        return ParseBaitCount(count == 0 ? "" : inst.GetGuiText(count));
    }

    /// <summary>0x14050BC80: "x12", "X 1,234", "7" → number; negative or unparsable → null.</summary>
    public static int? ParseBaitCount(string? text)
    {
        string t = (text ?? "").Trim();
        if (t.Length > 0 && (t[0] | 0x20) == 'x') t = t[1..].Trim();
        t = t.Replace(",", "");
        return int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0 ? n : null;
    }

    /// <summary>0x14051D300.</summary>
    public static string? Preferred(int legendary, int common) =>
        legendary > 0 ? Legendary : common > 0 ? Common : null;

    /// <summary>GUI entry name of a fixed bait choice; null for Auto.</summary>
    public static string? NameOf(BaitChoice choice) => choice switch
    {
        BaitChoice.Legendary => Legendary,
        BaitChoice.Rare => Rare,
        BaitChoice.Common => Common,
        _ => null,
    };

    /// <summary>0x14050D0B0 (Auto). A fixed choice reads only that bait and never falls back to another.</summary>
    public FishingBaitRead Read(BaitChoice choice = BaitChoice.Auto)
    {
        long gui = Path("PlayerGui", "FishingBaitGui");
        long main = gui == 0 ? 0 : inst.FindChild(gui, "Main");
        long list = main == 0 ? 0 : inst.FindChild(main, "List");
        if (list == 0 || inst.GetScreenGuiEnabled(gui) == false || inst.GetGuiVisible(main) != true || inst.GetGuiVisible(list) != true)
            return new(null, "Waiting for fishing bait selector");

        string name;
        int count;
        if (NameOf(choice) is string fixedName)
        {
            if (CountOf(fixedName) is not int n) return new(null, $"Waiting for {fixedName.ToLowerInvariant()} count");
            if (n == 0) return new(null, null, fixedName);
            (name, count) = (fixedName, n);
        }
        else
        {
            if (CountOf(Legendary) is not int legendary) return new(null, "Waiting for legendary bait count");
            if (CountOf(Common) is not int common) return new(null, "Waiting for common bait count");
            if (Preferred(legendary, common) is not string preferred) return new(null, null);
            (name, count) = (preferred, preferred == Legendary ? legendary : common);
        }

        long entry = inst.FindChild(list, name);
        if (entry == 0 || inst.GetGuiVisible(entry) != true) return new(null, $"{name} is not visible");
        long select = inst.FindChild(entry, "backGroundSelect");
        bool selected = select != 0 && inst.GetGuiVisible(select) == true;
        return new(new FishingBaitChoice(name, VisibleRect(entry, list), count, selected), null);
    }

    /// <summary>0x1405104D0: the entry's rect when its center lies inside the (scrolling) list.</summary>
    private GuiRect? VisibleRect(long entry, long list)
    {
        if (AbsRect(entry) is not GuiRect r || AbsRect(list) is not GuiRect l) return null;
        return l.Contains(r.CenterX, r.CenterY) ? r : null;
    }

    /// <summary>0x1405120B0: AbsolutePosition/AbsoluteSize with the original sanity limits (size 2..8000).</summary>
    public GuiRect? AbsRect(long gui)
    {
        if (gui == 0 || inst.GetGuiVisible(gui) != true || !inst.TryGetGuiRect(gui, out var r)) return null;
        if (r.W < 2 || r.H < 2 || r.W > 8000 || r.H > 8000) return null;
        return new GuiRect(r.X, r.Y, r.W, r.H);
    }
}

/// <summary>
/// Port of the original pre-cast bait step (0x14051D320). Casting is allowed once the preferred bait
/// is selected. Otherwise its button is clicked after its rect has been stable for 250 ms, at most
/// once every 600 ms. Returns the status text the original shows.
/// </summary>
public sealed class FishingBaitSelector(Func<FishingBaitRead?> read, GuiClicker clicker)
{
    public const int StableMs = 250;
    public const int ClickCooldownMs = 600;

    private GuiRect? _lastRect;
    private string? _lastName;
    private long _stableSince, _nextClickAt;

    public string Status { get; private set; } = "";

    /// <summary>True when the cast may go ahead.</summary>
    public bool Ready(long now, PixelRect client)
    {
        var r = read();
        if (r is null) { Status = "Fishing · waiting for bait count"; return false; }
        if (r.Error is not null) { Status = $"Fishing · {char.ToLowerInvariant(r.Error[0])}{r.Error[1..]}"; return false; }
        if (r.Choice is not { } c)
        {
            _lastRect = null;
            Status = r.Missing is string missing
                ? $"Fishing · no {missing} left"
                : "Fishing · no Legendary or Common bait available";
            return false;
        }
        if (c.Selected)
        {
            _lastRect = null;
            Status = $"Fishing · {c.Name} selected";
            return true;
        }
        Status = $"Fishing · selecting {c.Name}";
        if (now < _nextClickAt) return false;
        if (c.Button is not GuiRect rect)
        {
            _lastRect = null;
            Status = $"Fishing · {c.Name} needs to be visible";
            return false;
        }
        if (_lastRect is not GuiRect prev || _lastName != c.Name || !Near(prev, rect))
        {
            _lastRect = rect;
            _lastName = c.Name;
            _stableSince = now;
            return false;
        }
        if (now - _stableSince < StableMs) return false;
        clicker.Click(client, rect);
        _lastRect = null;
        _nextClickAt = now + ClickCooldownMs;
        return false;
    }

    private static bool Near(GuiRect a, GuiRect b) =>
        Math.Abs(a.X - b.X) <= 1 && Math.Abs(a.Y - b.Y) <= 1 && Math.Abs(a.W - b.W) <= 1 && Math.Abs(a.H - b.H) <= 1;
}

/// <summary>
/// The original GUI click (0x14052F720 / 0x14052FD80 / 0x14052FE20): release the button, move the
/// cursor to the rect center (AbsolutePosition maps straight to client pixels), nudge it +1/−1 px
/// so Roblox registers the hover, then press for 95 ms.
/// </summary>
public sealed class GuiClicker(IInput input, Action<int>? sleep = null)
{
    private readonly Action<int> _sleep = sleep ?? Thread.Sleep;

    public bool Click(PixelRect client, GuiRect rect)
    {
        input.LeftUp();
        if (!Hover(client, rect)) return false;
        input.LeftDown();
        _sleep(95);
        input.LeftUp();
        return true;
    }

    /// <summary>
    /// Put the cursor on the rect centre so Roblox registers the hover: SetCursorPos alone is not seen
    /// until a real mouse move, so nudge +1/−1 px and wait (same as the original click).
    /// </summary>
    public bool Hover(PixelRect client, GuiRect rect)
    {
        float cx = rect.CenterX, cy = rect.CenterY;
        if (!float.IsFinite(cx + cy) || cx < 0 || cy < 0 || cx >= client.W || cy >= client.H) return false;
        input.MoveCursor(client.X + (int)cx, client.Y + (int)cy);
        input.MoveRelative(1, 0);
        _sleep(12);
        input.MoveRelative(-1, 0);
        _sleep(20);
        return true;
    }

    /// <summary>
    /// Types into a Roblox TextBox. The bait shop's box clears itself when it gains focus, so clicking it and
    /// typing is enough there. Sen's craft amount box keeps its text (live 2026-12-03: "1" + "4" became "14"),
    /// so <paramref name="selectAll"/> presses Ctrl+A first, as the original 0x14052FB00 does, and the digits
    /// replace the selection (not Backspace: outside a focused box it drops the held tool). A box that still has
    /// focus does not clear again, so a retry first clicks <paramref name="blurAt"/>, an inert spot of the same
    /// window, to drop the focus. Digits are typed 25 ms apart.
    /// </summary>
    public bool TypeInto(PixelRect client, GuiRect box, string text, GuiRect? blurAt = null, bool selectAll = false)
    {
        if (blurAt is GuiRect blur)
        {
            Click(client, blur);
            _sleep(150);
        }
        if (!Click(client, box)) return false;
        _sleep(150);
        if (selectAll)
        {
            input.KeyDown(0x11);            // VK_CONTROL
            _sleep(25);
            input.TapKey(0x41);             // A
            _sleep(25);
            input.KeyUp(0x11);
            _sleep(50);
        }
        foreach (char ch in text)
        {
            input.TapKey((ushort)ch);
            _sleep(25);
        }
        return true;
    }

    /// <summary>
    /// Mouse wheel over a GUI element (e.g. a ScrollingFrame). Without the hover first, Roblox treats the
    /// wheel as camera zoom. Does nothing when the rect is off screen.
    /// </summary>
    public bool Scroll(PixelRect client, GuiRect rect, int delta)
    {
        if (!Hover(client, rect)) return false;
        _sleep(30);
        input.Wheel(delta);
        _sleep(30);
        return true;
    }
}
