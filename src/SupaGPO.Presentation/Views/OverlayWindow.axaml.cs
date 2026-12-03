using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using SupaGPO.Presentation.ViewModels;
using OverlayRect = SupaGPO.Core.Overlay.PixelRect;

namespace SupaGPO.Presentation.Views;

/// <summary>
/// In-game overlay: a small always-on-top, click-through window (WS_EX_TRANSPARENT) that never takes focus.
/// Placed with <see cref="Core.Overlay.OverlayPlacement"/> on the monitor that holds Roblox; refreshed at 4 Hz.
/// </summary>
public partial class OverlayWindow : Window
{
    private readonly DispatcherTimer _timer;
    private int _ticks;

    public OverlayCardViewModel Card { get; } = new();

    public OverlayWindow()
    {
        InitializeComponent();
        DataContext = Card;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) =>
        {
            Card.Refresh();
            if (++_ticks % 8 == 0) Place();   // every 2 s: Roblox may have moved to another monitor
        };
        SizeChanged += (_, _) => Place();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        MakeClickThrough();
        Card.Refresh();
        Place();
        _timer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }

    /// <summary>Moves the overlay to the saved placement on Roblox's monitor.</summary>
    public void Place()
    {
        if (RobloxArea(this) is not { } area) return;
        var (x, y) = App.Host.OverlayPlacement.TopLeft(area, (int)Math.Ceiling(Bounds.Width * RenderScaling),
            (int)Math.Ceiling(Bounds.Height * RenderScaling));
        var target = new PixelPoint(x, y);
        if (Position != target) Position = target;
    }

    /// <summary>
    /// Working area (physical pixels) of the screen that holds the center of Roblox's window;
    /// the primary screen when Roblox is not found.
    /// </summary>
    public static OverlayRect? RobloxArea(TopLevel level)
    {
        var screens = level.Screens;
        if (screens is null) return null;
        var screen = App.Host.RobloxWindowRect is { } r
            ? screens.ScreenFromPoint(new PixelPoint(r.X + r.Width / 2, r.Y + r.Height / 2)) ?? screens.Primary
            : screens.Primary;
        if (screen is null) return null;
        var wa = screen.WorkingArea;
        return new OverlayRect(wa.X, wa.Y, wa.Width, wa.Height);
    }

    private void MakeClickThrough()
    {
        const int gwlExStyle = -20;
        const int wsExLayered = 0x00080000;
        const int wsExTransparent = 0x00000020;
        const int wsExNoActivate = 0x08000000;
        const int wsExToolWindow = 0x00000080;
        nint handle = TryGetPlatformHandle()?.Handle ?? 0;
        if (handle == 0) return;
        int style = GetWindowLong(handle, gwlExStyle);
        SetWindowLong(handle, gwlExStyle,
            style | wsExLayered | wsExTransparent | wsExNoActivate | wsExToolWindow);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);
}
