using System.Runtime.InteropServices;

namespace ProPlayer.Media;

/// <summary>
/// Displays playback state (Play/Pause overlay badge) and progress bar on the
/// Windows taskbar button via native Win32 <c>ITaskbarList3</c>.
/// Gracefully no-ops when the taskbar COM interface is unavailable and never throws.
/// </summary>
public sealed class TaskbarStatusService : IDisposable
{
    private static readonly Guid ClsidTaskbarList = new("56FDF344-FD6D-11D0-958A-006097C9A090");
    private static readonly Guid IidITaskbarList3 = new("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF");

    private const uint ClsCtxInprocServer = 0x1;
    private const uint DibRgbColors = 0;
    private const uint BiRgb = 0;
    private const int BadgeSize = 16;
    private const ulong ProgressTotal = 1000;

    private enum TbpFlag : uint
    {
        NoProgress = 0,
        Indeterminate = 0x1,
        Normal = 0x2,
        Error = 0x4,
        Paused = 0x8,
    }

    // Exact COM vtable order from ShObjIdl_core.h:
    // IUnknown (0..2) -> ITaskbarList (3..7) -> ITaskbarList2 (8) -> ITaskbarList3 (9..20).
    [ComImport]
    [Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        // ITaskbarList
        [PreserveSig] int HrInit();
        [PreserveSig] int AddTab(IntPtr hwnd);
        [PreserveSig] int DeleteTab(IntPtr hwnd);
        [PreserveSig] int ActivateTab(IntPtr hwnd);
        [PreserveSig] int SetActiveAlt(IntPtr hwnd);

        // ITaskbarList2
        [PreserveSig] int MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fFullscreen);

