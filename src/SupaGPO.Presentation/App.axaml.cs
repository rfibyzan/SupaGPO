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
        HookNumberBoxes();
    }

    /// <summary>
    /// A number box drops a typed value outside its range and goes back to the old one. While the typed value is out
    /// of range a tip under the box says the range, so that change is not a surprise.
    /// </summary>
    private static void HookNumberBoxes()
    {
        Avalonia.Controls.TextBox.TextChangedEvent.AddClassHandler<Avalonia.Controls.TextBox>((tb, _) =>
        {
            if (tb.TemplatedParent is not Avalonia.Controls.NumericUpDown box || !tb.IsFocused) return;
            var format = box.NumberFormat ?? System.Globalization.CultureInfo.CurrentCulture.NumberFormat;
            bool outOfRange = !string.IsNullOrWhiteSpace(tb.Text)
                && (!decimal.TryParse(tb.Text, System.Globalization.NumberStyles.Number, format, out decimal v)
                    || v < box.Minimum || v > box.Maximum);
            ShowRange(box, outOfRange);
        });
        Avalonia.Input.InputElement.LostFocusEvent.AddClassHandler<Avalonia.Controls.TextBox>((tb, _) =>
        {
            if (tb.TemplatedParent is Avalonia.Controls.NumericUpDown box) ShowRange(box, false);
        });
    }

    private static void ShowRange(Avalonia.Controls.NumericUpDown box, bool show)
    {
        if (show)
        {
            Avalonia.Controls.ToolTip.SetTip(box, $"Enter a number from {box.Minimum:0} to {box.Maximum:0}");
            Avalonia.Controls.ToolTip.SetPlacement(box, Avalonia.Controls.PlacementMode.Bottom);
            Avalonia.Controls.ToolTip.SetIsOpen(box, true);
        }
        else if (Avalonia.Controls.ToolTip.GetTip(box) is not null)
        {
            Avalonia.Controls.ToolTip.SetIsOpen(box, false);
            Avalonia.Controls.ToolTip.SetTip(box, null);
        }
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
            mainWindow.Closed += (_, _) => { _adjustWindow?.Close(); _spotWindow?.Close(); _overlayWindow.Close(); };
            Host.OverlayVisibilityChanged += visible => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_adjustWindow is not null || _spotWindow is not null) return;   // shown again when they close
                if (visible) _overlayWindow.Show();
                else _overlayWindow.Hide();
            });
            Host.OverlayPlacementChanged += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => _overlayWindow.Place());
            Host.OverlayAdjustRequested += () => Avalonia.Threading.Dispatcher.UIThread.Post(OpenOverlayAdjust);
            Host.SpotSessionChanged += () => Avalonia.Threading.Dispatcher.UIThread.Post(SyncSpotSession);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private Views.OverlayWindow? _overlayWindow;
    private Views.OverlayAdjustWindow? _adjustWindow;
    private Views.SpotSessionWindow? _spotWindow;

    /// <summary>Hides the overlay and opens drag-to-place mode on Roblox's monitor; the overlay comes back when it closes.</summary>
    private void OpenOverlayAdjust()
    {
        if (_overlayWindow is null || Host.Macro.Running || Host.SpotSessionOpen) return;   // never a full-screen catcher while fishing or in a spot session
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

    /// <summary>Opens, updates or closes the fishing spot session layer; the overlay is hidden while it is open.</summary>
    private void SyncSpotSession()
    {
        if (!Host.SpotSessionOpen) { _spotWindow?.Close(); return; }
        if (_spotWindow is not null) { _spotWindow.Sync(); return; }
        if (_overlayWindow is null || Host.RobloxWindowRect is not { } client) { Host.EndSpotSession(); return; }
        _adjustWindow?.Close();
        _overlayWindow.Hide();
        _spotWindow = new Views.SpotSessionWindow(client);
        _spotWindow.Closed += (_, _) =>
        {
            _spotWindow = null;
            if (Host.OverlayVisible) _overlayWindow.Show();
            _overlayWindow.Place();
        };
        _spotWindow.Show();
    }
}
