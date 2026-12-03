using System.Globalization;
using SupaGPO.Core.Fishing;

namespace SupaGPO.Presentation.ViewModels;

/// <summary>What the in-game overlay card shows; shared by the overlay and its drag-to-place copy.</summary>
public sealed class OverlayCardViewModel : ObservableObject
{
    private readonly RuntimeHost _host = App.Host;

    public bool Running => _host.Macro.Running;
    public string Status => _host.Macro.StatusText;

    public bool Reeling => Running && _host.Macro.Phase == FishingPhase.Reel;
    public double Progress => Reeling ? Math.Clamp(_host.Macro.LastProgress * 100, 0, 100) : 0;
    public string ProgressText => $"{Progress:0}%";

    /// <summary>"00:12:30 · 24 catches · Legendary bait 287".</summary>
    public string Session
    {
        get
        {
            int n = _host.Macro.Minigames;
            string text = $"{_host.Macro.Elapsed.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)} · {n} {(n == 1 ? "catch" : "catches")}";
            var (label, count) = _host.BaitTile();
            return count is int c ? $"{text} · {label} {c}" : text;
        }
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Running));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Reeling));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(Session));
    }
}
