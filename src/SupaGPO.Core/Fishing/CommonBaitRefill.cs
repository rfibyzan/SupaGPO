using System.Globalization;
using System.Text.RegularExpressions;
using SupaGPO.Core.Input;
using SupaGPO.Core.Roblox;
using SupaGPO.Core.Visual;

namespace SupaGPO.Core.Fishing;

/// <summary>NPC dialogue (PlayerGui/NPCCHAT/Frame) with its option buttons.</summary>
public sealed record NpcChat(string Text, GuiRect? Go, GuiRect? Stop, GuiRect? EndChat);

/// <summary>Quantity prompt (a PlayerGui child with Frame/count TextBox/buy/cancel).</summary>
public sealed record QuantityPrompt(string Text, GuiRect? Count, GuiRect? Buy, GuiRect? Cancel, string CountText);

/// <summary>Memory reads used by the Common bait purchase (original 0x14050B9E0, 0x14050B190, 0x14050B340, 0x14050B6E0).</summary>
public interface IBaitShopGui
{
    int? CommonCount();
    int? LegendaryCount();
    bool HasBaitPrompt();
    NpcChat? Chat();
    QuantityPrompt? Quantity();
    /// <summary>Original 0x14050AC20/0x14050ADF0: confirms the count TextBox now holds <paramref name="expected"/>.</summary>
    bool CountTextIs(string expected);
    /// <summary>Peli shown in the HUD (PlayerGui/HUD/Main/Peli/TextLabel ": 12,663"); null when unreadable.</summary>
    int? Peli() => null;
}

public sealed class BaitShopGui(RobloxInstances inst, Func<long> localPlayer, FishingBaitGui bait) : IBaitShopGui
{
    private long _textBox;
    private readonly List<long> _textBoxOffsets = new();

    private long PlayerGui() => localPlayer() is long lp && lp != 0 ? inst.FindChild(lp, "PlayerGui") : 0;
    private long Child(long parent, string name) => parent == 0 ? 0 : inst.FindChild(parent, name);
    private string Text(long gui) => gui == 0 ? "" : inst.GetGuiText(gui);
    private bool Shown(long gui) => gui != 0 && inst.GetGuiVisible(gui) == true;

    public int? CommonCount() => bait.CountOf(FishingBaitGui.Common);

    public int? Peli() => ParsePeli(Text(Child(Child(Child(Child(PlayerGui(), "HUD"), "Main"), "Peli"), "TextLabel")));

    /// <summary>": 12,663" → 12663; anything without digits → null.</summary>
    public static int? ParsePeli(string? text)
    {
        string digits = new((text ?? "").Where(char.IsDigit).ToArray());
        return digits.Length is > 0 and <= 10 && long.TryParse(digits, out long v) && v <= int.MaxValue ? (int)v : null;
    }
    public int? LegendaryCount() => bait.CountOf(FishingBaitGui.Legendary);

    /// <summary>Visible prompt: ObjectText "Common Fish Bait", ActionText "45 Peli", key "E".</summary>
    public bool HasBaitPrompt()
    {
        long prompts = Child(PlayerGui(), "ProximityPrompts");
        foreach (long p in prompts == 0 ? [] : inst.GetChildren(prompts))
        {
            long frame = Child(p, "PromptFrame");
            if (!Shown(frame)) continue;
            if (Text(Child(frame, "ObjectText")) != "Common Fish Bait") continue;
            if (Text(Child(frame, "ActionText")) != "45 Peli") continue;
            if (Text(Child(Child(Child(frame, "InputFrame"), "Frame"), "ButtonText")) == "E") return true;
        }
        return false;
    }

    public NpcChat? Chat()
    {
        long frame = Child(Child(PlayerGui(), "NPCCHAT"), "Frame");
        if (!Shown(frame)) return null;
        return new NpcChat(Dialogue(frame), bait.AbsRect(Child(frame, "go")), bait.AbsRect(Child(frame, "stop")),
            bait.AbsRect(Child(frame, "endChat")));
    }

