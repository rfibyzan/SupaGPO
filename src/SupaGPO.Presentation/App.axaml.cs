using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SupaGPO.Presentation.Services;
using SupaGPO.Presentation.ViewModels;
using SupaGPO.Presentation.Views;

namespace SupaGPO.Presentation;

public partial class App : Application
{
    public static RuntimeHost Host { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        AppLog.Install();
        Host = new RuntimeHost();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
            var mainWindow = new MainWindow
            {
                DataContext = new MainWindowViewModel()
            };
            desktop.MainWindow = mainWindow;

            // Overlay in-game: ditampilkan SETELAH jendela utama terbuka (Avalonia menolak
            // Show dengan owner yang belum visible), tanpa owner agar tidak ikut minimize.
            _overlayWindow = new Views.OverlayWindow();
            mainWindow.Opened += (_, _) =>
            {
                if (Host.OverlayVisible)
                    _overlayWindow.Show();
            };
            mainWindow.Closed += (_, _) => { _adjustWindow?.Close(); _overlayWindow.Close(); };
            Host.OverlayVisibilityChanged += visible => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_adjustWindow is not null) return;   // shown again when placing ends
                if (visible) _overlayWindow.Show();
                else _overlayWindow.Hide();
            });
            Host.OverlayPlacementChanged += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => _overlayWindow.Place());
            Host.OverlayAdjustRequested += () => Avalonia.Threading.Dispatcher.UIThread.Post(OpenOverlayAdjust);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private Views.OverlayWindow? _overlayWindow;
    private Views.OverlayAdjustWindow? _adjustWindow;

    /// <summary>Hides the overlay and opens drag-to-place mode on Roblox's monitor; the overlay comes back when it closes.</summary>
    private void OpenOverlayAdjust()
    {
        if (_overlayWindow is null || Host.Macro.Running) return;   // never a full-screen catcher while fishing
        if (_adjustWindow is not null) { _adjustWindow.Activate(); return; }
        if (Views.OverlayWindow.RobloxArea(_overlayWindow) is not { } area) return;
        _overlayWindow.Hide();
        _adjustWindow = new Views.OverlayAdjustWindow(area);
        _adjustWindow.Closed += (_, _) =>
        {
            _adjustWindow = null;
            if (Host.OverlayVisible) _overlayWindow.Show();
            _overlayWindow.Place();
        };
        _adjustWindow.Show();
    }
}
