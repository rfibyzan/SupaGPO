using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SupaGPO.Core.Overlay;
using SupaGPO.Core.Settings;
using SupaGPO.Presentation.ViewModels;
using PixelRect = SupaGPO.Core.Overlay.PixelRect;

namespace SupaGPO.Presentation.Views;

/// <summary>
/// Full-screen drag-to-place mode for the overlay on Roblox's monitor. Done saves the snapped placement;
/// Esc, closing, or fishing starting leaves the old one.
/// </summary>
public partial class OverlayAdjustWindow : Window
{
    private readonly PixelRect _area;          // working area, physical pixels
    private readonly DispatcherTimer _timer;
    private Point? _grab;                      // pointer offset inside the copy while dragging
    private bool _closing;

    public OverlayCardViewModel Card { get; } = new();

    public OverlayAdjustWindow() : this(new PixelRect(0, 0, 1280, 720)) { }   // designer

    public OverlayAdjustWindow(PixelRect area)
    {
        _area = area;
        InitializeComponent();
        DataContext = Card;
        Position = new PixelPoint(area.X, area.Y);

        Copy.PointerPressed += OnPressed;
        Copy.PointerMoved += OnMoved;
        Copy.PointerReleased += (_, e) => { _grab = null; e.Pointer.Capture(null); };
        Toolbar.SizeChanged += (_, _) => PlaceToolbar();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => Card.Refresh();
        App.Host.Macro.RunningChanged += OnRunningChanged;
    }

    private double Scale => RenderScaling;
    private double AreaW => _area.Width / Scale;
    private double AreaH => _area.Height / Scale;

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        // Size in DIPs only after the window knows its monitor's scaling.
        Width = AreaW;
        Height = AreaH;
        Position = new PixelPoint(_area.X, _area.Y);
        LayoutGuides();
        Card.Refresh();
        _timer.Start();
        Dispatcher.UIThread.Post(() => { MoveTo(App.Host.OverlayPlacement); Activate(); Focus(); }, DispatcherPriority.Loaded);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); return; }
        base.OnKeyDown(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closing = true;
        _timer.Stop();
        App.Host.Macro.RunningChanged -= OnRunningChanged;
        base.OnClosed(e);
    }

    /// <summary>Fishing started (hotkey) while placing: leave without saving.</summary>
    private void OnRunningChanged(bool running)
    {
        if (running) Dispatcher.UIThread.Post(() => { if (!_closing) Close(); });
    }

    private void LayoutGuides()
    {
        double w = AreaW, h = AreaH;
        SetLine("V1", w / 3, 0, w / 3, h);
        SetLine("V2", 2 * w / 3, 0, 2 * w / 3, h);
        SetLine("H1", 0, h / 3, w, h / 3);
        SetLine("H2", 0, 2 * h / 3, w, 2 * h / 3);
        PlaceToolbar();
    }

    /// <summary>Bottom center; re-run on size changes because the buttons' templates apply after the first measure.</summary>
    private void PlaceToolbar()
    {
        var bar = Toolbar;
        var size = bar.Bounds.Size;
        if (size.Width <= 0) { bar.Measure(Size.Infinity); size = bar.DesiredSize; }
        Canvas.SetLeft(bar, (AreaW - size.Width) / 2);
        Canvas.SetTop(bar, AreaH - size.Height - 48);
    }

    private void SetLine(string name, double x1, double y1, double x2, double y2)
    {
        var line = this.FindControl<Avalonia.Controls.Shapes.Line>(name)!;
        line.StartPoint = new Point(x1, y1);
        line.EndPoint = new Point(x2, y2);
    }

    private (int W, int H) CopySizePx()
    {
        var size = Copy.Bounds.Size;
        if (size.Width <= 0) { Copy.Measure(Size.Infinity); size = Copy.DesiredSize; }
        return ((int)Math.Ceiling(size.Width * Scale), (int)Math.Ceiling(size.Height * Scale));
    }

    /// <summary>Puts the copy where <paramref name="placement"/> would put the overlay.</summary>
    private void MoveTo(OverlayPlacement placement)
    {
        var (w, h) = CopySizePx();
        var (x, y) = placement.TopLeft(_area, w, h);
        SetCopy((x - _area.X) / Scale, (y - _area.Y) / Scale);
    }

    private void SetCopy(double left, double top)
    {
        var (w, h) = CopySizePx();
        left = Math.Clamp(left, 0, Math.Max(0, AreaW - w / Scale));
        top = Math.Clamp(top, 0, Math.Max(0, AreaH - h / Scale));
        Canvas.SetLeft(Copy, left);
        Canvas.SetTop(Copy, top);
        ShowSnap();
    }

    private OverlayPlacement Snapped()
    {
        var (w, h) = CopySizePx();
        int left = _area.X + (int)Math.Round(Canvas.GetLeft(Copy) * Scale);
        int top = _area.Y + (int)Math.Round(Canvas.GetTop(Copy) * Scale);
        return OverlayPlacement.Snap(_area, w, h, left, top);
    }

    /// <summary>Highlights the zone the copy would snap to and names it in the toolbar.</summary>
    private void ShowSnap()
    {
        var anchor = Snapped().Anchor;
        int col = (int)anchor % 3, row = (int)anchor / 3;
        var zone = Zone;
        double zw = AreaW / 3, zh = AreaH / 3;
        zone.Width = zw - 16;
        zone.Height = zh - 16;
        Canvas.SetLeft(zone, col * zw + 8);
        Canvas.SetTop(zone, row * zh + 8);
        SnapText.Text = $"Snaps to: {SettingsSummary.AnchorName(anchor)}";
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(Copy).Properties.IsLeftButtonPressed) return;
        _grab = e.GetPosition(Copy);
        e.Pointer.Capture(Copy);
        e.Handled = true;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_grab is not { } grab) return;
        var p = e.GetPosition(Surface);
        SetCopy(p.X - grab.X, p.Y - grab.Y);
    }

    private void OnReset(object? sender, RoutedEventArgs e) => MoveTo(OverlayPlacement.Default);

    private void OnDone(object? sender, RoutedEventArgs e)
    {
        App.Host.OverlayPlacement = Snapped();
        Close();
    }
}
