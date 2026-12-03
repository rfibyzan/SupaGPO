namespace SupaGPO.Presentation.ViewModels;

/// <summary>
/// Window shell: brand, Roblox connection badge and the four tabs (Home, Automation, Webhooks, Settings).
/// The UI timer calls <see cref="RefreshCurrent"/> about 4 times a second.
/// </summary>
public class MainWindowViewModel : ObservableObject
{
    private int _selectedTabIndex;

    public List<TabViewModel> Tabs { get; } = new()
    {
        new("Home", new HomeViewModel()),
        new("Automation", new AutomationViewModel()),
        new("Webhooks", new WebhookViewModel()),
        new("Settings", new SettingsViewModel()),
    };

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (Set(ref _selectedTabIndex, Math.Clamp(value, 0, Tabs.Count - 1)))
                OnPropertyChanged(nameof(CurrentContent));
        }
    }

    public IPageViewModel CurrentContent => Tabs[SelectedTabIndex].Content;

    private static RuntimeHost Host => App.Host;

    public bool IsConnected => Host.IsAttached && Host.OffsetsMatch != false;
    public bool IsOutdated => Host.IsAttached && Host.OffsetsMatch == false;
    public bool IsOffline => !Host.IsAttached;

    public string ConnectionText => IsOffline ? "Roblox not running" : IsOutdated ? "Update offsets" : "Connected";

    /// <summary>"· Roblox version-a6be0dc9" (shortened), shown after "Connected"; empty otherwise.</summary>
    public string ConnectionDetail => IsConnected && Host.RobloxVersion is { } v ? $"· Roblox {(v.Length > 16 ? v[..16] : v)}" : "";

    public void RefreshCurrent()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(IsOutdated));
        OnPropertyChanged(nameof(IsOffline));
        OnPropertyChanged(nameof(ConnectionText));
        OnPropertyChanged(nameof(ConnectionDetail));
        CurrentContent.Refresh();
    }
}
