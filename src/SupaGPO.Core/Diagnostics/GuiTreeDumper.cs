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
