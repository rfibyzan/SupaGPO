using System.Numerics;
using SupaGPO.Core.Input;
using SupaGPO.Core.Roblox;
using SupaGPO.Core.Visual;

namespace SupaGPO.Core.Fishing;

public enum FishRarity { Unknown, Common, Rare, Epic, Legendary }

/// <summary>One fish stack in the Fish Buyer shop.</summary>
public sealed record FishOffer(string Name, int Price, int Count, FishRarity Rarity, GuiRect? Sell, GuiRect? SellAll)
{
    /// <summary>Only the ticked rarities are sold; a fish whose rarity could not be read is always kept.</summary>
    public bool Sellable(IReadOnlySet<FishRarity> rarities) =>
        Rarity != FishRarity.Unknown && rarities.Contains(Rarity) && Count > 0 && Price > 0;
}

/// <summary>The open Fish Buyer shop: PlayerGui/FishSellerGui/Main.</summary>
public sealed record FishShop(IReadOnlyList<FishOffer> Fish, GuiRect? List, GuiRect? Close);

/// <summary>The "Sell ALL [36] Crimson Snappers for 69984 Peli?" Accept / Decline prompt (PlayerGui/ConfirmationPrompt).</summary>
public sealed record SellConfirmation(string Text, GuiRect? Accept, GuiRect? Decline);

/// <summary>Memory reads used to sell fish at the Fish Buyer NPC.</summary>
public interface IFishSellerGui
{
    int? Peli();
    /// <summary>The "Fish Buyer · Interact" prompt is on screen; <paramref name="key"/> = its key (T).</summary>
    bool BuyerPromptVisible(out ushort key);
    NpcChat? Chat();
    FishShop? Shop();
    SellConfirmation? Confirmation() => null;
}

/// <summary>
/// Reads the Fish Buyer shop (verified live 2026-12-02): List/&lt;fish&gt; with Price ("2283 Peli"), Sell, SellAll and
/// Display/&lt;fish&gt;/Amount ("x28"); the rarity is the colour of Display/&lt;fish&gt;/ItemName/ItemRare (UIGradient).
/// </summary>
public sealed class FishSellerGui(RobloxInstances inst, Func<long> localPlayer, BaitShopGui shopGui, FishingBaitGui bait) : IFishSellerGui
{
    private long PlayerGui() => localPlayer() is long lp && lp != 0 ? inst.FindChild(lp, "PlayerGui") : 0;
    private long Child(long parent, string name) => parent == 0 ? 0 : inst.FindChild(parent, name);
    private string Text(long gui) => gui == 0 ? "" : inst.GetGuiText(gui);

    public int? Peli() => shopGui.Peli();
    public NpcChat? Chat() => shopGui.Chat();

    public bool BuyerPromptVisible(out ushort key)
    {
        key = 0;
        long prompts = Child(PlayerGui(), "ProximityPrompts");
        foreach (long p in prompts == 0 ? [] : inst.GetChildren(prompts))
        {
            long frame = Child(p, "PromptFrame");
            if (frame == 0 || inst.GetGuiVisible(frame) != true) continue;
            if (Text(Child(frame, "ObjectText")) != "Fish Buyer" || Text(Child(frame, "ActionText")) != "Interact") continue;
            string k = Text(Child(Child(Child(frame, "InputFrame"), "Frame"), "ButtonText")).Trim();
            key = k.Length == 1 && char.IsLetterOrDigit(k[0]) ? char.ToUpperInvariant(k[0]) : (ushort)'T';
            return true;
        }
        return false;
    }

    public SellConfirmation? Confirmation()
    {
        long main = Child(Child(PlayerGui(), "ConfirmationPrompt"), "Main");
        if (main == 0 || inst.IsGuiShown(main) != true) return null;
        long options = Child(main, "OptionsFrame");
        return new SellConfirmation(Text(Child(main, "TextLabel")), bait.AbsRect(Child(options, "Accept")), bait.AbsRect(Child(options, "Decline")));
    }