    public QuantityPrompt? Quantity()
    {
        long gui = PlayerGui();
        foreach (long screen in gui == 0 ? [] : inst.GetChildren(gui))
        {
            long frame = Child(screen, "Frame");
            if (!Shown(frame)) continue;
            long count = Child(frame, "count"), buy = Child(frame, "buy"), cancel = Child(frame, "cancel");
            if (count == 0 || buy == 0 || cancel == 0 || inst.GetClassName(count) != "TextBox") continue;
            if (count != _textBox) { _textBox = count; _textBoxOffsets.Clear(); }
            return new QuantityPrompt(Dialogue(frame), bait.AbsRect(count), bait.AbsRect(buy), bait.AbsRect(cancel),
                ReadTextBox(count));
        }
        return null;
    }

    /// <summary>Dialogue text: the texts under Frame/ImageLabel/desc, joined.</summary>
    /// <summary>
    /// Dialogue text under Frame/ImageLabel/desc. GPO renders it as one TextLabel per word group
    /// (desc/Line001/Container/Group001 "Would you like to purchase ", Group013 "Common Fish", …), so every
    /// text label below desc is collected and read in screen order: lines top to bottom, groups left to right.
    /// </summary>
    private string Dialogue(long frame)
    {
        long desc = Child(Child(frame, "ImageLabel"), "desc");
        if (desc == 0) return "";
        var labels = new List<(float Y, float X, string Text)>();
        var stack = new Stack<long>();
        stack.Push(desc);
        int visited = 0;
        while (stack.Count > 0 && visited++ < 400)
        {
            long n = stack.Pop();
            string t = n == desc ? "" : Text(n);
            if (t.Length > 0)
            {
                // A word group ("How") also has one child label per letter (Char001 "H", …) for the
                // typing animation: take the group's text and skip its letters.
                inst.TryGetGuiRect(n, out var r);
                labels.Add((r.Y, r.X, t));
                continue;
            }
            foreach (long c in inst.GetChildren(n)) stack.Push(c);
        }
        // GPO draws every word group twice (text + shadow at the same spot): keep one of each.
        var unique = new List<(float Y, float X, string Text)>();
        foreach (var l in labels)
            if (!unique.Any(u => u.Text == l.Text && Math.Abs(u.X - l.X) <= 4 && Math.Abs(u.Y - l.Y) <= 4)) unique.Add(l);
        var sb = new System.Text.StringBuilder();
        float? lineY = null;
        foreach (var l in unique.OrderBy(l => Math.Round(l.Y / 4)).ThenBy(l => l.X))
        {
            if (lineY is float y && Math.Abs(l.Y - y) > 4) sb.Append(' ');
            sb.Append(l.Text);
            lineY = l.Y;
        }
        return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    private string ReadTextBox(long box)
    {
        if (!inst.Memory.Offsets.TryResolve("GuiObject.Text", out long baseOff)) return "";
        foreach (long off in _textBoxOffsets)
        {
            string s = inst.ReadStdString(box + off);
            if (s.Length > 0) return s;
        }
        return inst.ReadStdString(box + baseOff);
    }

    /// <summary>
    /// TextBox.Text does not sit at the TextLabel offset. Like the original, scan std::strings from
    /// GuiObject.Text − 0x400 to + 0x1000 (8-byte steps) for the value just typed and remember the hits.
    /// </summary>
    public bool CountTextIs(string expected)
    {
        if (_textBox == 0 || !inst.Memory.Offsets.TryResolve("GuiObject.Text", out long baseOff)) return false;
        if (_textBoxOffsets.Any(o => inst.ReadStdString(_textBox + o) == expected)) return true;
        _textBoxOffsets.Clear();
        for (long o = Math.Max(0, baseOff - 0x400); o <= baseOff + 0x1000; o += 8)
            if (inst.ReadStdString(_textBox + o) == expected) _textBoxOffsets.Add(o);
        return _textBoxOffsets.Count > 0;
    }
}

/// <summary>
/// Common bait refill, ported from the original purchase flow (0x140509CD0). Runs while the fishing UI
/// is inactive and keeps the macro from casting while it is busy. The trigger is a SupaGPO setting
/// (<see cref="RefillPolicy"/>: Common bait at or below X, or every N catches); the original only bought
/// when no Legendary was left and Common was below 10. When due (for 500 ms) the macro presses E at the
/// "Common Fish Bait / 45 Peli" prompt, answers Yes, types the amount (the shop's "MAX: n", or a fixed
/// amount capped by it), presses Buy and waits for the count to rise before closing the dialogue.
/// GPO stores at most 300 per bait type, so a full stack is never bought. Checks run every 250 ms.
/// </summary>
public sealed class CommonBaitRefill(IBaitShopGui gui, IInput input, GuiClicker clicker,
    Func<RefillPolicy> policy, Func<int>? catches = null, Action<int>? sleep = null)
{
    /// <summary>GPO keeps at most this many of each bait type.</summary>
    public const int MaxStored = 300;
    /// <summary>Price of one Common Fish Bait.</summary>
    public const int PricePeli = 45;
    private readonly Func<int> _catches = catches ?? (() => 0);
    private int _catchesAtRefill;
    private readonly Action<int> _sleep = sleep ?? Thread.Sleep;

    private enum S { Idle = 0, Chat = 1, OpenQuantity = 2, Verify = 3, Confirm = 4, Close = 5, Type = 6, Check = 7 }

    private S _state;
    private long _nextCheckAt, _stateStart, _lowSince = -1;
    private int _countBefore, _qty;
    private int _typeTries;
    private long _backoffUntil;
    public const int MaxTypeTries = 3;
    private bool _bought, _counted, _lastResult;

    public string Status { get; private set; } = "";
    public bool Busy => _state != S.Idle;

    /// <summary>True when the "Common Fish Bait / 45 Peli" E prompt is on screen (used to stop the vendor walk).</summary>
    public bool PromptVisible() => gui.HasBaitPrompt();

    /// <summary>A purchase is due but the vendor's E prompt is not on screen (the macro may walk to a vendor).</summary>
    public bool WaitingForVendorPrompt { get; private set; }

    /// <summary>Purchases confirmed since this refill was made (the bait count rose after Buy).</summary>
    public int Purchases { get; private set; }

    /// <summary>
    /// A purchase is due and the Peli in the HUD cannot pay for all of it (the free space, or the fixed amount,
    /// at 45 Peli each). The macro then sells fish before buying. False when the Peli or the count is unreadable.
    /// </summary>
    public bool DueButShort(long now)
    {
        if (_state != S.Idle || now < _backoffUntil || gui.CommonCount() is not int common) return false;
        var p = policy();
        if (!IsDue(common, p) || gui.Peli() is not int peli) return false;
        int free = MaxStored - common;
        int wanted = p.FillToMax ? free : Math.Min(Math.Clamp(p.Amount, 1, 9999), free);
        return peli < wanted * PricePeli;
    }

    private bool IsDue(int common, RefillPolicy p) =>
        common < MaxStored && (p.Trigger == RefillTrigger.EveryCatches
            ? _catches() - _catchesAtRefill >= Math.Max(1, p.EveryCatches)
            : common <= p.Threshold);

    public void Reset()
    {
        _catchesAtRefill = _catches();
        WaitingForVendorPrompt = false;
        _state = S.Idle;
        _nextCheckAt = 0;
        _lowSince = -1;
        _lastResult = false;
    }

    /// <summary>True = keep the macro from casting (refill in progress or waiting).</summary>
    public bool Tick(long now, PixelRect client)
    {
        if (now < _nextCheckAt) return _state != S.Idle || _lastResult;
        _nextCheckAt = now + 250;
        int? common = gui.CommonCount();

        if (_state == S.Idle)
        {
            if (now < _backoffUntil) return Done();
            if (common is null) return Wait("Fishing · waiting for bait count");
            var p = policy();
            if (common >= MaxStored)
            {
                _catchesAtRefill = _catches(); // already full: restart the catch counter
                return Done();
            }
            if (!IsDue(common.Value, p)) return Done();
            if (gui.Peli() is int peli && peli < PricePeli)
            {
                Status = $"Not enough Peli for Common bait ({peli} Peli)";
                _backoffUntil = now + 60_000;
                return Done();
            }

            _lastResult = true;
            if (_lowSince < 0) _lowSince = now;
            Status = "Fishing · replenishing bait";
            if (now - _lowSince < 500) return true;
            if (!gui.HasBaitPrompt())
            {
                WaitingForVendorPrompt = true;
                Status = "Bait low · stand by the Common Fish Bait E prompt";
                return true;
            }
            WaitingForVendorPrompt = false;
            input.LeftUp();
            input.KeyDown(0x45);
            _sleep(40);
            input.KeyUp(0x45);
            _countBefore = common.Value;
            _state = S.Chat;
            _stateStart = now;
            _bought = _counted = false;
            _nextCheckAt = now + 600;
            return true;
        }

        input.LeftUp();
        if (now - _stateStart > 20_000 && !_bought)
        {
            var q = gui.Quantity();
            var c = gui.Chat();
            GuiRect? close = q?.Cancel ?? c?.Stop ?? c?.EndChat;
            if (close is GuiRect r) clicker.Click(client, r);
            if (q is null && c is null)
            {
                _state = S.Idle;
                _lowSince = -1;
                _nextCheckAt = now + 5000;
            }
            Status = "Bait purchase interrupted · recovering";
            return true;
        }

        switch (_state)
        {
            case S.Chat:
            {
                var c = gui.Chat();
                if (c?.Go is not GuiRect go) return true;
                if (!c.Text.Contains("Common Fish", StringComparison.Ordinal) || !c.Text.Contains("45 Peli", StringComparison.Ordinal))
                    return true;
                if (clicker.Click(client, go)) { _state = S.OpenQuantity; _nextCheckAt = now + 600; }
                return true;
            }
            case S.OpenQuantity:
            {
                var q = gui.Quantity();
                if (q?.Count is not GuiRect box) return true;
                var pol = policy();
                _qty = Quantity(pol.FillToMax ? int.MaxValue : pol.Amount, q.Text);
                // Never more than the free space (300 per bait type), whatever the prompt text says.
                if (common is int have) _qty = Math.Min(_qty, Math.Max(0, MaxStored - have));
                // And never more than the Peli in the HUD can pay for.
                if (gui.Peli() is int wallet) _qty = Math.Min(_qty, wallet / PricePeli);
                if (_qty == 0)
                {
                    // MAX: 0 (bait already full): cancel instead of waiting forever.
                    if (q.Cancel is GuiRect cancel) clicker.Click(client, cancel);
                    _state = S.Close;
                    _catchesAtRefill = _catches();
                    _nextCheckAt = now + 600;
                    Status = "Cannot buy bait · no available quantity";
                    return true;
                }
                _typeTries = 0;
                _state = S.Type;
                return true;
            }
            case S.Type:
            {
                var q = gui.Quantity();
                if (q?.Count is not GuiRect box) return true;
                if (TypeInto(client, box, _qty.ToString(CultureInfo.InvariantCulture), refocus: _typeTries > 0)) { _typeTries++; _state = S.Check; _nextCheckAt = now + 500; }
                return true;
            }
            case S.Check:
            {
                var q = gui.Quantity();
                if (q?.Count is null) return true;
                string want = _qty.ToString(CultureInfo.InvariantCulture);
                if (gui.CountTextIs(want) || FishingBaitGui.ParseBaitCount(q.CountText) == _qty)
                {
                    _state = S.Verify;
                    _nextCheckAt = now + 250;
                }
                else if (_typeTries < MaxTypeTries)
                {
                    Status = "Bait quantity not verified · retyping";
                    _state = S.Type;
                    _nextCheckAt = now + 250;
                }
                else
                {
                    // Never press Buy with an unverified amount: cancel and try again later.
                    if (q.Cancel is GuiRect cancel) clicker.Click(client, cancel);
                    Status = "Bait quantity could not be verified · cancelled, retrying in 60 s";
                    _backoffUntil = now + 60_000;
                    _state = S.Close;
                    _nextCheckAt = now + 600;
                }
                return true;
            }
            case S.Verify:
            {
                var q = gui.Quantity();
                if (q?.Buy is not GuiRect buy || FishingBaitGui.ParseBaitCount(q.CountText) != _qty)
                {
                    Status = "Bait quantity not verified · waiting";
                    return true;
                }
                if (clicker.Click(client, buy)) { _bought = true; _state = S.Confirm; _nextCheckAt = now + 750; }
                return true;
            }
            case S.Confirm:
            {
                if (common is int n && n > _countBefore)
                {
                    _catchesAtRefill = _catches();
                    if (!_counted) { _counted = true; Purchases++; }
                    var c = gui.Chat();
                    if (c?.EndChat is GuiRect end)
                    {
                        if (clicker.Click(client, end)) { _state = S.Close; _nextCheckAt = now + 600; }
                        return true;
                    }
                    if (gui.Quantity() is null) { _state = S.Idle; _lowSince = -1; _nextCheckAt = now + 1000; }
                    return true;
                }
                Status = "Waiting for bait purchase confirmation · no duplicate Buy";
                if (now - _stateStart >= 120_000 && common is not null)
                {
                    var c = gui.Chat();
                    var q = gui.Quantity();
                    GuiRect? close = c?.EndChat ?? q?.Cancel ?? c?.Stop;
                    if (close is GuiRect r) clicker.Click(client, r);
                    else if (c is null && q is null)
                    {
                        _state = S.Idle;
                        _lowSince = -1;
                        _lastResult = true;
                        _nextCheckAt = now + 60_000;
                        Status = "Bait purchase unconfirmed · rechecking inventory after cooldown";
                    }
                }
                return true;
            }
            case S.Close:
            {
                var c = gui.Chat();
                if (c is null)
                {
                    if (gui.Quantity() is null) { _state = S.Idle; _lowSince = -1; _nextCheckAt = now + 1000; }
                    return true;
                }
                if (c.EndChat is GuiRect end) clicker.Click(client, end);
                _nextCheckAt = now + 1000;
                return true;
            }
        }
        return true;
    }

    private bool Wait(string status)
    {
        _lastResult = true;
        Status = status;
        return true;
    }

    private bool Done()
    {
        WaitingForVendorPrompt = false;
        _lastResult = false;
        _lowSince = -1;
        return false;
    }

    /// <summary>0x140509BE0: min(amount clamped to 1..9999, "MAX: n" from the prompt); 0 when no MAX.</summary>
    public static int Quantity(int amount, string promptText)
    {
        var m = Regex.Match(promptText ?? "", @"MAX:\s*(\d[\d,]*)", RegexOptions.IgnoreCase);
        if (!m.Success || !int.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out int max) || max <= 0)
            return 0;
        int want = amount <= 0 ? 1 : Math.Min(amount, 9999);
        return Math.Min(want, max);
    }

