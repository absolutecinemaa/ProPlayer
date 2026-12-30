using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Windows.Graphics.Imaging;
using Windows.Media;
using Windows.Storage.Streams;

namespace ProPlayer.Media;

/// <summary>
/// Integrates ProPlayer with Windows System Media Transport Controls ("Now Playing"
/// flyout, lock screen, and hardware media keys) for unpackaged WinUI 3 desktop apps.
/// Gracefully no-ops when SMTC is unavailable.
/// </summary>
public sealed class SmtcService : IDisposable
{
    private static readonly Guid IidISystemMediaTransportControlsInterop =
        new("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a");
    private static readonly Guid IidISystemMediaTransportControls =
        new("99fa3ff4-1742-42a6-902e-087d41f965ec");

    private const string RuntimeClassName = "Windows.Media.SystemMediaTransportControls";

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsCreateString(
        [MarshalAs(UnmanagedType.LPWStr)] string sourceString,
        int length,
        out IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoGetActivationFactory(
        IntPtr activatableClassId,
        ref Guid iid,
        out IntPtr factory);

    private readonly DispatcherQueue? _dispatcher;
    private readonly SystemMediaTransportControls? _smtc;
    private InMemoryRandomAccessStream? _thumbStream;
    private int _mediaGen;
    private bool _disposed;

    private static byte[]? _defaultAudioTileBgra;
    private const int DefaultTileSize = 128;

    public bool IsAvailable => _smtc is not null;

    public event EventHandler? PlayRequested;
    public event EventHandler? PauseRequested;
    public event EventHandler? StopRequested;
    public event EventHandler? NextRequested;
    public event EventHandler? PreviousRequested;

    public SmtcService(IntPtr hwnd, DispatcherQueue? dispatcher = null)
    {
        _dispatcher = dispatcher ?? DispatcherQueue.GetForCurrentThread();
        if (hwnd == IntPtr.Zero) return;

        try
        {
            _smtc = GetForWindow(hwnd);
            if (_smtc is null) return;

            _smtc.IsEnabled = true;
            _smtc.IsPlayEnabled = true;
            _smtc.IsPauseEnabled = true;
            _smtc.IsStopEnabled = true;
            _smtc.IsNextEnabled = true;
            _smtc.IsPreviousEnabled = true;
            _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
            _smtc.ButtonPressed += OnButtonPressed;
        }
        catch
        {
            _smtc = null;
        }
    }

    private static unsafe SystemMediaTransportControls? GetForWindow(IntPtr hwnd)
    {
        IntPtr hstr = IntPtr.Zero;
        IntPtr factory = IntPtr.Zero;
        IntPtr smtcPtr = IntPtr.Zero;
        try
        {
            int hr = WindowsCreateString(RuntimeClassName, RuntimeClassName.Length, out hstr);
            if (hr < 0 || hstr == IntPtr.Zero) return null;

            Guid interopIid = IidISystemMediaTransportControlsInterop;
            hr = RoGetActivationFactory(hstr, ref interopIid, out factory);
            if (hr < 0 || factory == IntPtr.Zero) return null;

            // ISystemMediaTransportControlsInterop inherits IInspectable (slots 0..5);
            // GetForWindow(HWND, REFIID, void**) is vtable slot 6.
            void** vtbl = *(void***)factory;
            var getForWindow = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)vtbl[6];

            Guid smtcIid = IidISystemMediaTransportControls;
            hr = getForWindow(factory, hwnd, &smtcIid, &smtcPtr);
            if (hr < 0 || smtcPtr == IntPtr.Zero) return null;

            return WinRT.MarshalInspectable<SystemMediaTransportControls>.FromAbi(smtcPtr);
        }
        finally
        {
            if (smtcPtr != IntPtr.Zero) Marshal.Release(smtcPtr);
            if (factory != IntPtr.Zero) Marshal.Release(factory);
            if (hstr != IntPtr.Zero) WindowsDeleteString(hstr);
        }
    }