    public FishShop? Shop()
    {
        long main = Child(Child(PlayerGui(), "FishSellerGui"), "Main");
        if (main == 0 || inst.IsGuiShown(main) != true) return null;
        long list = Child(Child(main, "Items"), "List");
        if (list == 0) return null;
        var fish = new List<FishOffer>();
        foreach (long item in inst.GetChildren(list))
        {
            if (inst.GetClassName(item) != "Frame") continue;
            string name = inst.GetName(item);
            long button = Child(Child(item, "Display"), name);
            int price = BaitShopGui.ParsePeli(Text(Child(item, "Price"))) ?? 0;
            int count = FishingBaitGui.ParseBaitCount(Text(Child(button, "Amount"))) ?? 0;
            var rarity = inst.TryGetGradientColors(Child(Child(button, "ItemName"), "ItemRare"), out var colors)
                ? Classify(colors) : FishRarity.Unknown;
            fish.Add(new FishOffer(name, price, count, rarity, bait.AbsRect(Child(item, "Sell")), bait.AbsRect(Child(item, "SellAll"))));
        }
        return new FishShop(fish, bait.AbsRect(list), bait.AbsRect(Child(main, "Close")));
    }

    /// <summary>
    /// Rarity from the frame gradient, matching the game's reference gradients
    /// (ReplicatedStorage/Modules/RichText/Folder): white = Common, white → cyan = Rare,
    /// blue-violet = Epic, rainbow (6+ colours) = Legendary.
    /// </summary>
    public static FishRarity Classify(IReadOnlyList<(float T, float R, float G, float B)> c)
    {
        if (c.Count == 0) return FishRarity.Unknown;
        if (c.Count >= 6) return FishRarity.Legendary;
        static bool Near(float a, float b) => Math.Abs(a - b) <= 0.08f;
        bool White((float T, float R, float G, float B) k) => Near(k.R, 1) && Near(k.G, 1) && Near(k.B, 1);
        bool Cyan((float T, float R, float G, float B) k) => k.R <= 0.15f && Near(k.G, 1) && Near(k.B, 1);
        bool Violet((float T, float R, float G, float B) k) => Near(k.B, 1) && Near(k.R, k.G) && k.R < 0.85f;
        if (c.All(White)) return FishRarity.Common;
        if (Cyan(c[^1]) && c.All(k => White(k) || Cyan(k))) return FishRarity.Rare;
        if (c.All(Violet)) return FishRarity.Epic;
        return FishRarity.Unknown;
    }

    /// <summary>
    /// What to sell next so Peli ends as close to <paramref name="cap"/> as possible without going over it (Peli past
    /// the cap is lost): whole stacks that fit (largest total first), then single fish that fit (priciest first), so
    /// a stack whose Sell All would go over is sold one by one. Null once nothing of the ticked rarities fits.
    /// </summary>
    public static (FishOffer Fish, bool All)? Choose(IEnumerable<FishOffer> fish, int peli, int cap, IReadOnlySet<FishRarity> rarities)
    {
        long room = (long)cap - peli;
        if (room <= 0) return null;
        var sellable = fish.Where(f => f.Sellable(rarities)).ToList();
        var stack = sellable.Where(f => (long)f.Price * f.Count <= room).OrderByDescending(f => (long)f.Price * f.Count).FirstOrDefault();
        if (stack is not null) return (stack, stack.Count > 1);
        var single = sellable.Where(f => f.Price <= room).OrderByDescending(f => f.Price).FirstOrDefault();
        return single is null ? null : (single, false);
    }
}

/// <summary>Finds the Fish Buyer NPC: Workspace/NPCs/Fish Buyer with its ProximityPrompt (ObjectText "Fish Buyer").</summary>
public sealed class FishBuyerLocator(RobloxInstances inst, Func<long> workspace)
{
    public BaitVendorLocator.Vendor? Find()
    {
        long npc = inst.FindChild(inst.FindChild(workspace(), "NPCs"), "Fish Buyer");
        if (npc == 0) return null;
        foreach (long part in inst.GetChildren(npc))
        {
            long prompt = inst.FindChildOfClass(part, "ProximityPrompt");
            if (prompt == 0 || inst.GetPromptObjectText(prompt) != "Fish Buyer") continue;
            if (!inst.TryGetPartPosition(part, out var p)) continue;
            float range = inst.Memory.Offsets.TryResolve("ProximityPrompt.MaxActivationDistance", out long ro)
                && inst.Memory.TryReadFloat(prompt + ro, out float d) && d is > 1 and < 100 ? d : 10f;
            return new BaitVendorLocator.Vendor(new Vector3(p.X, p.Y, p.Z), range);
        }
        return null;
    }
}

