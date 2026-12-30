using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ProPlayer.Media;

/// <summary>
/// Decodes small preview frames on its own decoder instance (own file handle),
/// so scrubbing previews never disturb playback.
/// </summary>
public sealed class Thumbnailer : IDisposable
{
    private const int MaxWidth = 176;
    private const int MaxHeight = 99;

    private readonly IntPtr _handle;
    private readonly Thread? _thread;
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _lock = new();
    private readonly DispatcherQueue _dispatcher;
    private readonly byte[] _pixels;
    private double _requestUs = -1;
    private volatile bool _stop;

    public event Action<double, byte[]>? Ready;

    public int Width { get; }
    public int Height { get; }

    public Thumbnailer(string path, int videoWidth, int videoHeight, DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;

        double scale = Math.Min((double)MaxWidth / Math.Max(1, videoWidth),
                                (double)MaxHeight / Math.Max(1, videoHeight));
        Width = Math.Max(2, (int)Math.Round(videoWidth * scale / 2) * 2);
        Height = Math.Max(2, (int)Math.Round(videoHeight * scale / 2) * 2);
        _pixels = new byte[Width * Height * 4];

        _handle = FfShim.ffp_create();
        if (_handle == IntPtr.Zero) return;
        if (FfShim.ffp_open(_handle, path, 0) < 0)
        {
            FfShim.ffp_destroy(_handle);
            _handle = IntPtr.Zero;
            return;
        }

        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "ProPlayer.Thumbs",
            Priority = ThreadPriority.BelowNormal,
        };
        _thread.Start();
    }

    public void Request(double us)
    {
        if (_handle == IntPtr.Zero) return;
        lock (_lock) _requestUs = us;
        _wake.Set();
    }

    private unsafe void Loop()
    {
        while (!_stop)
        {
            if (!_wake.WaitOne(250)) continue;

            double us;
            lock (_lock)
            {
                us = _requestUs;
                _requestUs = -1;
            }
            if (us < 0) continue;

            int ok;
            fixed (byte* p = _pixels)
                ok = FfShim.ffp_grab_bgra(_handle, (long)us, Width, Height, p);

            if (ok <= 0) continue;

            // A newer hover position may have arrived while we were decoding.
            lock (_lock)
            {
                if (_requestUs >= 0) continue;
            }

            var copy = (byte[])_pixels.Clone();
            _dispatcher.TryEnqueue(() => Ready?.Invoke(us, copy));
        }
    }

    /// <summary>One-off frame grab for library tiles (own decoder, no caching).</summary>
    public static unsafe (byte[] Pixels, int Width, int Height)? GrabPixels(string path, int maxWidth, int maxHeight)
    {
        var handle = FfShim.ffp_create();
        if (handle == IntPtr.Zero) return null;

        try
        {
            if (FfShim.ffp_open(handle, path, 0) < 0) return null;
            FfShim.ffp_get_info(handle, out var info);
            if (info.Width <= 0 || info.Height <= 0) return null;

            bool rotated = info.Rotation is 90 or 270;
            int vw = rotated ? info.Height : info.Width;
            int vh = rotated ? info.Width : info.Height;

            double scale = Math.Min((double)maxWidth / vw, (double)maxHeight / vh);
            int w = Math.Max(2, (int)Math.Round(vw * scale) & ~1);
            int h = Math.Max(2, (int)Math.Round(vh * scale) & ~1);

            var buffer = new byte[w * h * 4];
            int ok;
            fixed (byte* p = buffer)
                ok = FfShim.ffp_grab_bgra(handle, 1_000_000, w, h, p);

            return ok > 0 ? (buffer, w, h) : null;
        }
        finally
        {
            FfShim.ffp_destroy(handle);
        }
    }

    public static WriteableBitmap ToBitmap(byte[] pixels, int width, int height)
    {
        var bitmap = new WriteableBitmap(width, height);
        using (var stream = bitmap.PixelBuffer.AsStream())
            stream.Write(pixels, 0, pixels.Length);
        bitmap.Invalidate();
        return bitmap;
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        try { _thread?.Join(300); } catch { }
        if (_handle != IntPtr.Zero) FfShim.ffp_destroy(_handle);
        _wake.Dispose();
    }
}