    /// <summary>
    /// Roblox TextBoxes clear themselves when they gain focus, so clicking the box and typing is enough
    /// (no Ctrl+A as in the original 0x14052FB00, no Backspace). A box that still has focus does not clear
    /// again, so a retry first clicks the empty dialogue area above the buttons to drop the focus.
    /// Digits are typed 25 ms apart.
    /// </summary>
    private bool TypeInto(PixelRect client, GuiRect box, string text, bool refocus = false)
    {
        if (refocus)
        {
            clicker.Click(client, new GuiRect(box.X, box.Y - box.H * 3, box.W, box.H));
            _sleep(150);
        }
        if (!clicker.Click(client, box)) return false;
        _sleep(150);
        foreach (char ch in text)
        {
            input.TapKey((ushort)ch);
            _sleep(25);
        }
        return true;
    }
}

/// <summary>When the Common bait refill buys.</summary>
public enum RefillTrigger
{
    /// <summary>Common bait count at or below <see cref="RefillPolicy.Threshold"/>.</summary>
    CommonAtOrBelow = 0,
    /// <summary>Every <see cref="RefillPolicy.EveryCatches"/> catches since the last purchase.</summary>
    EveryCatches = 1,
}

/// <summary>Refill settings: trigger, and the amount (fill to the shop's MAX, or a fixed amount capped by it).</summary>
public sealed record RefillPolicy(RefillTrigger Trigger, int Threshold, int EveryCatches, bool FillToMax, int Amount);

