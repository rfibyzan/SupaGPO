using System.Globalization;
using SupaGPO.Core.Diagnostics;
using SupaGPO.Core.Roblox;

namespace SupaGPO.Core.Fishing;

/// <summary>
/// One read of GPO's fishing minigame UI. <see cref="Active"/> = the minigame is on screen and its
/// geometry was read; positions are UDim2 Y scales (0 = top) as the game stores them.
/// </summary>
public sealed record FishingUiReading(bool Active, long Bill, float PlayerY, float GoalY, float PlayerHeight, bool HasUi = true)
{
    /// <summary>FishingUIBill exists but no minigame is running.</summary>
    public static FishingUiReading Inactive { get; } = new(false, 0, 0, 0, 0);

    /// <summary>No FishingUIBill under PlayerGui.</summary>
    public static FishingUiReading Missing { get; } = new(false, 0, 0, 0, 0, HasUi: false);

    /// <summary>Controller input: positions flipped so 1 is the top of the bar.</summary>
    public VisualReelMetrics Metrics => new(1 - GoalY, 1 - PlayerY, PlayerHeight);
}

/// <summary>
/// Port of the original <c>ReadFishing</c> (0x14050DD70): PlayerGui → FishingUIBill → Frame (Visible)
/// → InfoText / Player / Goal. The minigame is over when InfoText is visible and reads
/// "Fishing completed". Player and Goal are read from GuiObject.Position, Player height from
/// GuiObject.Size; the original rejects scales outside 0..1 and any non-zero Y offset.
/// </summary>
public sealed class FishingUiReader(RobloxInstances inst, Func<long> localPlayer)
{
    private long _playerGui, _bill, _frame, _info, _player, _goal;

    /// <summary>Why the last read was unreadable; null after a good read.</summary>
    public string? LastFailure { get; private set; }

    /// <summary>Cached FindFirstChild: the cached child is kept while its Parent is still <paramref name="parent"/>.</summary>
    private long Child(ref long cache, long parent, string name)
    {
        if (parent == 0) return cache = 0;
        if (cache != 0 && inst.GetParent(cache) == parent) return cache;
        return cache = inst.FindChild(parent, name);
    }

    /// <summary>Returns the current reading, or null when the geometry is unreadable (original: "Fishing geometry unavailable").</summary>
    public FishingUiReading? Read()
    {
        long lp = localPlayer();
        if (lp == 0) return Fail("LocalPlayer not found");
        long playerGui = Child(ref _playerGui, lp, "PlayerGui");
        long bill = Child(ref _bill, playerGui, "FishingUIBill");
        if (bill == 0) return FishingUiReading.Missing;

        long frame = Child(ref _frame, bill, "Frame");
        if (frame == 0 || inst.GetGuiVisible(frame) != true) return FishingUiReading.Inactive;

        long info = Child(ref _info, frame, "InfoText");
        if (info != 0 && inst.GetGuiVisible(info) == true && IsCompletedText(inst.GetGuiText(info)))
            return FishingUiReading.Inactive;

        long player = Child(ref _player, frame, "Player");
        long goal = Child(ref _goal, frame, "Goal");
        if (!inst.TryGetUDim2(player, "GuiObject.Position", out var pPos)
            || !inst.TryGetUDim2(goal, "GuiObject.Position", out var gPos)
            || !inst.TryGetUDim2(player, "GuiObject.Size", out var pSize))
            return Fail($"Player or Goal not readable (Player {(player != 0 ? "found" : "missing")}, Goal {(goal != 0 ? "found" : "missing")})");

        string values = string.Create(CultureInfo.InvariantCulture,
            $"player {pPos.YScale}+{pPos.YOffset}, goal {gPos.YScale}+{gPos.YOffset}, height {pSize.YScale}+{pSize.YOffset}");
        if (!float.IsFinite(pPos.YScale + gPos.YScale + pSize.YScale)) return Fail($"not a number ({values})");
        if (pPos.YScale is < 0 or > 1 || gPos.YScale is < 0 or > 1 || pSize.YScale is <= 0 or > 1) return Fail($"out of range ({values})");
        if (pPos.YOffset != 0 || gPos.YOffset != 0 || pSize.YOffset != 0) return Fail($"pixel offset set ({values})");
        LastFailure = null;
        return new FishingUiReading(true, bill, pPos.YScale, gPos.YScale, pSize.YScale);
    }

    /// <summary>
    /// An unreadable minigame: logs why (once per reason) and drops every cached child, so the next read finds the
    /// UI again instead of re-reading an element GPO has since replaced.
    /// </summary>
    private FishingUiReading? Fail(string why)
    {
        if (why != LastFailure) AppLog.Line($"Fishing reader: minigame unreadable · {why}");
        LastFailure = why;
        _playerGui = _bill = _frame = _info = _player = _goal = 0;
        return null;
    }

    /// <summary>0x14050E3B0: trimmed text, end-trimmed of '.', '!', '…', equals "Fishing completed" or "fishing complete" (any case).</summary>
    public static bool IsCompletedText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        string t = text.Trim().TrimEnd('.', '!', '…');
        return t.Equals("Fishing completed", StringComparison.OrdinalIgnoreCase)
            || t.Equals("fishing complete", StringComparison.OrdinalIgnoreCase);
    }
}
