using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using ProPlayer.Media;

namespace ProPlayer.Controls;

/// <summary>
/// High-FPS zoomable gray bar waveform with a fixed center playhead, soft edge fade,
/// and drag-to-scrub tape interaction.
/// </summary>
public sealed partial class AudioWaveformView : UserControl
{
    private const double DefaultWindowSeconds = 12.0;
    private const double MinWindowSeconds = 2.0;
    private const double MaxWindowSeconds = 120.0;
    private const int MaxBitmapWidth = 2560;
    private const int MaxBitmapHeight = 512;
    private const double MaxScale = 2.0;
    private const double EdgeFadeFraction = 0.10;
    private const double HeightFillFraction = 0.84;
    private const double RenderPixelThreshold = 0.25;

    // Neutral gray palette: bright silver-gray played, calm medium-dark gray upcoming.
    private const byte PlayedR = 0xC4, PlayedG = 0xCC, PlayedB = 0xD8, PlayedA = 0xFF;
    private const byte UpcomingR = 0x4D, UpcomingG = 0x54, UpcomingB = 0x62, UpcomingA = 0xFF;
    private const byte BaselineR = 0xFF, BaselineG = 0xFF, BaselineB = 0xFF, BaselineA = 0x1C;

    // Higher-contrast lighter palette used over darkened blurred album cover backgrounds.
    private const byte CoverPlayedR = 0xF5, CoverPlayedG = 0xF7, CoverPlayedB = 0xFC, CoverPlayedA = 0xFF;
    private const byte CoverUpcomingR = 0xA8, CoverUpcomingG = 0xB2, CoverUpcomingB = 0xC4, CoverUpcomingA = 0xCC;
    private const byte CoverBaselineR = 0xFF, CoverBaselineG = 0xFF, CoverBaselineB = 0xFF, CoverBaselineA = 0x2E;

    private bool _highContrast;

    private WriteableBitmap? _bitmap;
    private Stream? _pixelStream;
    private byte[] _pixels = Array.Empty<byte>();
    private uint[] _playedLut = Array.Empty<uint>();
    private uint[] _upcomingLut = Array.Empty<uint>();
    private uint[] _baselineLut = Array.Empty<uint>();
    private float[] _fadeLut = Array.Empty<float>();
    private int _bitmapWidth;
    private int _bitmapHeight;
    private double _renderScale = 1.0;

    private float[] _peaks = Array.Empty<float>();
    private int _validCount;
    private double _peaksPerSecond = 100.0;
    private double _durationSeconds;
    private double _positionSeconds;
    private double _windowSeconds = DefaultWindowSeconds;
    private double _targetWindowSeconds = DefaultWindowSeconds;
    private double _lastRenderedPos = double.NaN;
    private bool _dirty = true;
    private double _revealProgress = 1.0;
    private bool _revealPending = true;
    private const double RevealDurationSec = 0.44;
    private DispatcherQueueTimer? _resizeTimer;

    private readonly record struct WaveformMarker(double TimeSeconds, double DurationSeconds, byte R, byte G, byte B);
    private WaveformMarker[] _markers = Array.Empty<WaveformMarker>();

    private bool _isScrubbing;
    private bool _isPointerOver;
    private uint? _activePointerId;
    private double _dragStartX;
    private double _dragStartSeconds;
    private double _scrubSeconds;
    private InputSystemCursor? _scrubCursor;
    private XamlRoot? _hookedXamlRoot;

    public AudioWaveformView()
    {
        InitializeComponent();
    }

    /// <summary>Enables a lighter, higher-contrast bar palette for blurred cover-art backgrounds.</summary>
    public bool HighContrast
    {
        get => _highContrast;
        set
        {
            if (_highContrast == value) return;
            _highContrast = value;
            if (_bitmapWidth > 0)
            {
                RebuildColorLuts();
                _dirty = true;
                Render();
            }
        }
    }

    /// <summary>Visible time span across the full control width in seconds [2..120].</summary>
    public double WindowSeconds
    {
        get => _windowSeconds;
        set
        {
            if (!double.IsFinite(value)) return;
            double clamped = Math.Clamp(value, MinWindowSeconds, MaxWindowSeconds);
            if (clamped == _windowSeconds && clamped == _targetWindowSeconds) return;
            bool changed = clamped != _windowSeconds;
            _windowSeconds = clamped;
            _targetWindowSeconds = clamped;
            if (!changed) return;
            _dirty = true;
            Render();
        }
    }