/// <summary>
/// Finds the Common Fish Bait vendors in the world: Workspace/BuyableItems/"Common Fish Bait"/ShopPart
/// with a ProximityPrompt (ObjectText "Common Fish Bait"). Verified live 2026-12-02: seven vendors
/// around the fishing pond. The list is cached (vendors do not move) and refreshed once a minute.
/// </summary>
public sealed class BaitVendorLocator(RobloxInstances inst, Func<long> workspace, Func<long> now)
{
    public readonly record struct Vendor(System.Numerics.Vector3 Position, float ActivationDistance);

    private List<Vendor> _vendors = new();
    private long? _scannedAt;

    public IReadOnlyList<Vendor> Vendors()
    {
        long t = now();
        if (_scannedAt is not long last || (_vendors.Count == 0 ? t - last > 5_000 : t - last > 60_000)) Scan(t);
        return _vendors;
    }

    /// <summary>Rescan when the closest known vendor is farther than this (Roblox streams far parts out).</summary>
    public const float RescanBeyondStuds = 15f;

    /// <summary>
    /// The vendor closest to <paramref name="from"/> (horizontal distance), or null. Roblox only keeps
    /// nearby parts loaded, so a list scanned elsewhere can miss the closest vendor: when the best known
    /// one is far, the list is rescanned (at most every 2 s).
    /// </summary>
    public Vendor? Nearest(System.Numerics.Vector3 from)
    {
        Vendor? best = Closest(Vendors(), from);
        long t = now();
        if ((best is null || GpoPathPlanner.HorizontalDistance(from, best.Value.Position) > RescanBeyondStuds)
            && _scannedAt is long last && t - last >= 2_000)
        {
            Scan(t);
            best = Closest(_vendors, from);
        }
        return best;
    }

