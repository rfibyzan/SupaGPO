using SupaGPO.Core.Roblox;
using SupaGPO.Core.Visual;

namespace SupaGPO.Core.Fishing;

/// <summary>
/// Finds the crafting menu button in PlayerGui by memory. The original compares against the
/// constant "Craft Selected"; whether that is the instance Name or its Text is not yet confirmed,
/// so both are accepted. GUI coordinates are offset by the Roblox top-bar inset (configurable).
/// </summary>
public sealed class GuiCraftMenu : ICraftMenu
{
    public const string ButtonLabel = "Craft Selected";

    private readonly RobloxInstances _inst;
    private readonly Func<long> _localPlayer;
    private readonly Func<PixelRect?> _client;
    private readonly Func<int> _insetY;
    private long _cached;

    public GuiCraftMenu(RobloxInstances inst, Func<long> localPlayer, Func<PixelRect?> client, Func<int> insetY)
    {
        _inst = inst;
        _localPlayer = localPlayer;
        _client = client;
        _insetY = insetY;
    }

    public PixelRect? FindCraftButton()
    {
        if (_client() is not PixelRect c) return null;
        long btn = Resolve();
        if (btn == 0 || _inst.IsGuiShown(btn) != true || !_inst.TryGetGuiRect(btn, out var r)) return null;
        return new PixelRect(c.X + (int)r.X, c.Y + (int)r.Y + _insetY(), (int)r.W, (int)r.H);
    }

    private bool Matches(long node)
    {
        if (_inst.GetName(node).Equals(ButtonLabel, StringComparison.OrdinalIgnoreCase)) return true;
        string cls = _inst.GetClassName(node);
        return (cls.Contains("Button") || cls == "TextLabel")
            && _inst.GetGuiText(node).Trim().Equals(ButtonLabel, StringComparison.OrdinalIgnoreCase);
    }

    private long Resolve()
    {
        if (_cached != 0 && Matches(_cached)) return _cached;
        long lp = _localPlayer();
        long pg = lp != 0 ? _inst.FindChildOfClass(lp, "PlayerGui") : 0;
        _cached = pg != 0 ? _inst.FindDescendant(pg, Matches, maxNodes: 8000) : 0;
        return _cached;
    }
}