        // ITaskbarList3
        [PreserveSig] int SetProgressValue(IntPtr hwnd, ulong ullCompleted, ulong ullTotal);
        [PreserveSig] int SetProgressState(IntPtr hwnd, TbpFlag tbpFlags);
        [PreserveSig] int RegisterTab(IntPtr hwndTab, IntPtr hwndMDI);
        [PreserveSig] int UnregisterTab(IntPtr hwndTab);
        [PreserveSig] int SetTabOrder(IntPtr hwndTab, IntPtr hwndInsertBefore);
        [PreserveSig] int SetTabActive(IntPtr hwndTab, IntPtr hwndMDI, uint dwReserved);
        [PreserveSig] int ThumbBarAddButtons(IntPtr hwnd, uint cButtons, IntPtr pButton);
        [PreserveSig] int ThumbBarUpdateButtons(IntPtr hwnd, uint cButtons, IntPtr pButton);
        [PreserveSig] int ThumbBarSetImageList(IntPtr hwnd, IntPtr himl);
        [PreserveSig] int SetOverlayIcon(IntPtr hwnd, IntPtr hIcon, [MarshalAs(UnmanagedType.LPWStr)] string? pszDescription);
        [PreserveSig] int SetThumbnailTooltip(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string? pszTip);
        [PreserveSig] int SetThumbnailClip(IntPtr hwnd, IntPtr prcClip);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint BiSize;
        public int BiWidth;
        public int BiHeight;
        public ushort BiPlanes;
        public ushort BiBitCount;
        public uint BiCompression;
        public uint BiSizeImage;
        public int BiXPelsPerMeter;
        public int BiYPelsPerMeter;
        public uint BiClrUsed;
        public uint BiClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int FIcon;
        public int XHotspot;
        public int YHotspot;
        public IntPtr HbmMask;
        public IntPtr HbmColor;
    }

    [DllImport("ole32.dll", PreserveSig = true)]
    private static extern int CoCreateInstance(
        in Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        in Guid riid,
        out IntPtr ppv);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(
        IntPtr hdc,
        in BitmapInfoHeader pbmi,
        uint usage,
        out IntPtr ppvBits,
        IntPtr hSection,
        uint offset);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateBitmap(
        int nWidth,
        int nHeight,
        uint nPlanes,
        uint nBitCount,
        byte[]? lpBits);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateIconIndirect(in IconInfo piconinfo);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly IntPtr _hwnd;
    private ITaskbarList3? _taskbar;
    private IntPtr _playIcon;
    private IntPtr _pauseIcon;

    private bool _hasMedia;
    private bool _stateSet;
    private TbpFlag _lastState = TbpFlag.NoProgress;
    private IntPtr _lastOverlayIcon;
    private int _lastPermille = -1;
    private bool _disposed;

    public TaskbarStatusService(IntPtr hwnd)
    {
        _hwnd = hwnd;
        if (_hwnd == IntPtr.Zero) return;

        try
        {
            _taskbar = CreateTaskbarList();
            if (_taskbar is null) return;

            _playIcon = CreateBadgeIcon(isPlay: true);
            _pauseIcon = CreateBadgeIcon(isPlay: false);
        }
        catch
        {
            SafeReleaseTaskbar();
            SafeDestroyIcons();
        }
    }

    public void SetPlaybackState(bool hasMedia, bool isPlaying)
    {
        if (_disposed || _taskbar is null || _hwnd == IntPtr.Zero) return;

        TbpFlag targetState;
        IntPtr targetIcon;
        string? description;

        if (!hasMedia)
        {
            targetState = TbpFlag.NoProgress;
            targetIcon = IntPtr.Zero;
            description = null;
        }
        else if (isPlaying)
        {
            targetState = TbpFlag.Normal;
            targetIcon = _playIcon;
            description = _playIcon != IntPtr.Zero ? "Воспроизведение" : null;
        }
        else
        {
            targetState = TbpFlag.Paused;
            targetIcon = _pauseIcon;
            description = _pauseIcon != IntPtr.Zero ? "Пауза" : null;
        }

        _hasMedia = hasMedia;
        if (!hasMedia) _lastPermille = -1;

        if (_stateSet && targetState == _lastState && targetIcon == _lastOverlayIcon)
            return;

        bool stateOk = _stateSet && targetState == _lastState;
        bool iconOk = _stateSet && targetIcon == _lastOverlayIcon;

        try
        {
            if (!stateOk)
            {
                if (_taskbar.SetProgressState(_hwnd, targetState) >= 0)
                {
                    _lastState = targetState;
                    stateOk = true;
                }
            }

            if (!iconOk)
            {
                if (_taskbar.SetOverlayIcon(_hwnd, targetIcon, description) >= 0)
                {
                    _lastOverlayIcon = targetIcon;
                    iconOk = true;
                }
            }

            _stateSet = stateOk && iconOk;
        }
        catch
        {
            // Ignore transient shell/COM failures.
        }
    }

    public void SetProgress(double positionUs, double durationUs)
    {
        if (_disposed || _taskbar is null || _hwnd == IntPtr.Zero) return;
        if (!_hasMedia || durationUs <= 0.0 || double.IsNaN(positionUs) || double.IsNaN(durationUs) || double.IsInfinity(durationUs))
            return;

        double ratio = Math.Clamp(positionUs / durationUs, 0.0, 1.0);
        int permille = Math.Clamp((int)Math.Round(ratio * ProgressTotal), 0, (int)ProgressTotal);
        if (permille == _lastPermille) return;

        try
        {
            if (_taskbar.SetProgressValue(_hwnd, (ulong)permille, ProgressTotal) >= 0)
                _lastPermille = permille;
        }
        catch
        {
            // Ignore transient shell/COM failures.
        }
    }

    public void Clear()
    {
        if (_disposed || _taskbar is null || _hwnd == IntPtr.Zero) return;

        _hasMedia = false;
        _lastPermille = -1;

        if (_stateSet && _lastState == TbpFlag.NoProgress && _lastOverlayIcon == IntPtr.Zero)
            return;

        try
        {
            bool stateOk = _taskbar.SetProgressState(_hwnd, TbpFlag.NoProgress) >= 0;
            bool iconOk = _taskbar.SetOverlayIcon(_hwnd, IntPtr.Zero, null) >= 0;
            if (stateOk) _lastState = TbpFlag.NoProgress;
            if (iconOk) _lastOverlayIcon = IntPtr.Zero;
            _stateSet = stateOk && iconOk;
        }
        catch
        {
            // Ignore transient shell/COM failures.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;

        Clear();
        _disposed = true;
        SafeDestroyIcons();
        SafeReleaseTaskbar();
    }

    private static ITaskbarList3? CreateTaskbarList()
    {
        IntPtr ptr = IntPtr.Zero;
        try
        {
            int hr = CoCreateInstance(
                in ClsidTaskbarList,
                IntPtr.Zero,
                ClsCtxInprocServer,
                in IidITaskbarList3,
                out ptr);
            if (hr < 0 || ptr == IntPtr.Zero) return null;

            object obj = Marshal.GetObjectForIUnknown(ptr);
            if (obj is not ITaskbarList3 taskbar)
            {
                if (Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
                return null;
            }

            if (taskbar.HrInit() < 0)
            {
                Marshal.ReleaseComObject(taskbar);
                return null;
            }

            return taskbar;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (ptr != IntPtr.Zero) Marshal.Release(ptr);
        }
    }

    private void SafeReleaseTaskbar()
    {
        var taskbar = _taskbar;
        _taskbar = null;
        if (taskbar is null) return;

        try
        {
            if (Marshal.IsComObject(taskbar))
                Marshal.ReleaseComObject(taskbar);
        }
        catch
        {
            // Ignore COM teardown errors.
        }
    }

    private void SafeDestroyIcons()
    {
        IntPtr play = _playIcon;
        IntPtr pause = _pauseIcon;
        _playIcon = IntPtr.Zero;
        _pauseIcon = IntPtr.Zero;

        try { if (play != IntPtr.Zero) DestroyIcon(play); } catch { }
        try { if (pause != IntPtr.Zero) DestroyIcon(pause); } catch { }
    }

    private static IntPtr CreateBadgeIcon(bool isPlay)
    {
        const int size = BadgeSize;
        byte[] pixels = RenderBadgeBgra(size, isPlay);

        IntPtr hbmColor = IntPtr.Zero;
        IntPtr hbmMask = IntPtr.Zero;
        try
        {
            var bmi = new BitmapInfoHeader
            {
                BiSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                BiWidth = size,
                BiHeight = -size, // Top-down DIB so y = 0 is the top scanline.
                BiPlanes = 1,
                BiBitCount = 32,
                BiCompression = BiRgb,
                BiSizeImage = (uint)(size * size * 4),
            };

            hbmColor = CreateDIBSection(IntPtr.Zero, in bmi, DibRgbColors, out IntPtr bits, IntPtr.Zero, 0);
            if (hbmColor == IntPtr.Zero || bits == IntPtr.Zero) return IntPtr.Zero;

            Marshal.Copy(pixels, 0, bits, pixels.Length);

            // 1bpp WORD-aligned mask (16 px => 2 bytes/row), zero-filled so the 32-bit alpha channel governs transparency.
            byte[] maskBits = new byte[size * 2];
            hbmMask = CreateBitmap(size, size, 1, 1, maskBits);
            if (hbmMask == IntPtr.Zero) return IntPtr.Zero;

            var iconInfo = new IconInfo
            {
                FIcon = 1,
                XHotspot = 0,
                YHotspot = 0,
                HbmMask = hbmMask,
                HbmColor = hbmColor,
            };

            return CreateIconIndirect(in iconInfo);
        }
        catch
        {
            return IntPtr.Zero;
        }
        finally
        {
            if (hbmColor != IntPtr.Zero) DeleteObject(hbmColor);
            if (hbmMask != IntPtr.Zero) DeleteObject(hbmMask);
        }
    }

    private static byte[] RenderBadgeBgra(int size, bool isPlay)
    {
        var buf = new byte[size * size * 4];
        float half = (size - 1) * 0.5f;
        const float circleRadius = 7.35f;

        // Background #161922
        const float baseR = 0x16;
        const float baseG = 0x19;
        const float baseB = 0x22;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = x - half;
                float py = y - half;

                float circleDist = MathF.Sqrt(px * px + py * py) - circleRadius;
                float cov = Math.Clamp(0.5f - circleDist, 0f, 1f);
                if (cov <= 0f) continue;

                // Subtle light inner rim so the dark badge reads cleanly on dark taskbars too.
                float rim = Math.Clamp(1f - MathF.Abs(circleDist + 0.65f) / 0.85f, 0f, 1f) * 0.24f;
                float r = baseR + (220f - baseR) * rim;
                float g = baseG + (228f - baseG) * rim;
                float b = baseB + (245f - baseB) * rim;

                float glyphCov = isPlay
                    ? Math.Clamp(0.5f - SdTriangle(px, py, -2.0f, -4.1f, -2.0f, 4.1f, 4.4f, 0f), 0f, 1f)
                    : Math.Clamp(0.5f - MathF.Min(
                        SdBox(px + 2.0f, py, 1.0f, 4.0f),
                        SdBox(px - 2.0f, py, 1.0f, 4.0f)), 0f, 1f);

                r = r + (252f - r) * glyphCov;
                g = g + (253f - g) * glyphCov;
                b = b + (255f - b) * glyphCov;

                // Premultiplied BGRA8 output.
                int i = (y * size + x) * 4;
                buf[i + 0] = (byte)Math.Clamp(b * cov, 0f, 255f);
                buf[i + 1] = (byte)Math.Clamp(g * cov, 0f, 255f);
                buf[i + 2] = (byte)Math.Clamp(r * cov, 0f, 255f);
                buf[i + 3] = (byte)Math.Clamp(cov * 255f, 0f, 255f);
            }
        }

        return buf;
    }

    private static float SdBox(float px, float py, float bx, float by)
    {
        float dx = MathF.Abs(px) - bx;
        float dy = MathF.Abs(py) - by;
        float ox = MathF.Max(dx, 0f);
        float oy = MathF.Max(dy, 0f);
        return MathF.Sqrt(ox * ox + oy * oy) + MathF.Min(MathF.Max(dx, dy), 0f);
    }

    private static float SdTriangle(
        float px, float py,
        float p0x, float p0y,
        float p1x, float p1y,
        float p2x, float p2y)
    {
        float e0x = p1x - p0x, e0y = p1y - p0y;
        float e1x = p2x - p1x, e1y = p2y - p1y;
        float e2x = p0x - p2x, e2y = p0y - p2y;

        float v0x = px - p0x, v0y = py - p0y;
        float v1x = px - p1x, v1y = py - p1y;
        float v2x = px - p2x, v2y = py - p2y;

        float t0 = Math.Clamp((v0x * e0x + v0y * e0y) / (e0x * e0x + e0y * e0y), 0f, 1f);
        float t1 = Math.Clamp((v1x * e1x + v1y * e1y) / (e1x * e1x + e1y * e1y), 0f, 1f);
        float t2 = Math.Clamp((v2x * e2x + v2y * e2y) / (e2x * e2x + e2y * e2y), 0f, 1f);

        float pq0x = v0x - e0x * t0, pq0y = v0y - e0y * t0;
        float pq1x = v1x - e1x * t1, pq1y = v1y - e1y * t1;
        float pq2x = v2x - e2x * t2, pq2y = v2y - e2y * t2;

        float s = MathF.Sign(e0x * e2y - e0y * e2x);

        float dx0 = pq0x * pq0x + pq0y * pq0y;
        float dx1 = pq1x * pq1x + pq1y * pq1y;
        float dx2 = pq2x * pq2x + pq2y * pq2y;
        float dx = MathF.Min(dx0, MathF.Min(dx1, dx2));

        float dy0 = s * (v0x * e0y - v0y * e0x);
        float dy1 = s * (v1x * e1y - v1y * e1x);
        float dy2 = s * (v2x * e2y - v2y * e2x);
        float dy = MathF.Min(dy0, MathF.Min(dy1, dy2));

        return -MathF.Sqrt(dx) * MathF.Sign(dy);
    }
}
