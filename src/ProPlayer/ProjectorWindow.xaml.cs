using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace ProPlayer;

/// <summary>
/// Borderless fullscreen OBS-style clean video output bound to a secondary display.
/// </summary>
public sealed partial class ProjectorWindow : Window
{
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;

    private const long WS_CAPTION = 0x00C00000L;
    private const long WS_THICKFRAME = 0x00040000L;
    private const long WS_BORDER = 0x00800000L;
    private const long WS_DLGFRAME = 0x00400000L;
    private const long WS_SYSMENU = 0x00080000L;

    private const long WS_EX_DLGMODALFRAME = 0x00000001L;
    private const long WS_EX_WINDOWEDGE = 0x00000100L;
    private const long WS_EX_CLIENTEDGE = 0x00000200L;
    private const long WS_EX_STATICEDGE = 0x00020000L;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;

    private const int DWMWCP_DONOTROUND = 1;
    private const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);

    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly RectInt32 _bounds;

    public SwapChainPanel Panel => ProjectorPanel;
    public string DisplayKey { get; }
    public int ProjectorId { get; set; } = -1;
    public event Action<int, int>? ProjectorResized;

    public ProjectorWindow(DisplayArea display, string displayKey, bool alwaysOnTop = true)
    {
        InitializeComponent();

        _bounds = display.OuterBounds;
        DisplayKey = displayKey;
        Title = "ProPlayer — Проектор";
        AlwaysOnTopItem.IsChecked = alwaysOnTop;

        if (AppWindow.Presenter is OverlappedPresenter op)
        {
            op.SetBorderAndTitleBar(false, false);
            op.IsResizable = false;
            op.IsMaximizable = false;
            op.IsMinimizable = false;
            op.IsAlwaysOnTop = alwaysOnTop;
        }
        AppWindow.MoveAndResize(_bounds);
        ApplyBorderless(alwaysOnTop);

        Activated += OnFirstActivated;
        Root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnRootKeyDown), true);
        ProjectorPanel.SizeChanged += OnPanelSizeChanged;
    }

    public static string GetDisplayKey(DisplayArea area) =>
        $"{area.OuterBounds.X},{area.OuterBounds.Y},{area.OuterBounds.Width}x{area.OuterBounds.Height}";

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= OnFirstActivated;
        ApplyBorderless(AlwaysOnTopItem.IsChecked);
    }

    private void ApplyBorderless(bool alwaysOnTop)
    {
        IntPtr hwnd = WindowNative.GetWindowHandle(this);
        if (hwnd == IntPtr.Zero)
            return;

        // Strip residual Win32 frame/edge style bits that OverlappedPresenter can leave behind.
        long style = GetWindowLongPtrW(hwnd, GWL_STYLE).ToInt64();
        long newStyle = style & ~(WS_CAPTION | WS_THICKFRAME | WS_BORDER | WS_DLGFRAME | WS_SYSMENU);
        if (newStyle != style)
            SetWindowLongPtrW(hwnd, GWL_STYLE, new IntPtr(newStyle));

        long exStyle = GetWindowLongPtrW(hwnd, GWL_EXSTYLE).ToInt64();
        long newExStyle = exStyle & ~(WS_EX_DLGMODALFRAME | WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE | WS_EX_STATICEDGE);
        if (newExStyle != exStyle)
            SetWindowLongPtrW(hwnd, GWL_EXSTYLE, new IntPtr(newExStyle));

        // Suppress DWM rounded corners and 1px border (ignored if unsupported on Win10).
        int darkMode = 1;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        int cornerPref = DWMWCP_DONOTROUND;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        int borderColor = DWMWA_COLOR_NONE;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));

        SetWindowPos(
            hwnd,
            alwaysOnTop ? HWND_TOPMOST : HWND_NOTOPMOST,
            _bounds.X,
            _bounds.Y,
            _bounds.Width,
            _bounds.Height,
            SWP_FRAMECHANGED | SWP_SHOWWINDOW | SWP_NOACTIVATE);
    }

    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnPanelSizeChanged(object sender, SizeChangedEventArgs e)
    {
        int pixelW = (int)Math.Round(ProjectorPanel.ActualWidth * ProjectorPanel.CompositionScaleX);
        int pixelH = (int)Math.Round(ProjectorPanel.ActualHeight * ProjectorPanel.CompositionScaleY);
        if (pixelW > 0 && pixelH > 0)
            ProjectorResized?.Invoke(pixelW, pixelH);
    }

    private void OnAlwaysOnTopClick(object sender, RoutedEventArgs e)
    {
        if (AppWindow.Presenter is OverlappedPresenter op)
            op.IsAlwaysOnTop = AlwaysOnTopItem.IsChecked;
        ApplyBorderless(AlwaysOnTopItem.IsChecked);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
