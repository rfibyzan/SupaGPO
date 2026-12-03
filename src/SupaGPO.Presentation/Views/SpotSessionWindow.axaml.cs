using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using SupaGPO.Core.Fishing;
using OverlayRect = SupaGPO.Core.Overlay.PixelRect;

namespace SupaGPO.Presentation.Views;

/// <summary>
/// The fishing spot session layer over Roblox's client area. It catches the mouse only when the player is meant to
/// click or drag (tap the water, move the circle) and lets everything through while SupaGPO walks, turns the camera
/// or test casts. Points are saved as fractions of the client area, so they survive a moved or resized window.
/// </summary>
public partial class SpotSessionWindow : Window
{
    private enum Mode { None, Save, Ready, Adjust, Testing, Failed }

    private static readonly string[] ReadySteps = { "Walking to the fishing spot", "Turning the camera", "Facing the water" };

    private readonly RuntimeHost _host = App.Host;
    private readonly OverlayRect _client;     // physical pixels
    private readonly SpotSessionBar _bar;
    private Mode _mode;
    private bool _circlePlaced, _dragging;
    private (double U, double V) _circle, _saved;

    public SpotSessionWindow() : this(new OverlayRect(0, 0, 1280, 720)) { }   // designer

    public SpotSessionWindow(OverlayRect client)
    {
        _client = client;
        InitializeComponent();
        Position = new PixelPoint(client.X, client.Y);
        _bar = new SpotSessionBar(client);
        _bar.Cancel += () => _host.EndSpotSession();
        _bar.Save += () => _host.EndSpotSession(save: true, _circle.U, _circle.V);
        _bar.TestCast += () => _host.TestCastSpot(_circle.U, _circle.V);

        Surface.PointerMoved += OnSurfaceMoved;
        Surface.PointerPressed += OnSurfacePressed;
        Circle.PointerPressed += OnCirclePressed;
        Circle.PointerMoved += OnCircleMoved;
        Circle.PointerReleased += (_, e) => { _dragging = false; e.Pointer.Capture(null); };
        Card.SizeChanged += (_, _) => PlaceCard();
    }

