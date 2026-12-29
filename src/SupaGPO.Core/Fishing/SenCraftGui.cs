using System.Text.RegularExpressions;
using SupaGPO.Core.Roblox;

namespace SupaGPO.Core.Fishing;

/// <summary>A Legendary fish offered for the Legendary Fish Bait recipe ("Jack-O'-Bite x1").</summary>
public sealed record SenFishChoice(string Name, int Count, GuiRect? Button);

/// <summary>
/// Blacksmith Sen's crafting menu (PlayerGui/Crafting/Main), verified live 2026-12-02:
/// Blueprints/List/"Legendary Fish Bait" (child "Selected" when chosen), Requirements/List/Items/"Legendary Fish"
/// (the + slot, Amount "0/1" → "1/1"), Requirements/Selection/&lt;fish&gt; (the fish list opened by +),
/// Requirements/Craft, Close.
/// </summary>
public sealed record SenMenu(GuiRect? Close, GuiRect? LegendaryBait, bool LegendarySelected, GuiRect? BlueprintList,
    GuiRect? Slot, string SlotAmount, IReadOnlyList<SenFishChoice> Fish, GuiRect? Craft)
{
    /// <summary>The + slot holds a fish ("1/1").</summary>
    public bool SlotFilled => Regex.Match(SlotAmount ?? "", @"^\s*(\d+)\s*/\s*(\d+)") is { Success: true } m
        && int.Parse(m.Groups[1].Value) >= int.Parse(m.Groups[2].Value) && int.Parse(m.Groups[2].Value) > 0;
}

/// <summary>
/// The amount window GPO opens when CRAFT is pressed on a stack of more than one fish
/// (PlayerGui/craftCountSelector/Main, verified live 2026-12-03): Slider/AmountRow/AmountInput (TextBox) with the
/// "Legendary Fish Bait" Value label beside it, OptionsFrame/Accept "Craft Selected" and OptionsFrame/Decline "Craft 1".
/// </summary>
public sealed record CraftCountSelector(GuiRect? Amount, GuiRect? Label, GuiRect? CraftSelected, GuiRect? CraftOne);

public interface ISenCraftGui
{
    CraftCountSelector? CountSelector();
    /// <summary>The amount box now holds <paramref name="expected"/>.</summary>
    bool AmountTextIs(string expected);
    /// <summary>"Blacksmith Sen · Interact" prompt on screen; <paramref name="key"/> = its key (T).</summary>
    bool SenPromptVisible(out ushort key);
    /// <summary>Where that prompt is drawn (client pixels); null when it is not on screen.</summary>
    GuiRect? SenPromptRect() => null;
    NpcChat? Chat();
    SenMenu? Menu();
    SellConfirmation? Confirmation();
    /// <summary>Legendary Fish Bait count from the bait GUI (only while the rod is held).</summary>
    int? LegendaryBaitCount();
}

public sealed class SenCraftGui(RobloxInstances inst, Func<long> localPlayer, BaitShopGui shop, FishingBaitGui bait,
    FishSellerGui seller) : ISenCraftGui
{
    private long PlayerGui() => localPlayer() is long lp && lp != 0 ? inst.FindChild(lp, "PlayerGui") : 0;
    private long Child(long parent, string name) => parent == 0 ? 0 : inst.FindChild(parent, name);
    private string Text(long gui) => gui == 0 ? "" : inst.GetGuiText(gui);

    private readonly TextBoxText _amountText = new(inst);
    private long _amountBox;

    public CraftCountSelector? CountSelector()
    {
        long main = Child(Child(PlayerGui(), "craftCountSelector"), "Main");
        if (main == 0 || inst.IsGuiShown(main) != true) return null;
        long options = Child(main, "OptionsFrame");
        long row = Child(Child(main, "Slider"), "AmountRow");
        _amountBox = Child(row, "AmountInput");
        return new CraftCountSelector(bait.AbsRect(_amountBox), bait.AbsRect(Child(row, "Value")),
            Button(Child(options, "Accept"), "Craft Selected"), Button(Child(options, "Decline"), "Craft 1"));
    }

    /// <summary>A button's rect, only when its label reads <paramref name="label"/> (never click a stranger's button).</summary>
    private GuiRect? Button(long button, string label) =>
        Text(Child(button, "Text")).Trim().Equals(label, StringComparison.OrdinalIgnoreCase) ? bait.AbsRect(button) : null;

    public bool AmountTextIs(string expected) => _amountText.Is(_amountBox, expected);

    public NpcChat? Chat() => shop.Chat();
    public SellConfirmation? Confirmation() => seller.Confirmation();
    public int? LegendaryBaitCount() => bait.CountOf(FishingBaitGui.Legendary);

    public bool SenPromptVisible(out ushort key)
    {
        key = 0;
        long frame = SenPromptFrame();
        if (frame == 0) return false;
        string k = Text(Child(Child(Child(frame, "InputFrame"), "Frame"), "ButtonText")).Trim();
        key = k.Length == 1 && char.IsLetterOrDigit(k[0]) ? char.ToUpperInvariant(k[0]) : (ushort)'T';
        return true;
    }

    public GuiRect? SenPromptRect() => SenPromptFrame() is long frame and not 0 ? bait.AbsRect(frame) : null;

    private long SenPromptFrame()
    {
        long prompts = Child(PlayerGui(), "ProximityPrompts");
        foreach (long p in prompts == 0 ? [] : inst.GetChildren(prompts))
        {
            long frame = Child(p, "PromptFrame");
            if (frame == 0 || inst.GetGuiVisible(frame) != true) continue;
            if (Text(Child(frame, "ObjectText")) == "Blacksmith Sen" && Text(Child(frame, "ActionText")) == "Interact") return frame;
        }
        return 0;
    }

    public SenMenu? Menu()
    {
        long main = Child(Child(PlayerGui(), "Crafting"), "Main");
        if (main == 0 || inst.IsGuiShown(main) != true) return null;
        long blueprints = Child(Child(main, "Blueprints"), "List");
        long legendary = Child(blueprints, FishingBaitGui.Legendary);
        long selected = Child(legendary, "Selected");
        long req = Child(main, "Requirements");
        long slot = Child(Child(Child(req, "List"), "Items"), "Legendary Fish");
        var fish = new List<SenFishChoice>();
        long selection = Child(req, "Selection");
        if (selection != 0 && inst.GetGuiVisible(selection) == true)
            foreach (long f in inst.GetChildren(selection))
            {
                if (inst.GetClassName(f) != "ImageButton") continue;
                var m = Regex.Match(Text(Child(f, "ItemName")), @"\sx(\d+)\s*$");
                fish.Add(new SenFishChoice(inst.GetName(f), m.Success ? int.Parse(m.Groups[1].Value) : 0, bait.AbsRect(f)));
            }
        return new SenMenu(bait.AbsRect(Child(main, "Close")), bait.AbsRect(legendary),
            selected != 0 && inst.GetGuiVisible(selected) == true, bait.AbsRect(blueprints),
            bait.AbsRect(slot), Text(Child(slot, "Amount")), fish, bait.AbsRect(Child(req, "Craft")));
    }
}
