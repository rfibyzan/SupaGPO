using Avalonia;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Avalonia.Threading;

namespace SupaGPO.Presentation.Views;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _uiRefresh = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public MainWindow()
    {
        InitializeComponent();
        // Refresh status realtime (~4 Hz): sebelumnya Refresh() tak pernah dipanggil,
        // status di halaman diam selamanya.
        _uiRefresh.Tick += (_, _) =>
        {
            if (DataContext is ViewModels.MainWindowViewModel vm)
                vm.RefreshCurrent();
        };
        _uiRefresh.Start();

        this.FindControl<Border>("TitleBar")!.PointerPressed += OnTitleBarPressed;
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        // Presses on the badge or a window button are theirs, not a drag.
        if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        if (e.Source is Visual inBadge && inBadge.FindAncestorOfType<Border>(includeSelf: true) is { Name: "ConnectionBadge" }) return;
        if (e.ClickCount == 2) ToggleMaximize();
        else BeginMoveDrag(e);
    }

    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object? sender, RoutedEventArgs e) => ToggleMaximize();
    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty) ShowWindowState();
    }

    private void ShowWindowState()
    {
        // Can run before InitializeComponent has built the bar.
        if (this.FindControl<Button>("MaximizeButton") is not { } button) return;
        bool maximized = WindowState == WindowState.Maximized;
        this.FindControl<Path>("MaximizeGlyph")!.IsVisible = !maximized;
        this.FindControl<Path>("RestoreGlyph")!.IsVisible = maximized;
        ToolTip.SetTip(button, maximized ? "Restore" : "Maximize");
    }
}