    private static Vendor? Closest(IEnumerable<Vendor> vendors, System.Numerics.Vector3 from) =>
        vendors.OrderBy(v => GpoPathPlanner.HorizontalDistance(from, v.Position)).Cast<Vendor?>().FirstOrDefault();

    private void Scan(long t)
    {
        _scannedAt = t;
        var found = new List<Vendor>();
        long items = inst.FindChild(workspace(), "BuyableItems");
        foreach (long model in items == 0 ? [] : inst.GetChildren(items))
        {
            if (inst.GetName(model) != "Common Fish Bait") continue;
            long part = inst.FindChild(model, "ShopPart");
            long prompt = part == 0 ? 0 : inst.FindChildOfClass(part, "ProximityPrompt");
            if (prompt == 0 || inst.GetPromptObjectText(prompt) != "Common Fish Bait") continue;
            if (!inst.TryGetPartPosition(part, out var p)) continue;
            float range = inst.Memory.Offsets.TryResolve("ProximityPrompt.MaxActivationDistance", out long ro)
                && inst.Memory.TryReadFloat(prompt + ro, out float d) && d is > 1 and < 100 ? d : 10f;
            found.Add(new Vendor(new System.Numerics.Vector3(p.X, p.Y, p.Z), range));
        }
        _vendors = found;
    }

    /// <summary>
    /// Where to stand: on the line from the vendor to the character, well inside the prompt range
    /// (half the activation distance, 2..5 studs from the vendor).
    /// </summary>
    public static System.Numerics.Vector3 ApproachPoint(Vendor vendor, System.Numerics.Vector3 from)
    {
        var d = new System.Numerics.Vector3(from.X - vendor.Position.X, 0, from.Z - vendor.Position.Z);
        float len = d.Length();
        float stand = Math.Clamp(vendor.ActivationDistance * 0.5f, 2f, 5f);
        if (len < 0.01f) return from;
        return new System.Numerics.Vector3(vendor.Position.X + d.X / len * stand, from.Y, vendor.Position.Z + d.Z / len * stand);
    }
}
