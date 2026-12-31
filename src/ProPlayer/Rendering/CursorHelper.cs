using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using ProPlayer.Media;
using WinRT;

namespace ProPlayer.Rendering;

/// <summary>
/// WinUI 3 cursor utility.
/// WinUI 3's InputPointerSource overrides Win32 WM_SETCURSOR / ShowCursor, so the reliable way
/// to hide the cursor over a UIElement subtree is assigning a transparent HCURSOR wrapped as
/// Microsoft.UI.Input.InputCursor via IInputCursorStaticsInterop::CreateFromHCursor to ProtectedCursor.
/// </summary>
internal static class CursorHelper
{
    private static readonly Guid IInputCursorStaticsInteropIid = new("ac6f5065-90c4-46ce-beb7-05e138e54117");

    private static readonly PropertyInfo? ProtectedCursorProp =
        typeof(UIElement).GetProperty("ProtectedCursor", BindingFlags.Instance | BindingFlags.NonPublic);

    private static IntPtr _transparentHCursor;
    private static InputCursor? _transparentCursor;
    private static InputCursor? _arrowCursor;
    private static bool _transparentInitAttempted;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateCursor(
        IntPtr hInst, int xHotSpot, int yHotSpot,
        int nWidth, int nHeight, byte[] pvANDPlane, byte[] pvXORPlane);

    public static InputCursor ArrowCursor =>
        _arrowCursor ??= InputSystemCursor.Create(InputSystemCursorShape.Arrow);

    public static InputCursor? TransparentCursor
    {
        get
        {
            if (!_transparentInitAttempted)
            {
                _transparentInitAttempted = true;
                _transparentCursor = CreateTransparentInputCursor();
            }
            return _transparentCursor;
        }
    }

    public static void SetCursor(UIElement? element, InputCursor? cursor)
    {
        if (element is null || ProtectedCursorProp is null) return;
        try
        {
            ProtectedCursorProp.SetValue(element, cursor);
        }
        catch { }
    }

    private static unsafe InputCursor? CreateTransparentInputCursor()
    {
        try
        {
            int w = GetSystemMetrics(13 /* SM_CXCURSOR */);
            int h = GetSystemMetrics(14 /* SM_CYCURSOR */);
            if (w <= 0 || w > 256) w = 32;
            if (h <= 0 || h > 256) h = 32;

            // Monochrome cursor planes are word-aligned (16-bit) per scanline; 32x32 -> 4 bytes/row * 32 = 128 bytes.
            int stride = ((w + 15) / 16) * 2;
            int byteCount = stride * h;
            var andMask = new byte[byteCount];
            var xorMask = new byte[byteCount];
            Array.Fill(andMask, (byte)0xFF); // AND=1, XOR=0 -> transparent (screen unchanged)

            // Keep _transparentHCursor alive for the process lifetime while InputCursor references it.
            _transparentHCursor = CreateCursor(IntPtr.Zero, 0, 0, w, h, andMask, xorMask);
            if (_transparentHCursor == IntPtr.Zero)
            {
                DiagnosticsLog.Warn("Cursor", $"CreateCursor({w}x{h}) failed err={Marshal.GetLastWin32Error()}");
                return null;
            }

            using var factory = ActivationFactory.Get("Microsoft.UI.Input.InputCursor");
            int qhr = factory.TryAs(IInputCursorStaticsInteropIid, out IntPtr interopPtr);
            if (qhr != 0 || interopPtr == IntPtr.Zero)
            {
                DiagnosticsLog.Warn("Cursor", $"TryAs IInputCursorStaticsInterop failed hr=0x{qhr:X8}");
                return null;
            }

            try
            {
                IntPtr* vtable = *(IntPtr**)interopPtr;
                // IUnknown (0..2), IInspectable (3..5), CreateFromHCursor (6)
                var createFromHCursor = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, out IntPtr, int>)vtable[6];
                int hr = createFromHCursor(interopPtr, _transparentHCursor, out IntPtr cursorAbi);
                if (hr != 0 || cursorAbi == IntPtr.Zero)
                {
                    DiagnosticsLog.Warn("Cursor", $"CreateFromHCursor failed hr=0x{hr:X8}");
                    return null;
                }

                try
                {
                    DiagnosticsLog.Info("Cursor", $"Transparent InputCursor created (hCursor=0x{_transparentHCursor:X}, {w}x{h})");
                    return MarshalInspectable<InputCursor>.FromAbi(cursorAbi);
                }
                finally
                {
                    Marshal.Release(cursorAbi);
                }
            }
            finally
            {
                Marshal.Release(interopPtr);
            }
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Warn("Cursor", $"CreateTransparentInputCursor exception: {ex.Message}");
            return null;
        }
    }
}
