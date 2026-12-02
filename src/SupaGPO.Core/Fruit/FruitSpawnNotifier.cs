using System.Net;
using System.Text.RegularExpressions;
using SupaGPO.Core.Roblox;

namespace SupaGPO.Core.Fruit;

/// <summary>A game notification that names a spawned fruit, e.g. "&lt;b&gt;Mera&lt;/b&gt; has spawned at Shell Town".</summary>
public sealed record FruitSpawn(string Fruit, string? Location, string Text)
{
    public string Key => $"{Fruit.ToLowerInvariant()}|{Location?.ToLowerInvariant()}";
    public override string ToString() => Location is null ? $"{Fruit} spawned" : $"{Fruit} spawned at {Location}";
}

/// <summary>
/// Parses GPO spawn notifications with the patterns from the original payload:
/// spawned = <c>\b(?:has\s+(?:just\s+)?spawned|spawned\s+(?:at|on|in|near))\b</c>,
/// rejected when <c>\b(?:not|never|will|despawned)\b</c> appears ("False fruit spawn").
/// Only notices that name the fruit count; "A fruit has spawned at …" is ignored.
/// </summary>
public static partial class FruitSpawnNoticeParser
{
    [GeneratedRegex(@"\b(?:has\s+(?:just\s+)?spawned|spawned\s+(?:at|on|in|near))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Spawned();

    [GeneratedRegex(@"\b(?:not|never|will|despawned)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Negative();

    [GeneratedRegex(@"spawned\s+(?:at|on|in|near)\s+(?<loc>[^.!?\n]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Where();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^(?:a|an|the)\s+|\s+(?:devil\s+)?fruit$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NameNoise();

    public const int MaxNameLength = 32;

    /// <summary>Removes Roblox rich-text tags and entities.</summary>
    public static string StripRichText(string text) =>
        Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(text, "")), " ").Trim();

    public static FruitSpawn? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string plain = StripRichText(text);
        var m = Spawned().Match(plain);
        if (!m.Success || Negative().IsMatch(plain)) return null;

        string name = plain[..m.Index];
        int cut = name.LastIndexOfAny(['.', '!', '?', ':', ']', '|', ',']);
        if (cut >= 0) name = name[(cut + 1)..];
        name = NameNoise().Replace(name.Trim(), "").Trim();
        if (name.Length == 0 || name.Length > MaxNameLength || name.Equals("fruit", StringComparison.OrdinalIgnoreCase))
            return null;

        string? location = null;
        var w = Where().Match(plain);
        if (w.Success)
        {
            location = w.Groups["loc"].Value.Trim().TrimEnd('…', ' ');
            if (location.Length == 0) location = null;
        }
        return new FruitSpawn(name, location, plain);
    }
}

/// <summary>
/// De-duplicates spawn notices. Notices already on screen at the first scan are treated as a
/// startup replay and not reported. A spawn seen again within <see cref="Window"/> of its last
/// sighting is suppressed (notification labels stay visible for several polls).
/// </summary>
public sealed class FruitSpawnTracker(TimeSpan? window = null)
{
    private readonly Dictionary<string, long> _lastSeen = new();
    private bool _primed;

    public TimeSpan Window { get; } = window ?? TimeSpan.FromMinutes(5);

    public void Reset()
    {
        _lastSeen.Clear();
        _primed = false;
    }

    public IReadOnlyList<FruitSpawn> Observe(IEnumerable<string> texts, long nowMs)
    {
        var fresh = new List<FruitSpawn>();
        var batch = new HashSet<string>();
        foreach (string t in texts)
        {
            if (FruitSpawnNoticeParser.Parse(t) is not { } spawn || !batch.Add(spawn.Key)) continue;
            bool suppressed = _lastSeen.TryGetValue(spawn.Key, out long last) && nowMs - last < (long)Window.TotalMilliseconds;
            _lastSeen[spawn.Key] = nowMs;
            if (_primed && !suppressed) fresh.Add(spawn);
        }
        _primed = true;
        return fresh;
    }
}

/// <summary>
/// Original FruitSpawnNotifier: watches text GUI under the local PlayerGui for spawn notices
/// and reports each new named fruit once. Pure memory reads; no input is sent.
/// </summary>
public sealed class FruitSpawnNotifier(RobloxInstances inst, Func<long> localPlayer, FruitSpawnTracker? tracker = null)
{
    public const int MaxNodes = 6000;
    private readonly FruitSpawnTracker _tracker = tracker ?? new FruitSpawnTracker();
    private long _player;

    /// <summary>Scans once; returns spawns that are new since the previous scan.</summary>
    public IReadOnlyList<FruitSpawn> Poll(long nowMs)
    {
        long lp = localPlayer();
        if (lp == 0) return [];
        if (lp != _player)
        {
            _player = lp;      // new session or rejoin: whatever is on screen now is a replay
            _tracker.Reset();
        }
        long gui = inst.FindChildOfClass(lp, "PlayerGui");
        if (gui == 0) return [];
        return _tracker.Observe(CollectSpawnTexts(gui), nowMs);
    }

    private List<string> CollectSpawnTexts(long root)
    {
        var texts = new List<string>();
        var queue = new Queue<long>();
        queue.Enqueue(root);
        int visited = 0;
        while (queue.Count > 0 && visited++ < MaxNodes)
        {
            long node = queue.Dequeue();
            string cls = inst.GetClassName(node);
            if (cls is "TextLabel" or "TextButton")
            {
                string text = inst.GetGuiText(node);
                if (text.Contains("spawn", StringComparison.OrdinalIgnoreCase) && inst.IsGuiShown(node) != false)
                    texts.Add(text);
            }
            foreach (long child in inst.GetChildren(node)) queue.Enqueue(child);
        }
        return texts;
    }
}