    /// <summary>Target visible time span in seconds used by smooth animated zooming.</summary>
    public double TargetWindowSeconds => _targetWindowSeconds;

    /// <summary>True while the user is dragging the waveform to scrub.</summary>
    public bool IsScrubbing => _isScrubbing;

    /// <summary>Raised continuously while dragging with the target time in seconds.</summary>
    public event Action<double>? ScrubMoved;

    /// <summary>Raised when a drag-scrub ends with the target time in seconds.</summary>
    public event Action<double>? SeekRequested;

    /// <summary>Supplies peak amplitudes and metadata, triggering an immediate re-render.</summary>
    public void SetPeaks(float[] peaks, int validCount, double peaksPerSecond, double durationSeconds)
    {
        if (peaks is null || !double.IsFinite(peaksPerSecond) || peaksPerSecond <= 0.0)
            return;

        _peaks = peaks;
        _validCount = Math.Clamp(validCount, 0, peaks.Length);
        _peaksPerSecond = peaksPerSecond;
        _durationSeconds = SanitizeNonNegative(durationSeconds);
        if (_revealPending && _validCount > 0)
        {
            _revealPending = false;
            _revealProgress = 0.0;
        }
        _dirty = true;
        UpdateCursor();
        Render();
    }

    /// <summary>
    /// Updates the centered playback position in seconds. Ignored while scrubbing and
    /// skips rendering when visual displacement is below a sub-pixel threshold.
    /// </summary>
    public void SetMarkers(IReadOnlyList<Marker>? markers)
    {
        if (markers is null || markers.Count == 0)
        {
            if (_markers.Length == 0) return;
            _markers = Array.Empty<WaveformMarker>();
            _dirty = true;
            Render();
            return;
        }

        var arr = new WaveformMarker[markers.Count];
        for (int i = 0; i < markers.Count; i++)
        {
            var m = markers[i];
            var (r, g, b) = MarkerRgb(m.Color);
            arr[i] = new WaveformMarker(m.TimeUs / 1_000_000.0, Math.Max(0.0, m.DurationUs / 1_000_000.0), r, g, b);
        }
        _markers = arr;
        _dirty = true;
        Render();
    }

    private static (byte R, byte G, byte B) MarkerRgb(MarkerColor color) => color switch
    {
        MarkerColor.Blue => (0x64, 0xB5, 0xF6),
        MarkerColor.Green => (0x66, 0xBB, 0x6A),
        MarkerColor.Yellow => (0xF5, 0xC5, 0x42),
        MarkerColor.Orange => (0xFF, 0xA7, 0x26),
        MarkerColor.Red => (0xEF, 0x53, 0x50),
        MarkerColor.Purple => (0xBA, 0x68, 0xC8),
        _ => (0xF5, 0xC5, 0x42),
    };

    public void SetPosition(double seconds)
    {
        if (_isScrubbing) return;
        double sanitized = SanitizeNonNegative(seconds);
        _positionSeconds = sanitized;

        if (!_dirty && _bitmapWidth > 0 && double.IsFinite(_lastRenderedPos))
        {
            double pxDelta = Math.Abs(sanitized - _lastRenderedPos) * (_bitmapWidth / _windowSeconds);
            if (pxDelta < RenderPixelThreshold) return;
        }

        Render();
    }