/// <summary>When and how much fish to sell, and which rarities (null = Common, Rare and Epic).</summary>
public sealed record FishSellPolicy(bool Enabled, int EveryCatches, int PeliCap = FishSellRunner.DefaultPeliCap,
    IReadOnlySet<FishRarity>? Rarities = null)
{
    public static readonly IReadOnlySet<FishRarity> DefaultRarities =
        new HashSet<FishRarity> { FishRarity.Common, FishRarity.Rare, FishRarity.Epic };

    public IReadOnlySet<FishRarity> SellRarities => Rarities ?? DefaultRarities;

    public static IReadOnlySet<FishRarity> RaritiesFrom(bool common, bool rare, bool epic, bool legendary)
    {
        var set = new HashSet<FishRarity>();
        if (common) set.Add(FishRarity.Common);
        if (rare) set.Add(FishRarity.Rare);
        if (epic) set.Add(FishRarity.Epic);
        if (legendary) set.Add(FishRarity.Legendary);
        return set;
    }
}

/// <summary>
/// Sells the ticked rarities at the Fish Buyer without taking Peli over the cap (1,000,000), where the rest is lost.
/// Flow (verified live 2026-12-02): "Fish Buyer · Interact" prompt (T) → NPCCHAT "If you have any fishes…" → Sure
/// → shop "Your fishes" (+ dialogue bar "Lets see what you got!" closed with "...") → Sell All / Sell [1] → Close.
/// Runs when asked (start of fishing) and every N catches; keeps the macro from casting while busy.
/// </summary>
public sealed class FishSellRunner(IFishSellerGui gui, IInput input, GuiClicker clicker,
    Func<FishSellPolicy> policy, Func<int>? catches = null, Action<int>? sleep = null)
{
    public const int DefaultPeliCap = 1_000_000;
    private const int MaxScrolls = 30, MaxNoChange = 3;
    private readonly Func<int> _catches = catches ?? (() => 0);
    private readonly Action<int> _sleep = sleep ?? Thread.Sleep;

    private enum S { Idle, Chat, WaitShop, Selling, Confirm, Closing }
    private S _state;
    private bool _requested;
    private int _barClicks;
    private const int MaxBarClicks = 6;
    private int _catchesAtSale, _scrolls, _noChange, _lastPeli, _lastCount, _lastValue;
    /// <summary>Peli this visit has earned at least: the Peli shown can lag behind a sale, so never count on less.</summary>
    private long _peliFloor;
    private string? _lastFish;
    private bool _lastAll;
    private string? _scrollFish;
    private float _scrollY;
    private int _scrollStuck;
    private const int ConfirmWaitMs = 2_500;
    public const int SureRetryMs = 1_500, MaxSureClicks = 3, MaxNoConfirm = 3;
    private int _sureClicks, _closeClicks, _noConfirm;
    private long _sureAt;
    private bool _shopOpened;
    private const int ClosingTimeoutMs = 6_000, QuietMs = 1_000;
    private long _quietSince;
    private long _nextCheckAt, _stateStart, _sessionStart;
    private readonly HashSet<string> _skip = new();

    private string _status = "";
    private string? _lastChatSeen;

    /// <summary>Current step; every change is written to the app log so a stuck sale can be traced.</summary>
    public string Status
    {
        get => _status;
        private set
        {
            if (value == _status) return;
            _status = value;
            SupaGPO.Core.Diagnostics.AppLog.Line($"Sell: {value}");
        }
    }

    public bool Busy => _state != S.Idle;
    /// <summary>A sale is due but the Fish Buyer prompt is not on screen (the macro walks to the NPC).</summary>
    public bool WaitingForBuyerPrompt { get; private set; }
    public int SoldThisRun { get; private set; }

    public bool PromptVisible() => gui.BuyerPromptVisible(out _);

    /// <summary>Sell on the next tick regardless of the catch counter (used when fishing starts).</summary>
    public void Request() => _requested = true;

    public void Reset()
    {
        _state = S.Idle;
        _requested = false;
        WaitingForBuyerPrompt = false;
        _catchesAtSale = _catches();
        _nextCheckAt = 0;
    }

    /// <summary>True = keep the macro from casting (selling, or walking/waiting for the Fish Buyer).</summary>
    public bool Tick(long now, PixelRect client)
    {
        if (now < _nextCheckAt) return _state != S.Idle || WaitingForBuyerPrompt;
        _nextCheckAt = now + 250;
        var p = policy();

        if (_state == S.Idle)
        {
            if (!p.Enabled) return Done(resetCounter: false);
            bool due = _requested || _catches() - _catchesAtSale >= Math.Max(1, p.EveryCatches);
            if (!due) return Done(resetCounter: false);
            if (gui.Peli() is int peli && peli >= p.PeliCap)
            {
                Status = $"Peli at the cap ({peli:N0}) · no fish sold";
                return Done(resetCounter: true);
            }
            if (!gui.BuyerPromptVisible(out ushort key))
            {
                WaitingForBuyerPrompt = true;
                Status = "Selling fish · walk to the Fish Buyer";
                return true;
            }
            WaitingForBuyerPrompt = false;
            input.LeftUp();
            input.KeyDown(key);
            _sleep(40);
            input.KeyUp(key);
            _state = S.Chat;
            _stateStart = _sessionStart = now;
            _skip.Clear();
            _scrolls = 0;
            _barClicks = 0;
            _sureClicks = _closeClicks = _noConfirm = 0;
            _shopOpened = false;
            SoldThisRun = 0;
            _lastFish = null;
            _peliFloor = 0;
            Status = "Selling fish · talking to the Fish Buyer";
            _nextCheckAt = now + 600;
            return true;
        }

        if (now - _sessionStart > 180_000 && _state != S.Closing) { Status = "Selling fish timed out · closing the shop"; EnterClosing(now); }
        if (now - _stateStart > 10_000 && _state is S.Chat or S.WaitShop)
        {
            Status = "Fish Buyer did not open the shop · closing";
            EnterClosing(now);
        }

        switch (_state)
        {
            case S.Chat:
            {
                // The shop's list reads the same while it is closed (FishSellerGui/Main stays Visible), so a
                // readable shop proves nothing: open it with Sure, or see its dialogue bar instead of the question.
                var c = gui.Chat();
                string seen = c is null ? "no NPC chat" : $"chat \"{c.Text}\" sure={(c.Go is null ? "hidden" : "shown")} noThanks={(c.Stop is null ? "hidden" : "shown")}";
                if (seen != _lastChatSeen)
                {
                    _lastChatSeen = seen;
                    SupaGPO.Core.Diagnostics.AppLog.Line($"Sell: waiting for Sure · {seen}");
                }
                if (IsSureQuestion(c, out GuiRect sure))
                {
                    if (clicker.Click(client, sure))
                    {
                        _sureClicks = 1;
                        _sureAt = now;
                        _shopOpened = true;
                        Enter(S.WaitShop, now);
                        _nextCheckAt = now + 800;
                    }
                    return true;
                }
                // Already open (e.g. opened by hand): the "Lets see what you got!" bar is up, not the question.
                if (c is not null && !IsQuestionText(c.Text) && gui.Shop() is not null)
                {
                    _shopOpened = true;
                    Enter(S.WaitShop, now);
                }
                return true;
            }
            case S.WaitShop:
            {
                if (IsSureQuestion(gui.Chat(), out GuiRect again))
                {
                    // The question is still up: the Sure click did not land. Never sell into a closed shop.
                    if (now - _sureAt >= SureRetryMs && _sureClicks < MaxSureClicks && clicker.Click(client, again))
                    {
                        _sureClicks++;
                        _sureAt = now;
                        Status = $"Selling fish · Sure did not open the shop · clicking it again ({_sureClicks}/{MaxSureClicks})";
                    }
                    return true;
                }
                var shop = gui.Shop();
                if (shop is null) return true;
                if (CloseDialogueBar(now, client)) return true;
                Enter(S.Selling, now);
                return true;
            }
            case S.Selling:
                return StepSelling(now, client, p);
            case S.Confirm:
            {
                // GPO asks "Sell ALL [36] Crimson Snappers for 69984 Peli?": accept only our own sale.
                var cp = gui.Confirmation();
                if (cp is null)
                {
                    if (now - _stateStart > ConfirmWaitMs)
                    {
                        // Sell clicks that never bring up the confirmation: the shop is not really open.
                        if (++_noConfirm >= MaxNoConfirm)
                        {
                            Status = "Selling fish · the shop did not respond to Sell · closing";
                            EnterClosing(now);
                            return true;
                        }
                        Enter(S.Selling, now);
                    }
                    return true;
                }
                _noConfirm = 0;
                bool ours = _lastFish is not null && IsOurSale(cp.Text, _lastFish, _lastAll);
                if (ours && cp.Accept is GuiRect accept) clicker.Click(client, accept);
                else
                {
                    if (cp.Decline is GuiRect decline) clicker.Click(client, decline);
                    if (_lastFish is not null) _skip.Add(_lastFish);
                    Status = $"Unexpected sale prompt declined: {cp.Text}";
                }
                Enter(S.Selling, now);
                _nextCheckAt = now + 700;
                return true;
            }
            case S.Closing:
            {
                if (gui.Confirmation() is { Decline: GuiRect no }) { clicker.Click(client, no); _nextCheckAt = now + 500; return true; }
                // X once, and only for a shop this run opened: a closed shop still reads, so its X stays "visible".
                var shop = gui.Shop();
                if (_shopOpened && _closeClicks < 1 && shop?.Close is GuiRect x)
                {
                    clicker.Click(client, x);
                    _closeClicks++;
                    _quietSince = 0;
                    _nextCheckAt = now + 600;
                    return true;
                }
                // After the shop closes, the "Lets see what you got!" bar shows up again a moment later and
                // must be closed with its "..." button (endChat). Finish only once no dialogue has been on
                // screen for a second (or after 6 s in this state).
                if (gui.Chat() is { } c)
                {
                    _quietSince = 0;
                    if ((c.EndChat ?? c.Stop) is GuiRect end) clicker.Click(client, end);
                    if (now - _stateStart <= ClosingTimeoutMs) { _nextCheckAt = now + 600; return true; }
                }
                else
                {
                    if (_quietSince == 0) _quietSince = now;
                    if (now - _quietSince < QuietMs && now - _stateStart <= ClosingTimeoutMs) return true;
                }
                if (SoldThisRun > 0) Status = $"Sold {SoldThisRun} fish stack(s)/fish · Peli {gui.Peli()?.ToString("N0") ?? "?"}";
                return Done(resetCounter: true);
            }
        }
        return true;
    }

    private bool StepSelling(long now, PixelRect client, FishSellPolicy p)
    {
        if (CloseDialogueBar(now, client)) return true;
        var shop = gui.Shop();
        int? peli = gui.Peli();
        if (shop is null || peli is null) { EnterClosing(now); return true; }

        // Result of the previous click: the stack shrank or Peli rose.
        if (_lastFish is not null)
        {
            var before = shop.Fish.FirstOrDefault(f => f.Name == _lastFish);
            bool sold = peli > _lastPeli || before is null || before.Count < _lastCount;
            if (sold)
            {
                SoldThisRun++;
                _noChange = 0;
                _peliFloor = Math.Max(_peliFloor, (long)_lastPeli + _lastValue);
            }
            else if (++_noChange >= MaxNoChange) { _skip.Add(_lastFish); _noChange = 0; }
            _lastFish = null;
        }

        int counted = (int)Math.Min(int.MaxValue, Math.Max(peli.Value, _peliFloor));
        var rarities = p.SellRarities;
        var offered = shop.Fish.Where(f => !_skip.Contains(f.Name)).ToList();
        var choice = FishSellerGui.Choose(offered, counted, p.PeliCap, rarities);
        if (choice is not { } picked)
        {
            Status = counted >= p.PeliCap ? $"Peli at the cap ({counted:N0})"
                : offered.Any(f => f.Sellable(rarities)) ? $"Peli {counted:N0} · no fish fits under the {p.PeliCap:N0} cap"
                : "No fish of the ticked rarities left to sell";
            EnterClosing(now);
            return true;
        }
        var (fish, all) = picked;

        GuiRect? button = all ? fish.SellAll : fish.Sell;
        if (button is not GuiRect b || shop.List is not GuiRect list) { _skip.Add(fish.Name); return true; }
        if (!list.Contains(b.CenterX, b.CenterY))
        {
            // Scroll the list towards the button (mouse wheel over the list).
            if (++_scrolls > MaxScrolls) { _skip.Add(fish.Name); _scrolls = 0; return true; }
            // The button did not move after scrolling: the wheel went to the camera (zoom), so stop wheeling.
            if (_scrolls > 1 && _scrollFish == fish.Name && Math.Abs(b.CenterY - _scrollY) < 1 && ++_scrollStuck >= 2)
            {
                _skip.Add(fish.Name);
                _scrolls = _scrollStuck = 0;
                Status = $"Could not scroll the fish list to {fish.Name} · skipped";
                return true;
            }
            if (_scrollFish != fish.Name) _scrollStuck = 0;
            _scrollFish = fish.Name;
            _scrollY = b.CenterY;
            // Hover the list first (centre = the gap between the two item columns), else Roblox zooms the camera.
            clicker.Scroll(client, list, b.CenterY > list.CenterY ? -120 : 120);
            _nextCheckAt = now + 300;
            Status = $"Selling fish · scrolling to {fish.Name}";
            return true;
        }
        _scrolls = 0;
        _lastFish = fish.Name;
        _lastPeli = counted;
        _lastAll = all;
        _lastCount = fish.Count;
        _lastValue = all ? fish.Price * fish.Count : fish.Price;
        clicker.Click(client, b);
        Enter(S.Confirm, now);
        Status = $"Selling {(all ? $"all {fish.Count}" : "1")} {fish.Name} ({fish.Rarity}, {fish.Price:N0} Peli each) · Peli {counted:N0}";
        _nextCheckAt = now + 700;
        return true;
    }

    /// <summary>
    /// "Sell ALL [36] Crimson Snappers for 69984 Peli?" / "Sell 1 Crimson Snapper for 2976 Peli?": the fish name must
    /// match exactly (plural s/es allowed), so "Golden Tigerfin" never passes for "Tigerfin".
    /// </summary>
    public static bool IsOurSale(string text, string fish, bool all)
    {
        // The count is bracketed in "Sell ALL [36] …" but bare in a single sale (live 2026-12-03: "Sell 1 Fangfish for 1574 Peli?").
        var m = System.Text.RegularExpressions.Regex.Match(text ?? "", @"^\s*Sell\s+(?<all>ALL\s+)?(?:\[\d[\d,]*\]|\d[\d,]*)\s+(?<name>.+?)\s+for\s+[\d,]+\s+Peli",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success || m.Groups["all"].Success != all) return false;
        string name = m.Groups["name"].Value.Trim();
        return name.Equals(fish, StringComparison.OrdinalIgnoreCase)
            || name.Equals(fish + "s", StringComparison.OrdinalIgnoreCase)
            || name.Equals(fish + "es", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The "Lets see what you got!" bar opens together with the shop (after Sure) and is closed with its "..."
    /// button (endChat). A click during its typing animation only finishes the text, so keep clicking every
    /// 0.6 s while it is on screen (at most <see cref="MaxBarClicks"/> times). True while a click was sent.
    /// </summary>
    private bool CloseDialogueBar(long now, PixelRect client)
    {
        if (_barClicks >= MaxBarClicks || gui.Chat() is not { EndChat: GuiRect dots }) return false;
        clicker.Click(client, dots);
        _barClicks++;
        _nextCheckAt = now + 600;
        Status = "Selling fish · closing the dialogue bar";
        return true;
    }

    /// <summary>The Fish Buyer's "If you have any fishes I would be happy to take them" question.</summary>
    private static bool IsQuestionText(string text) => text.Contains("fishes", StringComparison.OrdinalIgnoreCase);

    /// <summary>The question with its Sure button on screen (the shop is still closed).</summary>
    private static bool IsSureQuestion(NpcChat? c, out GuiRect sure)
    {
        sure = default;
        if (c?.Go is not GuiRect go || !IsQuestionText(c.Text)) return false;
        sure = go;
        return true;
    }

    private void EnterClosing(long now)
    {
        Enter(S.Closing, now);
        _quietSince = 0;
    }

    private void Enter(S state, long now)
    {
        if (state != _state) SupaGPO.Core.Diagnostics.AppLog.Line($"Sell: step {_state} → {state}");
        if (state == S.Chat || _state == S.Chat) _lastChatSeen = null;
        _state = state;
        _stateStart = now;
    }

    private bool Done(bool resetCounter)
    {
        if (resetCounter) { _catchesAtSale = _catches(); _requested = false; }
        if (_state != S.Idle) SupaGPO.Core.Diagnostics.AppLog.Line($"Sell: finished ({SoldThisRun} sold) · {_status}");
        _state = S.Idle;
        WaitingForBuyerPrompt = false;
        return false;
    }
}
