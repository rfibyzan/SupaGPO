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
        HookHelpButtons();
    }

    /// <summary>
    /// A "?" button (class help) shows its tip on click and on keyboard focus too, not only on hover, so the
    /// explanation is reachable without a mouse.
    /// </summary>
    private static void HookHelpButtons()
    {
        static bool IsHelp(Avalonia.Controls.Button b) => b.Classes.Contains("help");
        Avalonia.Controls.Button.ClickEvent.AddClassHandler<Avalonia.Controls.Button>((b, _) =>
        {
            if (IsHelp(b)) Avalonia.Controls.ToolTip.SetIsOpen(b, true);
        });
        Avalonia.Input.InputElement.GotFocusEvent.AddClassHandler<Avalonia.Controls.Button>((b, e) =>
        {
            if (IsHelp(b) && e.NavigationMethod == Avalonia.Input.NavigationMethod.Tab) Avalonia.Controls.ToolTip.SetIsOpen(b, true);
        });
        Avalonia.Input.InputElement.LostFocusEvent.AddClassHandler<Avalonia.Controls.Button>((b, _) =>
        {
            if (IsHelp(b)) Avalonia.Controls.ToolTip.SetIsOpen(b, false);
        });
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