    /// <summary>Multiplies <see cref="WindowSeconds"/> by <paramref name="factor"/>, clamped to [2..120].</summary>
    public void ZoomBy(double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0.0) return;
        double next = Math.Clamp(_windowSeconds * factor, MinWindowSeconds, MaxWindowSeconds);
        _windowSeconds = next;
        _targetWindowSeconds = next;
        _dirty = true;
        Render();
    }

    /// <summary>Updates the target visible time span for smooth animated zoom, clamped to [2..120].</summary>
    public void AnimateZoomBy(double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0.0) return;
        _targetWindowSeconds = Math.Clamp(_targetWindowSeconds * factor, MinWindowSeconds, MaxWindowSeconds);
    }

    /// <summary>Advances the animated zoom &amp; center-reveal interpolation and re-renders while moving.</summary>
    public bool TickAnimation(double dtSeconds)
    {
        double dt = double.IsFinite(dtSeconds) ? Math.Clamp(dtSeconds, 0.001, 0.05) : 0.016;
        bool moved = false;

        if (!_revealPending && _revealProgress < 1.0)
        {
            _revealProgress = Math.Min(1.0, _revealProgress + dt / RevealDurationSec);
            moved = true;
        }

        if (Math.Abs(_targetWindowSeconds - _windowSeconds) > 0.005)
        {
            double alpha = 1.0 - Math.Exp(-15.0 * dt);
            _windowSeconds += (_targetWindowSeconds - _windowSeconds) * alpha;
            if (Math.Abs(_targetWindowSeconds - _windowSeconds) < 0.01)
                _windowSeconds = _targetWindowSeconds;
            moved = true;
        }

        if (moved)
        {
            _dirty = true;
            Render();
            return true;
        }

        return false;
    }

    /// <summary>Clears all peaks, duration, and playback position.</summary>
    public void Reset()
    {
        if (_isScrubbing)
        {
            _isScrubbing = false;
            _activePointerId = null;
            RootGrid.ReleasePointerCaptures();
        }

        _peaks = Array.Empty<float>();
        _validCount = 0;
        _markers = Array.Empty<WaveformMarker>();
        _durationSeconds = 0.0;
        _positionSeconds = 0.0;
        _scrubSeconds = 0.0;
        _targetWindowSeconds = _windowSeconds;
        _lastRenderedPos = double.NaN;
        _revealProgress = 0.0;
        _revealPending = true;
        _dirty = true;
        UpdateCursor();
        Render();
    }

    private bool CanInteract => _durationSeconds > 0.0;

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        HookXamlRoot(RootGrid.XamlRoot);
        RecreateBitmap();
        _dirty = true;
        Render();
    }

    private void OnRootUnloaded(object sender, RoutedEventArgs e)
    {
        _resizeTimer?.Stop();
        HookXamlRoot(null);
        _pixelStream?.Dispose();
        _pixelStream = null;
    }

    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e)
    {
        HookXamlRoot(RootGrid.XamlRoot);
        if (_bitmap is null)
        {
            RecreateBitmap();
            _dirty = true;
            Render();
            return;
        }

        // Debounce WriteableBitmap reallocations while the user drags a window border so the UI thread stays silky smooth.
        if (_resizeTimer is null && DispatcherQueue is not null)
        {
            _resizeTimer = DispatcherQueue.CreateTimer();
            _resizeTimer.Interval = TimeSpan.FromMilliseconds(65);
            _resizeTimer.IsRepeating = false;
            _resizeTimer.Tick += (_, _) =>
            {
                RecreateBitmap();
                _dirty = true;
                Render();
            };
        }
        if (_resizeTimer is not null)
        {
            _resizeTimer.Stop();
            _resizeTimer.Start();
        }
        else
        {
            RecreateBitmap();
            _dirty = true;
            Render();
        }
    }

    private void HookXamlRoot(XamlRoot? xamlRoot)
    {
        if (ReferenceEquals(_hookedXamlRoot, xamlRoot)) return;
        if (_hookedXamlRoot is not null)
            _hookedXamlRoot.Changed -= OnXamlRootChanged;
        _hookedXamlRoot = xamlRoot;
        if (_hookedXamlRoot is not null)
            _hookedXamlRoot.Changed += OnXamlRootChanged;
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        RecreateBitmap();
        _dirty = true;
        Render();
    }

    private void OnRootPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOver = true;
        UpdateCursor();
    }

    private void OnRootPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOver = false;
        if (!_isScrubbing)
            UpdateCursor();
    }

    private void OnRootPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!CanInteract) return;

        var point = e.GetCurrentPoint(RootGrid);
        if (!point.Properties.IsLeftButtonPressed) return;

        _isScrubbing = true;
        _activePointerId = e.Pointer.PointerId;
        _dragStartX = point.Position.X;
        _dragStartSeconds = _positionSeconds;
        _scrubSeconds = _positionSeconds;

        RootGrid.CapturePointer(e.Pointer);
        UpdateCursor();
        e.Handled = true;
    }

    private void OnRootPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isScrubbing) return;
        if (_activePointerId is uint id && e.Pointer.PointerId != id) return;

        double target = ComputeScrubTarget(e.GetCurrentPoint(RootGrid).Position.X);
        _scrubSeconds = target;
        _positionSeconds = target;
        _dirty = true;
        Render();

        e.Handled = true;
        ScrubMoved?.Invoke(target);
    }

    private void OnRootPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isScrubbing) return;
        if (_activePointerId is uint id && e.Pointer.PointerId != id) return;

        double target = ComputeScrubTarget(e.GetCurrentPoint(RootGrid).Position.X);
        _scrubSeconds = target;
        _positionSeconds = target;
        _isScrubbing = false;
        _activePointerId = null;

        RootGrid.ReleasePointerCapture(e.Pointer);
        _dirty = true;
        Render();
        UpdateCursor();

        e.Handled = true;
        SeekRequested?.Invoke(target);
    }

    private void OnRootPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_isScrubbing) return;

        double target = _scrubSeconds;
        _isScrubbing = false;
        _activePointerId = null;
        _positionSeconds = target;
        _dirty = true;
        Render();
        UpdateCursor();

        SeekRequested?.Invoke(target);
    }

    private double ComputeScrubTarget(double currentX)
    {
        double width = RootGrid.ActualWidth;
        if (width <= 0.0 || !double.IsFinite(currentX))
            return _dragStartSeconds;

        // Pulling right moves backward in time; pulling left advances forward.
        double dx = currentX - _dragStartX;
        double deltaSec = -(dx / width) * _windowSeconds;
        return Math.Clamp(_dragStartSeconds + deltaSec, 0.0, _durationSeconds);
    }

    private void UpdateCursor()
    {
        if ((_isPointerOver || _isScrubbing) && CanInteract)
            ProtectedCursor = _scrubCursor ??= InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        else
            ProtectedCursor = null;
    }

    private void RecreateBitmap()
    {
        double logicalW = RootGrid.ActualWidth;
        double logicalH = RootGrid.ActualHeight;
        if (logicalW <= 0.0 || logicalH <= 0.0 || !double.IsFinite(logicalW) || !double.IsFinite(logicalH))
            return;

        double dpiScale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
        if (!double.IsFinite(dpiScale) || dpiScale <= 0.0) dpiScale = 1.0;

        double scale = Math.Clamp(dpiScale, 1.0, MaxScale);
        if (logicalW * scale > MaxBitmapWidth) scale = MaxBitmapWidth / logicalW;
        if (logicalH * scale > MaxBitmapHeight) scale = Math.Min(scale, MaxBitmapHeight / logicalH);

        int w = Math.Max(1, (int)Math.Round(logicalW * scale));
        int h = Math.Max(1, (int)Math.Round(logicalH * scale));
        _renderScale = scale;

        if (w == _bitmapWidth && h == _bitmapHeight && _bitmap is not null)
            return;

        _pixelStream?.Dispose();
        _pixelStream = null;

        _bitmapWidth = w;
        _bitmapHeight = h;
        _bitmap = new WriteableBitmap(w, h);
        _pixelStream = _bitmap.PixelBuffer.AsStream();
        _pixels = new byte[w * h * 4];
        WaveImage.Source = _bitmap;

        _playedLut = new uint[w];
        _upcomingLut = new uint[w];
        _baselineLut = new uint[w];
        _fadeLut = new float[w];

        double fadeZone = w * EdgeFadeFraction;
        for (int x = 0; x < w; x++)
        {
            double f = 1.0;
            if (fadeZone > 0.0)
            {
                if (x < fadeZone)
                {
                    double t = x / fadeZone;
                    f = t * t * (3.0 - 2.0 * t);
                }
                else if (x >= w - fadeZone)
                {
                    double t = (w - 1 - x) / fadeZone;
                    f = t * t * (3.0 - 2.0 * t);
                }
            }

            float fade = (float)Math.Clamp(f, 0.0, 1.0);
            _fadeLut[x] = fade;
            _playedLut[x] = _highContrast
                ? PackPremulBgra(CoverPlayedR, CoverPlayedG, CoverPlayedB, CoverPlayedA, fade)
                : PackPremulBgra(PlayedR, PlayedG, PlayedB, PlayedA, fade);
            _upcomingLut[x] = _highContrast
                ? PackPremulBgra(CoverUpcomingR, CoverUpcomingG, CoverUpcomingB, CoverUpcomingA, fade)
                : PackPremulBgra(UpcomingR, UpcomingG, UpcomingB, UpcomingA, fade);
            _baselineLut[x] = _highContrast
                ? PackPremulBgra(CoverBaselineR, CoverBaselineG, CoverBaselineB, CoverBaselineA, fade)
                : PackPremulBgra(BaselineR, BaselineG, BaselineB, BaselineA, fade);
        }
    }

    private void RebuildColorLuts()
    {
        int w = _fadeLut.Length;
        for (int x = 0; x < w; x++)
        {
            float fade = _fadeLut[x];
            _playedLut[x] = _highContrast
                ? PackPremulBgra(CoverPlayedR, CoverPlayedG, CoverPlayedB, CoverPlayedA, fade)
                : PackPremulBgra(PlayedR, PlayedG, PlayedB, PlayedA, fade);
            _upcomingLut[x] = _highContrast
                ? PackPremulBgra(CoverUpcomingR, CoverUpcomingG, CoverUpcomingB, CoverUpcomingA, fade)
                : PackPremulBgra(UpcomingR, UpcomingG, UpcomingB, UpcomingA, fade);
            _baselineLut[x] = _highContrast
                ? PackPremulBgra(CoverBaselineR, CoverBaselineG, CoverBaselineB, CoverBaselineA, fade)
                : PackPremulBgra(BaselineR, BaselineG, BaselineB, BaselineA, fade);
        }
    }

    private void Render()
    {
        if (_bitmap is null || _bitmapWidth <= 0 || _bitmapHeight <= 0)
        {
            _dirty = true;
            return;
        }

        int w = _bitmapWidth;
        int h = _bitmapHeight;
        int centerX = w / 2;
        int baseRow = (h / 2) * w;

        Array.Clear(_pixels, 0, _pixels.Length);
        Span<uint> pixels32 = MemoryMarshal.Cast<byte, uint>(_pixels.AsSpan());

        uint[] playedLut = _playedLut;
        uint[] upcomingLut = _upcomingLut;
        uint[] baselineLut = _baselineLut;
        float[] fadeLut = _fadeLut;

        double pos = _positionSeconds;
        double duration = _durationSeconds;
        double window = _windowSeconds;
        double pxPerSec = w / window;
        double secPerPx = window / w;

        if (_validCount == 0 || duration <= 0.0)
        {
            for (int x = 0; x < w; x++)
                pixels32[baseRow + x] = baselineLut[x];
            PresentBitmap(pos);
            return;
        }

        // Draw subtle 1 px baseline across out-of-range regions (before t=0 and after EOF).
        double zeroX = centerX - pos * pxPerSec;
        double endX = centerX + (duration - pos) * pxPerSec;
        int leftEnd = zeroX <= 0.0 ? 0 : zeroX >= w ? w : (int)Math.Ceiling(zeroX);
        int rightStart = endX <= 0.0 ? 0 : endX >= w ? w : (int)Math.Floor(endX);

        for (int x = 0; x < leftEnd; x++)
            pixels32[baseRow + x] = baselineLut[x];
        for (int x = rightStart; x < w; x++)
            pixels32[baseRow + x] = baselineLut[x];

        // Scale bar geometry with DPI so capsule pill bars stay crisp at 100%-200%.
        int barW = Math.Max(3, (int)Math.Round(4.0 * _renderScale));
        int gapW = Math.Max(1, (int)Math.Round(2.0 * _renderScale));
        int stride = barW + gapW;
        int halfBarPx = barW / 2;
        int minBarH = barW;
        double maxBarH = h * HeightFillFraction;

        // Time-anchored bar slots prevent shimmer and glide smoothly past the center playhead.
        double secPerStride = stride * secPerPx;
        double halfSampleSec = secPerStride * 0.5;
        double posSlots = pos / secPerStride;
        long centerSlot = (long)Math.Floor(posSlots);
        int shiftPx = (int)Math.Round((posSlots - centerSlot) * stride);

        int mMin = (int)Math.Floor((double)(-centerX + shiftPx + halfBarPx - barW) / stride) - 1;
        int mMax = (int)Math.Ceiling((double)(w - centerX + shiftPx + halfBarPx) / stride) + 1;

        float[] peaks = _peaks;
        int validCount = _validCount;
        double peaksPerSec = _peaksPerSecond;

        for (int m = mMin; m <= mMax; m++)
        {
            long slot = centerSlot + m;
            double barT = slot * secPerStride;
            if (barT < 0.0 || barT > duration) continue;

            int x0 = centerX + m * stride - shiftPx - halfBarPx;
            int x1 = x0 + barW;
            int cx0 = x0 < 0 ? 0 : x0;
            int cx1 = x1 > w ? w : x1;
            if (cx0 >= cx1) continue;

            double f0 = (barT - halfSampleSec) * peaksPerSec;
            double f1 = (barT + halfSampleSec) * peaksPerSec;
            float peak;
            bool hasSample = true;

            if (f1 - f0 < 1.0)
            {
                // Zoomed tighter than one peak bucket: interpolate for smooth contours.
                double fc = barT * peaksPerSec;
                if (fc < -0.5 || fc >= validCount - 0.5)
                {
                    hasSample = false;
                    peak = 0f;
                }
                else
                {
                    int i0 = Math.Clamp((int)Math.Floor(fc), 0, validCount - 1);
                    int i1 = i0 + 1 < validCount ? i0 + 1 : i0;
                    float frac = (float)Math.Clamp(fc - i0, 0.0, 1.0);
                    peak = peaks[i0] + (peaks[i1] - peaks[i0]) * frac;
                }
            }
            else
            {
                int i0 = (int)Math.Floor(f0);
                int i1 = (int)Math.Floor(f1);
                if (i1 < 0 || i0 >= validCount)
                {
                    hasSample = false;
                    peak = 0f;
                }
                else
                {
                    if (i0 < 0) i0 = 0;
                    if (i1 >= validCount) i1 = validCount - 1;
                    peak = 0f;
                    for (int i = i0; i <= i1; i++)
                    {
                        float v = peaks[i];
                        if (v > peak) peak = v;
                    }
                }
            }

            if (!hasSample)
            {
                int bx0 = x0 < 0 ? 0 : x0;
                int bx1 = x0 + stride;
                if (bx1 > w) bx1 = w;
                for (int x = bx0; x < bx1; x++)
                    pixels32[baseRow + x] = baselineLut[x];
                continue;
            }

            float clampedPeak = float.IsFinite(peak) ? Math.Clamp(peak, 0f, 1f) : 0f;
            if (_revealProgress < 0.999)
            {
                double t = 1.0 - Math.Pow(1.0 - Math.Clamp(_revealProgress, 0.0, 1.0), 3.0);
                double halfRevealPx = (w * 0.5) * t;
                double distPx = Math.Abs((x0 + x1) * 0.5 - centerX);
                double edgeW = Math.Max(24.0, w * 0.14);
                double rf = Math.Clamp((halfRevealPx - distPx + edgeW) / edgeW, 0.0, 1.0);
                rf = rf * rf * (3.0 - 2.0 * rf);
                if (rf <= 0.005)
                {
                    int bx0 = x0 < 0 ? 0 : x0;
                    int bx1 = x0 + stride;
                    if (bx1 > w) bx1 = w;
                    for (int x = bx0; x < bx1; x++)
                        pixels32[baseRow + x] = baselineLut[x];
                    continue;
                }
                clampedPeak *= (float)rf;
            }
            int barH = (int)Math.Round(clampedPeak * maxBarH);
            if (barH < minBarH) barH = minBarH;
            if (barH > h) barH = h;

            int y0 = (h - barH) / 2;
            int y1 = y0 + barH;

            // Vertical capsule SDF with pixel-center symmetry so short bars form clean circular dots.
            float radius = MathF.Min(barW, barH) * 0.5f;
            float cx = (x0 + x1 - 1) * 0.5f;
            float cy = (y0 + y1 - 1) * 0.5f;
            float halfSeg = MathF.Max(0f, (barH - barW) * 0.5f);
            float cyTop = cy - halfSeg;
            float cyBot = cy + halfSeg;

            for (int y = y0; y < y1; y++)
            {
                int row = y * w;
                if (y >= cyTop && y <= cyBot)
                {
                    for (int x = cx0; x < cx1; x++)
                        pixels32[row + x] = x < centerX ? playedLut[x] : upcomingLut[x];
                }
                else
                {
                    float dy = y < cyTop ? (cyTop - y) : (y - cyBot);
                    float dySq = dy * dy;
                    for (int x = cx0; x < cx1; x++)
                    {
                        float dx = x - cx;
                        float dist = MathF.Sqrt(dx * dx + dySq) - radius;
                        float coverage = Math.Clamp(0.5f - dist, 0f, 1f);
                        if (coverage <= 0.001f) continue;

                        bool isPlayed = x < centerX;
                        if (coverage >= 0.999f)
                        {
                            pixels32[row + x] = isPlayed ? playedLut[x] : upcomingLut[x];
                        }
                        else
                        {
                            float alpha = fadeLut[x] * coverage;
                            pixels32[row + x] = isPlayed
                                ? (_highContrast
                                    ? PackPremulBgra(CoverPlayedR, CoverPlayedG, CoverPlayedB, CoverPlayedA, alpha)
                                    : PackPremulBgra(PlayedR, PlayedG, PlayedB, PlayedA, alpha))
                                : (_highContrast
                                    ? PackPremulBgra(CoverUpcomingR, CoverUpcomingG, CoverUpcomingB, CoverUpcomingA, alpha)
                                    : PackPremulBgra(UpcomingR, UpcomingG, UpcomingB, UpcomingA, alpha));
                        }
                    }
                }
            }
        }

        // Draw markers in the visible time window as colored vertical lines + top dot.
        if (_markers.Length > 0)
        {
            int lineW = Math.Max(2, (int)Math.Round(1.75 * _renderScale));
            int halfLine = lineW / 2;
            float dotR = MathF.Max(3f, (float)(3.5 * _renderScale));
            float dotCy = dotR + (float)(2.0 * _renderScale);
            int dotY0 = Math.Max(0, (int)MathF.Floor(dotCy - dotR - 1f));
            int dotY1 = Math.Min(h, (int)MathF.Ceiling(dotCy + dotR + 1f));
            int lineTop = Math.Min(h, (int)MathF.Ceiling(dotCy + dotR * 0.5f));
            int lineBot = Math.Max(lineTop, h - Math.Max(2, (int)Math.Round(3.0 * _renderScale)));

            for (int i = 0; i < _markers.Length; i++)
            {
                var mk = _markers[i];
                double mx = centerX + (mk.TimeSeconds - pos) * pxPerSec;
                double mxEnd = mk.DurationSeconds > 0.0 ? centerX + (mk.TimeSeconds + mk.DurationSeconds - pos) * pxPerSec : mx;
                if (mxEnd < -dotR - 2 || mx >= w + dotR + 2) continue;

                // Soft tinted span fill for duration markers.
                if (mk.DurationSeconds > 0.0 && mxEnd > mx + 1.0)
                {
                    int rx0 = Math.Max(0, (int)Math.Floor(mx));
                    int rx1 = Math.Min(w, (int)Math.Ceiling(mxEnd));
                    for (int y = lineTop; y < lineBot; y++)
                    {
                        int row = y * w;
                        for (int x = rx0; x < rx1; x++)
                        {
                            float fade = fadeLut[x];
                            if (fade <= 0.01f) continue;
                            pixels32[row + x] = AlphaBlendOver(pixels32[row + x], mk.R, mk.G, mk.B, 46, fade);
                        }
                    }
                    // End boundary tick
                    if (mxEnd >= 0 && mxEnd < w)
                    {
                        int ex = (int)Math.Round(mxEnd);
                        int ex0 = Math.Max(0, ex - halfLine);
                        int ex1 = Math.Min(w, ex0 + lineW);
                        for (int y = lineTop; y < lineBot; y++)
                        {
                            int row = y * w;
                            for (int x = ex0; x < ex1; x++)
                            {
                                float fade = fadeLut[x];
                                if (fade <= 0.01f) continue;
                                pixels32[row + x] = AlphaBlendOver(pixels32[row + x], mk.R, mk.G, mk.B, 145, fade);
                            }
                        }
                    }
                }

                if (mx < -dotR - 2 || mx >= w + dotR + 2) continue;

                int ix = (int)Math.Round(mx);
                int lx0 = Math.Max(0, ix - halfLine);
                int lx1 = Math.Min(w, lx0 + lineW);
                for (int y = lineTop; y < lineBot; y++)
                {
                    int row = y * w;
                    for (int x = lx0; x < lx1; x++)
                    {
                        float fade = fadeLut[x];
                        if (fade <= 0.01f) continue;
                        pixels32[row + x] = AlphaBlendOver(pixels32[row + x], mk.R, mk.G, mk.B, 195, fade);
                    }
                }

                int dx0 = Math.Max(0, (int)MathF.Floor((float)mx - dotR - 1f));
                int dx1 = Math.Min(w, (int)MathF.Ceiling((float)mx + dotR + 1f));
                for (int y = dotY0; y < dotY1; y++)
                {
                    float dy = y - dotCy;
                    float dySq = dy * dy;
                    int row = y * w;
                    for (int x = dx0; x < dx1; x++)
                    {
                        float dx = x - (float)mx;
                        float dist = MathF.Sqrt(dx * dx + dySq) - dotR;
                        float cov = Math.Clamp(0.5f - dist, 0f, 1f);
                        if (cov <= 0.001f) continue;
                        float fade = fadeLut[x] * cov;
                        pixels32[row + x] = AlphaBlendOver(pixels32[row + x], mk.R, mk.G, mk.B, 250, fade);
                    }
                }
            }
        }

        PresentBitmap(pos);
    }

    private static uint AlphaBlendOver(uint dstPremul, byte sr, byte sg, byte sb, byte sa, float mul)
    {
        float a = (sa / 255f) * mul;
        if (a <= 0.001f) return dstPremul;
        if (a >= 0.999f) return PackPremulBgra(sr, sg, sb, 255, 1f);

        float invA = 1f - a;
        float db = dstPremul & 0xFFu;
        float dg = (dstPremul >> 8) & 0xFFu;
        float dr = (dstPremul >> 16) & 0xFFu;
        float da = (dstPremul >> 24) & 0xFFu;

        uint outA = (uint)Math.Clamp((int)MathF.Round(a * 255f + da * invA), 0, 255);
        uint outR = (uint)Math.Clamp((int)MathF.Round(sr * a + dr * invA), 0, (int)outA);
        uint outG = (uint)Math.Clamp((int)MathF.Round(sg * a + dg * invA), 0, (int)outA);
        uint outB = (uint)Math.Clamp((int)MathF.Round(sb * a + db * invA), 0, (int)outA);
        return outB | (outG << 8) | (outR << 16) | (outA << 24);
    }

    private void PresentBitmap(double renderedPos)
    {
        if (_bitmap is null) return;

        _pixelStream ??= _bitmap.PixelBuffer.AsStream();
        if (_pixelStream.CanSeek)
            _pixelStream.Position = 0;
        _pixelStream.Write(_pixels, 0, _pixels.Length);
        _bitmap.Invalidate();

        _lastRenderedPos = renderedPos;
        _dirty = false;
    }

    private static uint PackPremulBgra(byte r, byte g, byte b, byte a, float fade)
    {
        uint af = (uint)Math.Clamp((int)Math.Round(a * fade), 0, 255);
        float mul = a == 255 ? fade : af / 255f;
        uint rf = (uint)Math.Clamp((int)Math.Round(r * mul), 0, (int)af);
        uint gf = (uint)Math.Clamp((int)Math.Round(g * mul), 0, (int)af);
        uint bf = (uint)Math.Clamp((int)Math.Round(b * mul), 0, (int)af);
        return bf | (gf << 8) | (rf << 16) | (af << 24);
    }

    private static double SanitizeNonNegative(double value)
    {
        if (!double.IsFinite(value) || value < 0.0) return 0.0;
        return value;
    }
}
