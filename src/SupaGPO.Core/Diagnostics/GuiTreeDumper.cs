using System.Globalization;
using System.Text;
using SupaGPO.Core.Roblox;

namespace SupaGPO.Core.Diagnostics;

/// <summary>
/// Writes an indented instance tree (name, class, Visible, Text, AbsolutePosition/Size, prompt texts)
/// so the GPO GUI names the original macro compares against ("Fishing Baits", "Craft Selected",
/// "Blacksmith Sen", …) can be confirmed from a live client instead of guessed.
/// </summary>
public static class GuiTreeDumper
{
    public static string Dump(RobloxInstances inst, long root, int maxNodes = 8000, int maxDepth = 40)
    {
        var sb = new StringBuilder();
        int count = 0;
        Walk(inst, root, 0, sb, ref count, maxNodes, maxDepth);
        if (count >= maxNodes) sb.AppendLine($"… truncated at {maxNodes} nodes");
        return sb.ToString();
    }

    /// <summary>PlayerGui children the macro reads (fishing, bait, shop, crafting, chests/fruit).</summary>
    public static readonly string[] FocusSections =
    [
        "FishingUIBill", "FishingBaitGui", "ProximityPrompts", "NPCCHAT", "Dialogue",
        "Crafting", "craftCountSelector", "Inventory", "StoreFruit", "BackpackGui", "Notifications",
    ];

    /// <summary>
    /// Short dump: the list of PlayerGui children, then each <see cref="FocusSections"/> entry (and any
    /// quantity prompt with count/buy/cancel) with its own node budget, so nothing important is cut off.
    /// </summary>
    public static string DumpFocused(RobloxInstances inst, long localPlayer, int nodesPerSection = 1500)
    {
        var sb = new StringBuilder();
        long playerGui = inst.FindChild(localPlayer, "PlayerGui");
        if (playerGui == 0) return "PlayerGui not found.";
        var children = inst.GetChildren(playerGui);
        sb.AppendLine($"PlayerGui children ({children.Count}): " + string.Join(", ", children.Select(inst.GetName)));
        sb.AppendLine();

        var sections = new List<long>();
        foreach (string name in FocusSections)
        {
            long s = inst.FindChild(playerGui, name);
            if (s != 0) sections.Add(s);
            else sb.AppendLine($"(not present: {name})");
        }
        foreach (long c in children)
        {
            long frame = inst.FindChild(c, "Frame");
            if (frame != 0 && inst.FindChild(frame, "count") != 0 && inst.FindChild(frame, "buy") != 0 && !sections.Contains(c))
                sections.Add(c); // quantity prompt used by the Common bait purchase
        }
        sb.AppendLine();

        foreach (long s in sections)
        {
            sb.AppendLine($"===== PlayerGui/{inst.GetName(s)} =====");
            int count = 0;
            Walk(inst, s, 0, sb, ref count, nodesPerSection, 40);
            if (count >= nodesPerSection) sb.AppendLine($"… truncated at {nodesPerSection} nodes");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static void Walk(RobloxInstances inst, long node, int depth, StringBuilder sb, ref int count, int maxNodes, int maxDepth)
    {
        if (count++ >= maxNodes || depth > maxDepth) return;
        string cls = inst.GetClassName(node);
        sb.Append(' ', depth * 2).Append(inst.GetName(node)).Append(" [").Append(cls).Append(']');
        if (cls.Contains("Text") || cls.Contains("Button") || cls.Contains("Image") || cls.Contains("Frame") || cls.Contains("Label"))
        {
            if (inst.GetGuiVisible(node) is bool v) sb.Append(v ? " visible" : " hidden");
            string text = inst.GetGuiText(node);
            if (text.Length > 0) sb.Append(" text=\"").Append(Shorten(text)).Append('"');
            if (inst.TryGetGuiRect(node, out var r))
                sb.Append(string.Format(CultureInfo.InvariantCulture, " rect=({0:0},{1:0} {2:0}x{3:0})", r.X, r.Y, r.W, r.H));
            if (inst.TryGetUDim2(node, "GuiObject.Position", out var p) && inst.TryGetUDim2(node, "GuiObject.Size", out var sz))
                sb.Append(string.Format(CultureInfo.InvariantCulture, " pos=({0:0.###},{1},{2:0.###},{3}) size=({4:0.###},{5},{6:0.###},{7})",
                    p.XScale, p.XOffset, p.YScale, p.YOffset, sz.XScale, sz.XOffset, sz.YScale, sz.YOffset));
        }
        else if (cls == "ProximityPrompt")
        {
            sb.Append(" action=\"").Append(inst.GetPromptActionText(node)).Append('"');
            sb.Append(" object=\"").Append(inst.GetPromptObjectText(node)).Append('"');
        }
        sb.AppendLine();
        foreach (long c in inst.GetChildren(node))
        {
            if (count >= maxNodes) return;
            Walk(inst, c, depth + 1, sb, ref count, maxNodes, maxDepth);
        }
    }

    private static string Shorten(string s)
    {
        s = s.Replace("\n", "\\n").Replace("\r", "");
        return s.Length <= 80 ? s : s[..80] + "…";
    }
}