    private double Scale => RenderScaling;

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        // Size in DIPs only after the window knows its monitor's scaling.
        Width = _client.Width / Scale;
        Height = _client.Height / Scale;
        Position = new PixelPoint(_client.X, _client.Y);
        SetExStyle(wsExLayered, true);
        _bar.Show(this);   // owned: always above the layer, even after the layer is clicked
        Sync();
    }

    protected override void OnClosed(EventArgs e)
    {
        _bar.Close();
        _host.EndSpotSession();   // closed some other way (Alt+F4): nothing is saved
        base.OnClosed(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; _host.EndSpotSession(); return; }
        base.OnKeyDown(e);
    }

    /// <summary>Follows the session: called on the UI thread whenever it opens a step or changes its status.</summary>
    public void Sync()
    {
        var edit = _host.SpotEdit;
        var mode = _host.SpotSession switch
        {
            SpotSessionKind.Save => Mode.Save,
            SpotSessionKind.Edit => edit.State switch
            {
                SpotEditState.Adjust => Mode.Adjust,
                SpotEditState.Failed => Mode.Failed,
                SpotEditState.TestCamera or SpotEditState.TestFacing or SpotEditState.TestAim or SpotEditState.TestCast
                    or SpotEditState.TestWatch or SpotEditState.TestReelIn or SpotEditState.TestPutAway => Mode.Testing,
                _ => Mode.Ready,
            },
            _ => Mode.None,
        };
        if (mode == Mode.None) return;

        bool catches = mode is Mode.Save or Mode.Adjust;
        SetClickThrough(!catches);
        Card.IsVisible = mode is Mode.Save or Mode.Ready or Mode.Failed;
        PointerRing.IsVisible = false;
        Cursor = mode == Mode.Save ? new Cursor(StandardCursorType.Cross) : Cursor.Default;

        switch (mode)
        {
            case Mode.Save:
                ShowCard("Tap the water", "Click where your line should land. Position, facing and camera are saved with it.");
                _bar.Set("Save fishing spot", "Esc or Cancel keeps the old spot", testCast: false, save: false);
                break;
            case Mode.Ready:
                ShowCard("Getting your spot ready", "", ReadyStep(edit.State));
                _bar.Set("Edit fishing spot", "Hands off the mouse and keys for a moment", testCast: false, save: false);
                break;
            case Mode.Failed:
                ShowCard("Could not get your spot ready", edit.Error ?? edit.Status);
                _bar.Set("Edit fishing spot", "Cancel, then try Edit again", testCast: false, save: false);
                break;
            case Mode.Adjust:
                _bar.Set("Drag the circle onto the water", edit.Status, testCast: true, save: true);
                break;
            case Mode.Testing:
                _bar.Set("Test cast", edit.Status, testCast: false, save: false);
                break;
        }

        if (mode == Mode.Adjust && !_circlePlaced && _host.Settings.FishingSetup is { } spot)
        {
            _saved = _circle = (spot.CursorU, spot.CursorV);
            _circlePlaced = true;
        }
        bool showCircle = (mode is Mode.Adjust or Mode.Testing) && _circlePlaced;
        Circle.IsVisible = showCircle;
        DragTip.IsVisible = showCircle && mode == Mode.Adjust;
        PlaceCircle(showCircle);

        if (catches && _mode != mode) { Activate(); Focus(); }
        _mode = mode;
    }

    private static int ReadyStep(SpotEditState state) => state switch
    {
        SpotEditState.Camera => 1,
        SpotEditState.Facing => 2,
        _ => 0,
    };

    private void ShowCard(string title, string body, int? step = null)
    {
        CardTitle.Text = title;
        CardBody.Text = body;
        CardBody.IsVisible = body.Length > 0;
        CardTitle.HorizontalAlignment = CardBody.HorizontalAlignment =
            step is null ? Avalonia.Layout.HorizontalAlignment.Center : Avalonia.Layout.HorizontalAlignment.Left;
        Steps.Children.Clear();
        Steps.IsVisible = step is not null;
        if (step is int current)
            for (int i = 0; i < ReadySteps.Length; i++)
                Steps.Children.Add(StepRow(ReadySteps[i], i < current, i == current));
        PlaceCard();
    }

    private static Control StepRow(string text, bool done, bool current)
    {
        var mark = new Ellipse
        {
            Width = 8, Height = 8, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Fill = current || done ? Brushes.White : null,
            Stroke = current || done ? null : new SolidColorBrush(Color.Parse("#A1A1AA")), StrokeThickness = 1,
            Opacity = done ? 0.5 : 1,
        };
        var label = new TextBlock
        {
            Text = text, FontSize = 13,
            Foreground = new SolidColorBrush(Color.Parse(current ? "#FAFAFA" : "#A1A1AA")),
        };
        return new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, Children = { mark, label } };
    }

    private void PlaceCard()
    {
        var size = Card.Bounds.Size;
        if (size.Width <= 0) { Card.Measure(Size.Infinity); size = Card.DesiredSize; }
        Canvas.SetLeft(Card, (Bounds.Width - size.Width) / 2);
        Canvas.SetTop(Card, Math.Max(24, Bounds.Height * 0.15));
    }

    private Point ToDip((double U, double V) p) => new(p.U * _client.Width / Scale, p.V * _client.Height / Scale);

    /// <summary>A point in this window as a fraction of Roblox's client area (screen pixels, so any DPI works).</summary>
    private (double U, double V) ToUv(Point p)
    {
        var screen = this.PointToScreen(p);
        return (Math.Clamp((screen.X - _client.X) / (double)_client.Width, 0, 1),
                Math.Clamp((screen.Y - _client.Y) / (double)_client.Height, 0, 1));
    }

    private void PlaceCircle(bool visible)
    {
        var c = ToDip(_circle);
        Canvas.SetLeft(Circle, c.X - Circle.Width / 2);
        Canvas.SetTop(Circle, c.Y - Circle.Height / 2);
        Canvas.SetLeft(DragTip, c.X - 18);
        Canvas.SetTop(DragTip, c.Y + Circle.Height / 2 + 8);

        var old = ToDip(_saved);
        bool moved = visible && Point.Distance(c, old) > 4;
        OldRing.IsVisible = Link.IsVisible = moved;
        Canvas.SetLeft(OldRing, old.X - OldRing.Width / 2);
        Canvas.SetTop(OldRing, old.Y - OldRing.Height / 2);
        Link.StartPoint = old;
        Link.EndPoint = c;
    }

    private void OnSurfaceMoved(object? sender, PointerEventArgs e)
    {
        if (_mode != Mode.Save) return;
        var p = e.GetPosition(Surface);
        PointerRing.IsVisible = true;
        Canvas.SetLeft(PointerRing, p.X - PointerRing.Width / 2);
        Canvas.SetTop(PointerRing, p.Y - PointerRing.Height / 2);
    }

    private void OnSurfacePressed(object? sender, PointerPressedEventArgs e)
    {
        if (_mode != Mode.Save || !e.GetCurrentPoint(Surface).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        var (u, v) = ToUv(e.GetPosition(this));
        _host.EndSpotSession(save: true, u, v);
    }

    private void OnCirclePressed(object? sender, PointerPressedEventArgs e)
    {
        if (_mode != Mode.Adjust || !e.GetCurrentPoint(Circle).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        e.Pointer.Capture(Circle);
        e.Handled = true;
    }

    private void OnCircleMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging) return;
        _circle = ToUv(e.GetPosition(this));
        PlaceCircle(true);
    }

    private const int gwlExStyle = -20, wsExLayered = 0x00080000;
    private const int wsExTransparent = 0x00000020, wsExNoActivate = 0x08000000;

    /// <summary>Click-through: mouse and keys go to Roblox, and the layer never takes focus.</summary>
    private void SetClickThrough(bool on) => SetExStyle(wsExTransparent | wsExNoActivate, on);

    private void SetExStyle(int bits, bool on)
    {
        nint handle = TryGetPlatformHandle()?.Handle ?? 0;
        if (handle == 0) return;
        int style = GetWindowLong(handle, gwlExStyle);
        int next = on ? style | bits : style & ~bits;
        if (next != style) SetWindowLong(handle, gwlExStyle, next);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);
}
