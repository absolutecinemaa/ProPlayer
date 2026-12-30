using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ProPlayer.Rendering;

/// <summary>
/// Custom translucent dark acrylic backdrop that keeps its frosted desktop blur active
/// even when unfocused:
/// - Windows 11 (22000+): DesktopAcrylicController with Thin/Default translucent dark tint.
/// - Windows 10 (&lt;22000): clears WinUI's opaque XAML backplate to transparent so native
///   DWM acrylic (WindowBlur.EnableAcrylic) blurs the desktop cleanly behind the window.
/// </summary>
internal sealed class FrostedAcrylicBackdrop : SystemBackdrop
{
    private readonly IntPtr _hwnd;
    private DesktopAcrylicController? _controller;
    private SystemBackdropConfiguration? _config;
    private Windows.UI.Composition.Compositor? _wuiCompositor;
    private Windows.UI.Composition.CompositionColorBrush? _transparentBrush;

    public FrostedAcrylicBackdrop(IntPtr hwnd)
    {
        _hwnd = hwnd;
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);

        int build = Environment.OSVersion.Version.Build;
        if (DesktopAcrylicController.IsSupported())
        {
            _config = new SystemBackdropConfiguration
            {
                IsInputActive = true,
                Theme = SystemBackdropTheme.Dark,
            };

            _controller = new DesktopAcrylicController
            {
                Kind = build >= 22621 ? DesktopAcrylicKind.Thin : DesktopAcrylicKind.Default,
                TintColor = Color.FromArgb(255, 12, 14, 20),
                TintOpacity = 0.14f,
                LuminosityOpacity = 0.40f,
                FallbackColor = Color.FromArgb(255, 16, 18, 25),
            };

            _controller.SetSystemBackdropConfiguration(_config);
            _controller.AddSystemBackdropTarget(connectedTarget);
        }
        else if (_hwnd != IntPtr.Zero)
        {
            WindowBlur.EnableAcrylic(_hwnd, a: 0x7A, r: 0x0C, g: 0x0E, b: 0x14);
        }
    }

    protected override void OnDefaultSystemBackdropConfigurationChanged(
        ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        // Keep desktop acrylic permanently active (never fall back to opaque black on focus/state changes).
        if (_config is not null && _controller is not null)
        {
            _config.IsInputActive = true;
            _config.Theme = SystemBackdropTheme.Dark;
            _controller.SetSystemBackdropConfiguration(_config);
        }
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        base.OnTargetDisconnected(disconnectedTarget);
        if (_controller is not null)
        {
            _controller.RemoveSystemBackdropTarget(disconnectedTarget);
            _controller.Dispose();
            _controller = null;
        }
        if (_transparentBrush is not null)
        {
            disconnectedTarget.SystemBackdrop = null;
            _transparentBrush.Dispose();
            _transparentBrush = null;
        }
        _wuiCompositor?.Dispose();
        _wuiCompositor = null;
        _config = null;
    }
}