    private void OnButtonPressed(
        SystemMediaTransportControls sender,
        SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        EventHandler? handler = args.Button switch
        {
            SystemMediaTransportControlsButton.Play => PlayRequested,
            SystemMediaTransportControlsButton.Pause => PauseRequested,
            SystemMediaTransportControlsButton.Stop => StopRequested,
            SystemMediaTransportControlsButton.Next => NextRequested,
            SystemMediaTransportControlsButton.Previous => PreviousRequested,
            _ => null,
        };

        if (handler is null) return;

        if (_dispatcher is not null)
        {
            _dispatcher.TryEnqueue(() => handler.Invoke(this, EventArgs.Empty));
        }
        else
        {
            handler.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Updates metadata and thumbnail shown in the Windows "Now Playing" surface.
    /// When <paramref name="isAudioOnly"/> is true and no thumbnail is supplied,
    /// renders a sleek dark rounded 128×128 music-note PNG tile in memory.
    /// </summary>
    public void SetMedia(
        string title,
        string subtitle,
        bool isAudioOnly,
        byte[]? thumbnailBgra = null,
        int thumbW = 0,
        int thumbH = 0)
    {
        if (_disposed || _smtc is null) return;

        int gen = Interlocked.Increment(ref _mediaGen);
        string safeTitle = title ?? "";
        string safeSubtitle = subtitle ?? "";

        try
        {
            _smtc.IsEnabled = true;
            var updater = _smtc.DisplayUpdater;
            updater.ClearAll();
            updater.Type = isAudioOnly ? MediaPlaybackType.Music : MediaPlaybackType.Video;

            if (isAudioOnly)
            {
                updater.MusicProperties.Title = safeTitle;
                updater.MusicProperties.Artist = safeSubtitle;
            }
            else
            {
                updater.VideoProperties.Title = safeTitle;
                updater.VideoProperties.Subtitle = safeSubtitle;
            }

            updater.Update();
        }
        catch
        {
            return;
        }

        // Prepare pixel buffer for asynchronous PNG encoding.
        byte[]? pixels = null;
        int w = 0, h = 0;
        BitmapAlphaMode alphaMode = BitmapAlphaMode.Ignore;

        if (thumbnailBgra is not null && thumbW > 0 && thumbH > 0)
        {
            long expected = (long)thumbW * thumbH * 4;
            if (expected > 0 && expected <= int.MaxValue && thumbnailBgra.Length >= expected)
            {
                pixels = thumbnailBgra.Length == expected ? thumbnailBgra : thumbnailBgra[..(int)expected];
                w = thumbW;
                h = thumbH;
                alphaMode = BitmapAlphaMode.Ignore;
            }
        }

        if (pixels is null && isAudioOnly)
        {
            pixels = GetDefaultAudioTileBgra();
            w = DefaultTileSize;
            h = DefaultTileSize;
            alphaMode = BitmapAlphaMode.Premultiplied;
        }

        if (pixels is null)
        {
            ReplaceThumbnailStream(null);
            return;
        }

        _ = ApplyThumbnailAsync(gen, pixels, w, h, alphaMode);
    }

    private async Task ApplyThumbnailAsync(
        int gen,
        byte[] pixels,
        int width,
        int height,
        BitmapAlphaMode alphaMode)
    {
        InMemoryRandomAccessStream? stream = null;
        try
        {
            stream = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                alphaMode,
                (uint)width,
                (uint)height,
                96,
                96,
                pixels);
            await encoder.FlushAsync();
            stream.Seek(0);

            if (_disposed || _smtc is null || Volatile.Read(ref _mediaGen) != gen)
            {
                stream.Dispose();
                return;
            }

            var captured = stream;
            stream = null;

            void Commit()
            {
                if (_disposed || _smtc is null || Volatile.Read(ref _mediaGen) != gen)
                {
                    captured.Dispose();
                    return;
                }

                try
                {
                    _smtc.DisplayUpdater.Thumbnail = RandomAccessStreamReference.CreateFromStream(captured);
                    _smtc.DisplayUpdater.Update();
                    ReplaceThumbnailStream(captured);
                }
                catch
                {
                    captured.Dispose();
                }
            }

            if (_dispatcher is not null)
            {
                if (!_dispatcher.TryEnqueue(Commit))
                    captured.Dispose();
            }
            else
            {
                Commit();
            }
        }
        catch
        {
            stream?.Dispose();
        }
    }

    private void ReplaceThumbnailStream(InMemoryRandomAccessStream? next)
    {
        var prev = Interlocked.Exchange(ref _thumbStream, next);
        if (prev is not null && !ReferenceEquals(prev, next))
        {
            try { prev.Dispose(); }
            catch { }
        }
    }

    /// <summary>Updates the reported SMTC playback status.</summary>
    public void SetPlaybackState(bool isPlaying, bool hasMedia)
    {
        if (_disposed || _smtc is null) return;
        try
        {
            _smtc.IsEnabled = hasMedia;
            _smtc.PlaybackStatus = !hasMedia
                ? MediaPlaybackStatus.Closed
                : isPlaying
                    ? MediaPlaybackStatus.Playing
                    : MediaPlaybackStatus.Paused;
        }
        catch
        {
            // Ignore transient shell errors.
        }
    }

    /// <summary>Clears metadata and marks the transport session as closed.</summary>
    public void Clear()
    {
        Interlocked.Increment(ref _mediaGen);
        ReplaceThumbnailStream(null);

        if (_disposed || _smtc is null) return;
        try
        {
            _smtc.DisplayUpdater.ClearAll();
            _smtc.DisplayUpdater.Update();
            _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
            _smtc.IsEnabled = false;
        }
        catch
        {
            // Ignore transient shell errors.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Interlocked.Increment(ref _mediaGen);
        ReplaceThumbnailStream(null);

        if (_smtc is not null)
        {
            try
            {
                _smtc.ButtonPressed -= OnButtonPressed;
                _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
                _smtc.IsEnabled = false;
            }
            catch
            {
                // Ignore shutdown errors.
            }
        }
    }

    private static byte[] GetDefaultAudioTileBgra()
    {
        var cached = Volatile.Read(ref _defaultAudioTileBgra);
        if (cached is not null) return cached;

        const int s = DefaultTileSize;
        var buf = new byte[s * s * 4];
        const float half = (s - 1) * 0.5f;
        const float boxHalf = 61f;
        const float corner = 24f;

        for (int y = 0; y < s; y++)
        {
            for (int x = 0; x < s; x++)
            {
                float px = x - half;
                float py = y - half;
                float dist = SdRoundedBox(px, py, boxHalf, boxHalf, corner);
                float cov = Math.Clamp(0.5f - dist, 0f, 1f);
                if (cov <= 0f) continue;

                // Subtle vertical dark gradient + soft center glow.
                float tY = y / (float)(s - 1);
                float glow = MathF.Exp(-(px * px + (py + 6f) * (py + 6f)) / (2f * 46f * 46f));
                float bgR = 18f + (1f - tY) * 14f + glow * 14f;
                float bgG = 21f + (1f - tY) * 15f + glow * 16f;
                float bgB = 30f + (1f - tY) * 19f + glow * 26f;

                // Subtle 1px inner border.
                float borderAlpha = Math.Clamp(1f - MathF.Abs(dist + 0.9f), 0f, 1f) * 0.22f;
                float r = bgR + (235f - bgR) * borderAlpha;
                float g = bgG + (240f - bgG) * borderAlpha;
                float b = bgB + (250f - bgB) * borderAlpha;

                // Anti-aliased double eighth-note glyph centered in the tile.
                float noteDist = SdMusicNote(px, py);
                float noteAlpha = Math.Clamp(0.5f - noteDist, 0f, 1f) * 0.94f;
                r = r + (242f - r) * noteAlpha;
                g = g + (245f - g) * noteAlpha;
                b = b + (252f - b) * noteAlpha;

                // Premultiplied BGRA8 output.
                int i = (y * s + x) * 4;
                buf[i + 0] = (byte)Math.Clamp(b * cov, 0f, 255f);
                buf[i + 1] = (byte)Math.Clamp(g * cov, 0f, 255f);
                buf[i + 2] = (byte)Math.Clamp(r * cov, 0f, 255f);
                buf[i + 3] = (byte)Math.Clamp(cov * 255f, 0f, 255f);
            }
        }

        Volatile.Write(ref _defaultAudioTileBgra, buf);
        return buf;
    }

    private static float SdRoundedBox(float px, float py, float bx, float by, float r)
    {
        float qx = MathF.Abs(px) - (bx - r);
        float qy = MathF.Abs(py) - (by - r);
        float ox = MathF.Max(qx, 0f);
        float oy = MathF.Max(qy, 0f);
        return MathF.Sqrt(ox * ox + oy * oy) + MathF.Min(MathF.Max(qx, qy), 0f) - r;
    }

    private static float SdSegment(float px, float py, float ax, float ay, float bx, float by, float radius)
    {
        float pax = px - ax, pay = py - ay;
        float bax = bx - ax, bay = by - ay;
        float h = Math.Clamp((pax * bax + pay * bay) / (bax * bax + bay * bay), 0f, 1f);
        float dx = pax - bax * h;
        float dy = pay - bay * h;
        return MathF.Sqrt(dx * dx + dy * dy) - radius;
    }

    private static float SdRotatedEllipse(float px, float py, float cx, float cy, float rx, float ry, float angleRad)
    {
        float dx = px - cx;
        float dy = py - cy;
        float ca = MathF.Cos(angleRad);
        float sa = MathF.Sin(angleRad);
        float u = (dx * ca + dy * sa) / rx;
        float v = (-dx * sa + dy * ca) / ry;
        float m = MathF.Sqrt(u * u + v * v);
        return (m - 1f) * MathF.Min(rx, ry);
    }

    private static float SdMusicNote(float px, float py)
    {
        // Two tilted note heads
        float head1 = SdRotatedEllipse(px, py, -16f, 21f, 10.5f, 8.0f, -0.34f);
        float head2 = SdRotatedEllipse(px, py, 16f, 15f, 10.5f, 8.0f, -0.34f);
        // Two vertical stems
        float stem1 = SdSegment(px, py, -7.8f, 18.5f, -7.8f, -20.5f, 2.8f);
        float stem2 = SdSegment(px, py, 24.2f, 12.5f, 24.2f, -26.5f, 2.8f);
        // Slanted double top beam
        float beam1 = SdSegment(px, py, -7.8f, -20.5f, 24.2f, -26.5f, 4.2f);
        float beam2 = SdSegment(px, py, -7.8f, -10.5f, 24.2f, -16.5f, 3.4f);

        float d = MathF.Min(head1, head2);
        d = MathF.Min(d, stem1);
        d = MathF.Min(d, stem2);
        d = MathF.Min(d, beam1);
        d = MathF.Min(d, beam2);
        return d;
    }
}
