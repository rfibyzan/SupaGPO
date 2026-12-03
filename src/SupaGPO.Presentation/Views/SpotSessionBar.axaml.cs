using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OverlayRect = SupaGPO.Core.Overlay.PixelRect;

namespace SupaGPO.Presentation.Views;

/// <summary>
/// The fishing spot session's bar, centred at the bottom of Roblox's client area. It never takes focus
/// (WS_EX_NOACTIVATE), so Roblox keeps the keyboard while SupaGPO walks and turns the camera.
/// </summary>
public partial class SpotSessionBar : Window
{
    private readonly OverlayRect _client;

    public event Action? TestCast;
    public event Action? Cancel;
    public event Action? Save;

    public SpotSessionBar() : this(new OverlayRect(0, 0, 1280, 720)) { }   // designer

    public SpotSessionBar(OverlayRect client)
    {
        _client = client;
        InitializeComponent();
        SizeChanged += (_, _) => Place();
    }

    public void Set(string title, string hint, bool testCast, bool save)
    {
        TitleText.Text = title;
        HintText.Text = hint;
        HintText.IsVisible = hint.Length > 0;
        TestCastButton.IsVisible = testCast;
        SaveButton.IsVisible = save;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        MakeNoActivate();
        Place();
    }

    private void Place()
    {
        double s = RenderScaling;
        int w = (int)Math.Ceiling(Bounds.Width * s), h = (int)Math.Ceiling(Bounds.Height * s);
        Position = new PixelPoint(_client.X + (_client.Width - w) / 2, _client.Y + _client.Height - h - (int)(32 * s));
    }

    private void OnTestCast(object? sender, RoutedEventArgs e) => TestCast?.Invoke();
    private void OnCancel(object? sender, RoutedEventArgs e) => Cancel?.Invoke();
    private void OnSave(object? sender, RoutedEventArgs e) => Save?.Invoke();

    private void MakeNoActivate()
    {
        const int gwlExStyle = -20, wsExNoActivate = 0x08000000, wsExToolWindow = 0x00000080;
        nint handle = TryGetPlatformHandle()?.Handle ?? 0;
        if (handle == 0) return;
        SetWindowLong(handle, gwlExStyle, GetWindowLong(handle, gwlExStyle) | wsExNoActivate | wsExToolWindow);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);
}
