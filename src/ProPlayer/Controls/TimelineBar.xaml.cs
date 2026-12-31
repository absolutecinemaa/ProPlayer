using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using ProPlayer.Media;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace ProPlayer.Controls;

/// <summary>
/// Lightweight timeline scrubber with hover preview, integrated track markers, magnetic snap, and smooth expansion.
/// </summary>
public sealed partial class TimelineBar : UserControl
{
    private const double ThumbHalfWidth = 8.5;
    private const double ThumbHaloHalfWidth = 15.0;
    private const double ThumbHoverRadius = 13.0;
    private const double MarkerCanvasHeight = 30.0;
    private const double MarkerRestWidth = 5.0;
    private const double MarkerRestHeight = 6.0;
    private const double MarkerExpandedHeight = 9.0;
    private const double MarkerSnappedWidth = 6.0;
    private const double MarkerSnappedHeight = 13.0;
    private const double MarkerSnappedScale = 1.08;
    private const double MarkerGlowWidth = 14.0;
    private const double SnapRadiusPx = 10.0;

    private enum ThumbVisualState { Normal, Hovered, Scrubbing }

    private sealed class MarkerItem
    {
        public Marker Marker { get; }
        public double Frac { get; }
        public Border Visual { get; }
        public ScaleTransform Scale { get; }
        public Storyboard? ActiveStoryboard { get; set; }

        public MarkerItem(Marker marker, double frac, Border visual, ScaleTransform scale)
        {
            Marker = marker;
            Frac = frac;
            Visual = visual;
            Scale = scale;
        }
    }

    private static readonly SolidColorBrush MarkerBorderBrush = new(Color.FromArgb(0xCC, 0x0A, 0x0C, 0x10));
    private static readonly SolidColorBrush MarkerSnappedBorderBrush = new(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush ThumbBorderBrush = new(Color.FromArgb(0x45, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush ThumbHaloWhiteBrush = new(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush MarkerRedBrush = new(Color.FromArgb(255, 255, 69, 58));
    private static readonly SolidColorBrush MarkerOrangeBrush = new(Color.FromArgb(255, 255, 159, 10));
    private static readonly SolidColorBrush MarkerYellowBrush = new(Color.FromArgb(255, 255, 214, 10));
    private static readonly SolidColorBrush MarkerGreenBrush = new(Color.FromArgb(255, 48, 209, 88));
    private static readonly SolidColorBrush MarkerBlueBrush = new(Color.FromArgb(255, 10, 132, 255));
    private static readonly SolidColorBrush MarkerPurpleBrush = new(Color.FromArgb(255, 191, 90, 242));
    private static readonly SolidColorBrush MarkerPinkBrush = new(Color.FromArgb(255, 255, 55, 95));
    private static readonly SolidColorBrush MarkerWhiteBrush = new(Color.FromArgb(255, 242, 242, 247));

    private readonly List<Marker> _markers = new();
    private readonly List<MarkerItem> _markerItems = new();
    private MarkerItem? _snappedItem;
    private Storyboard? _markerGlowStoryboard;
    private double _durationSeconds;
    private double _positionSeconds;
    private double _bufferedSeconds;
    private double _markersDurationUs;
    private double _scrubSeconds;
    private double _scrubFrac;
    private double _hoverFrac;
    private double _thumbCenterX;
    private double _lastPointerX;
    private double _lastRawPointerX;
    private const double FineDragScale = 0.125;

    private static bool IsCtrlDown() =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & CoreVirtualKeyStates.Down) != 0;
    private ThumbVisualState _thumbVisualState = ThumbVisualState.Normal;
    private bool _isInteractive = true;
    private bool _isScrubbing;
    private bool _isPointerOver;
    private bool _isExpanded;
    private uint? _activePointerId;
    private InputSystemCursor? _handCursor;

    public TimelineBar()
    {
        InitializeComponent();
    }

    /// <summary>Total media duration in seconds.</summary>
    public double DurationSeconds
    {
        get => _durationSeconds;
        set
        {
            double sanitized = SanitizeNonNegative(value);
            if (sanitized == _durationSeconds) return;
            _durationSeconds = sanitized;
            if (_durationSeconds <= 0.0)
                CancelScrubAndHideHover();
            UpdateProgressVisual();
            UpdateBufferFill();
            if (_markersDurationUs <= 0.0)
                RebuildMarkers();
            UpdateCursor();
        }
    }

    /// <summary>Current playback position in seconds. Skips visual updates while scrubbing.</summary>
    public double PositionSeconds
    {
        get => _positionSeconds;
        set
        {
            double sanitized = SanitizeNonNegative(value);
            _positionSeconds = sanitized;
            if (!_isScrubbing)
                UpdateProgressVisual();
        }
    }

    /// <summary>Buffered playback position in seconds for the buffer fill indicator.</summary>
    public double BufferedSeconds
    {
        get => _bufferedSeconds;
        set
        {
            double clamped = value > 0 && !double.IsNaN(value) && !double.IsInfinity(value) ? value : 0;
            if (Math.Abs(clamped - _bufferedSeconds) < 0.05 && !(clamped == 0 && _bufferedSeconds != 0))
                return;
            _bufferedSeconds = clamped;
            UpdateBufferFill();
        }
    }

    /// <summary>Whether pointer scrubbing and hover feedback are active.</summary>
    public bool IsInteractive
    {
        get => _isInteractive;
        set
        {
            if (_isInteractive == value) return;
            _isInteractive = value;
            if (!_isInteractive)
            {
                CancelScrubAndHideHover();
                BufferFill.Width = 0.0;
            }
            else
            {
                UpdateBufferFill();
                if (_isPointerOver && _durationSeconds > 0.0)
                    SetExpanded(true);
            }
            UpdateCursor();
        }
    }

    /// <summary>True while the user is pressing or dragging the timeline.</summary>
    public bool IsScrubbing => _isScrubbing;

    /// <summary>Currently snapped marker while hovering or scrubbing within the magnetic snap radius, or null.</summary>
    public Marker? SnappedMarker { get; private set; }

    /// <summary>Raised when a click or drag completes with the target position in seconds.</summary>
    public event Action<double>? SeekRequested;

    /// <summary>Raised while scrubbing with (seconds, normalizedFraction, localX).</summary>
    public event Action<double, double, double>? ScrubMoved;

    /// <summary>Raised while hovering (not scrubbing) with (seconds, normalizedFraction, localX).</summary>
    public event Action<double, double, double>? HoverMoved;

    /// <summary>Raised when the pointer leaves the interactive timeline.</summary>
    public event Action? HoverExited;

    /// <summary>Replaces displayed marker ticks using <paramref name="durationUs"/> (falls back to <see cref="DurationSeconds"/>).</summary>
    public void SetMarkers(IReadOnlyList<Marker> markers, double durationUs)
    {
        _markers.Clear();
        _markersDurationUs = SanitizeNonNegative(durationUs);
        if (markers is not null)
        {
            for (int i = 0; i < markers.Count; i++)
            {
                var marker = markers[i];
                if (marker is not null)
                    _markers.Add(marker);
            }
        }
        RebuildMarkers();
    }

    private readonly List<(double StartFrac, double EndFrac, Border Bar)> _markerRanges = new();
    private double? _inSeconds;
    private double? _outSeconds;

    /// <summary>Updates the I/O selection range (in seconds) highlighted on the timeline.</summary>
    public void SetInOutRange(double? inSeconds, double? outSeconds)
    {
        _inSeconds = inSeconds;
        _outSeconds = outSeconds;
        if (!inSeconds.HasValue)
        {
            InOutRangeBar.Visibility = Visibility.Collapsed;
            InOutRangeBar.Width = 0;
            InOutRangeBar.Opacity = 0;
            return;
        }
        InOutRangeBar.Visibility = Visibility.Visible;
        UpdateInOutVisual();
    }

    /// <summary>Animates the blinking I/O range highlight when an In point is active.</summary>
    public void TickInOutPulse(double nowSeconds)
    {
        if (!_inSeconds.HasValue || _durationSeconds <= 0.0) return;
        UpdateInOutVisual();
        InOutRangeBar.Opacity = 0.30 + 0.55 * (0.5 + 0.5 * Math.Sin(nowSeconds * 6.5));
    }

    private void UpdateInOutVisual()
    {
        if (!_inSeconds.HasValue || _durationSeconds <= 0.0) return;
        double width = RootGrid.ActualWidth;
        if (width <= 0.0) return;
        double endSec = _outSeconds ?? _positionSeconds;
        double a = Math.Clamp(Math.Min(_inSeconds.Value, endSec) / _durationSeconds, 0.0, 1.0);
        double b = Math.Clamp(Math.Max(_inSeconds.Value, endSec) / _durationSeconds, 0.0, 1.0);
        double x0 = a * width;
        double x1 = b * width;
        InOutRangeBar.Margin = new Thickness(x0, 0, 0, 0);
        InOutRangeBar.Width = Math.Max(4.0, x1 - x0);
    }

    /// <summary>Removes all marker ticks from the timeline.</summary>
    public void ClearMarkers()
    {
        _markers.Clear();
        _markersDurationUs = 0.0;
        StopAllMarkerAnimations();
        _markerItems.Clear();
        _markerRanges.Clear();
        _snappedItem = null;
        SnappedMarker = null;
        MarkerCanvas.Children.Clear();
        MarkerRangeCanvas.Children.Clear();
        UpdateMarkerGlow(null);
        UpdateThumbMarkerAccent();
    }

    private bool CanInteract => _isInteractive && _durationSeconds > 0.0;

    private void OnTrackPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOver = true;
        UpdateCursor();
        if (!CanInteract) return;

        if (!_isScrubbing)
        {
            double width = RootGrid.ActualWidth;
            ComputePointerPosition(e, out double rawSeconds, out double rawFrac, out double rawLocalX);
            var snapped = ResolvePosition(rawSeconds, rawFrac, rawLocalX, width, out _, out double frac, out double localX);
            _lastPointerX = rawLocalX;
            _hoverFrac = frac;
            HoverFill.Width = localX;
            SetSnappedMarker(snapped);
            SetExpanded(true);
            UpdateThumbState(localX);
        }
        else
        {
            SetExpanded(true);
        }
    }

    private void OnTrackPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOver = false;
        if (_isScrubbing) return;

        HoverFill.Width = 0.0;
        SetExpanded(false);
        SetSnappedMarker(null);
        SetThumbState(ThumbVisualState.Normal);
        HoverExited?.Invoke();
    }

    private void OnTrackPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!CanInteract) return;

        var point = e.GetCurrentPoint(RootGrid);
        if (!point.Properties.IsLeftButtonPressed) return;

        double width = RootGrid.ActualWidth;
        ComputePointerPosition(point.Position.X, out double rawSeconds, out double rawFrac, out double rawLocalX);
        var snapped = ResolvePosition(rawSeconds, rawFrac, rawLocalX, width, out double seconds, out double frac, out double localX);
        _isScrubbing = true;
        _activePointerId = e.Pointer.PointerId;
        _lastPointerX = rawLocalX;
        _lastRawPointerX = point.Position.X;
        _scrubSeconds = seconds;
        _scrubFrac = frac;
        _hoverFrac = frac;
        _positionSeconds = seconds;

        RootGrid.CapturePointer(e.Pointer);
        HoverFill.Width = 0.0;
        SetSnappedMarker(snapped);
        SetExpanded(true);
        ApplyProgressFraction(frac, width);
        SetThumbState(ThumbVisualState.Scrubbing);

        e.Handled = true;
        ScrubMoved?.Invoke(seconds, frac, localX);
    }

    private void OnTrackPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!CanInteract)
        {
            HoverFill.Width = 0.0;
            SetSnappedMarker(null);
            SetThumbState(ThumbVisualState.Normal);
            return;
        }

        if (_isScrubbing && _activePointerId is uint id && e.Pointer.PointerId != id)
            return;

        double width = RootGrid.ActualWidth;
        double pointerX = e.GetCurrentPoint(RootGrid).Position.X;
        bool fine = _isScrubbing && IsCtrlDown() && width > 0.0;
        double rawSeconds, rawFrac, rawLocalX;
        if (fine)
        {
            double deltaX = pointerX - _lastRawPointerX;
            double nextFrac = Math.Clamp(_scrubFrac + (deltaX * FineDragScale) / width, 0.0, 1.0);
            rawFrac = nextFrac;
            rawLocalX = nextFrac * width;
            rawSeconds = _durationSeconds > 0.0 ? nextFrac * _durationSeconds : 0.0;
        }
        else
        {
            ComputePointerPosition(pointerX, out rawSeconds, out rawFrac, out rawLocalX);
        }
        _lastRawPointerX = pointerX;

        MarkerItem? snapped = fine
            ? null
            : ResolvePosition(rawSeconds, rawFrac, rawLocalX, width, out rawSeconds, out rawFrac, out rawLocalX);
        double seconds = rawSeconds, frac = rawFrac, localX = rawLocalX;
        _lastPointerX = localX;
        _hoverFrac = frac;

        if (_isScrubbing)
        {
            _scrubSeconds = seconds;
            _scrubFrac = frac;
            _positionSeconds = seconds;
            HoverFill.Width = 0.0;
            SetSnappedMarker(snapped);
            ApplyProgressFraction(frac, width);
            SetThumbState(ThumbVisualState.Scrubbing);
            e.Handled = true;
            ScrubMoved?.Invoke(seconds, frac, localX);
        }
        else
        {
            HoverFill.Width = _isPointerOver ? localX : 0.0;
            SetSnappedMarker(_isPointerOver ? snapped : null);
            UpdateThumbState(localX);
            HoverMoved?.Invoke(seconds, frac, localX);
        }
    }

    private void OnTrackPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isScrubbing) return;
        if (_activePointerId is uint id && e.Pointer.PointerId != id) return;

        double width = RootGrid.ActualWidth;
        double pointerX = e.GetCurrentPoint(RootGrid).Position.X;
        bool fine = IsCtrlDown() && width > 0.0;
        double rawSeconds, rawFrac, rawLocalX;
        if (fine)
        {
            double deltaX = pointerX - _lastRawPointerX;
            double nextFrac = Math.Clamp(_scrubFrac + (deltaX * FineDragScale) / width, 0.0, 1.0);
            rawFrac = nextFrac;
            rawLocalX = nextFrac * width;
            rawSeconds = _durationSeconds > 0.0 ? nextFrac * _durationSeconds : 0.0;
        }
        else
        {
            ComputePointerPosition(pointerX, out rawSeconds, out rawFrac, out rawLocalX);
        }
        _lastRawPointerX = pointerX;

        MarkerItem? snapped = fine
            ? null
            : ResolvePosition(rawSeconds, rawFrac, rawLocalX, width, out rawSeconds, out rawFrac, out rawLocalX);
        double seconds = rawSeconds, frac = rawFrac, localX = rawLocalX;
        _lastPointerX = localX;
        _scrubSeconds = seconds;
        _scrubFrac = frac;
        _hoverFrac = frac;
        _positionSeconds = seconds;
        _isScrubbing = false;
        _activePointerId = null;

        RootGrid.ReleasePointerCapture(e.Pointer);
        ApplyProgressFraction(frac, width);

        if (_isPointerOver && CanInteract)
        {
            HoverFill.Width = localX;
            SetSnappedMarker(snapped);
            UpdateThumbState(localX);
        }
        else
        {
            HoverFill.Width = 0.0;
            SetExpanded(false);
            SetSnappedMarker(null);
            SetThumbState(ThumbVisualState.Normal);
            HoverExited?.Invoke();
        }

        e.Handled = true;
        SeekRequested?.Invoke(seconds);
    }

    private void OnTrackPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_isScrubbing) return;

        double targetSeconds = _scrubSeconds;
        double targetFrac = _scrubFrac;
        _isScrubbing = false;
        _activePointerId = null;
        _positionSeconds = targetSeconds;

        double width = RootGrid.ActualWidth;
        ApplyProgressFraction(targetFrac, width);
        if (!_isPointerOver || !CanInteract)
        {
            HoverFill.Width = 0.0;
            SetExpanded(false);
            SetSnappedMarker(null);
            SetThumbState(ThumbVisualState.Normal);
            HoverExited?.Invoke();
        }
        else
        {
            double effectiveX = _snappedItem is not null && width > 0.0 ? _snappedItem.Frac * width : _lastPointerX;
            UpdateThumbState(effectiveX);
            UpdateThumbMarkerAccent();
        }

        SeekRequested?.Invoke(targetSeconds);
    }

    private void OnTrackSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double width = RootGrid.ActualWidth;
        if (_isScrubbing)
            ApplyProgressFraction(_scrubFrac, width);
        else
            UpdateProgressVisual();

        UpdateBufferFill();

        HoverFill.Width = _isPointerOver && !_isScrubbing && CanInteract && width > 0.0
            ? Math.Clamp(_hoverFrac, 0.0, 1.0) * width
            : 0.0;

        RepositionMarkers();
        UpdateThumbMarkerAccent();
    }

    private void CancelScrubAndHideHover()
    {
        if (_isScrubbing)
        {
            _isScrubbing = false;
            _activePointerId = null;
            RootGrid.ReleasePointerCaptures();
            UpdateProgressVisual();
        }

        HoverFill.Width = 0.0;
        SetExpanded(false);
        SetSnappedMarker(null);
        SetThumbState(ThumbVisualState.Normal);
        HoverExited?.Invoke();
    }

    private void ComputePointerPosition(PointerRoutedEventArgs e, out double seconds, out double frac, out double localX)
    {
        ComputePointerPosition(e.GetCurrentPoint(RootGrid).Position.X, out seconds, out frac, out localX);
    }

    private void ComputePointerPosition(double rawX, out double seconds, out double frac, out double localX)
    {
        double width = RootGrid.ActualWidth;
        if (width <= 0.0 || double.IsNaN(rawX))
        {
            localX = 0.0;
            frac = 0.0;
            seconds = 0.0;
            return;
        }

        localX = Math.Clamp(rawX, 0.0, width);
        frac = localX / width;
        seconds = frac * _durationSeconds;
    }

    private void UpdateProgressVisual()
    {
        double width = RootGrid.ActualWidth;
        double frac = _durationSeconds > 0.0 ? Math.Clamp(_positionSeconds / _durationSeconds, 0.0, 1.0) : 0.0;
        ApplyProgressFraction(frac, width);
    }

    private void UpdateBufferFill()
    {
        if (!_isInteractive)
        {
            BufferFill.Width = 0.0;
            return;
        }

        double width = RootGrid.ActualWidth;
        if (width <= 0.0 || double.IsNaN(width))
            return;

        double frac = _durationSeconds > 0.0 ? Math.Clamp(_bufferedSeconds / _durationSeconds, 0.0, 1.0) : 0.0;
        BufferFill.Width = frac * width;
    }

    private void ApplyProgressFraction(double frac, double width)
    {
        if (width <= 0.0 || double.IsNaN(width))
        {
            _thumbCenterX = 0.0;
            ProgressFill.Width = 0.0;
            Canvas.SetLeft(Thumb, -ThumbHalfWidth);
            Canvas.SetLeft(ThumbHalo, -ThumbHaloHalfWidth);
            return;
        }

        double x = Math.Clamp(frac, 0.0, 1.0) * width;
        _thumbCenterX = x;
        ProgressFill.Width = x;
        Canvas.SetLeft(Thumb, x - ThumbHalfWidth);
        Canvas.SetLeft(ThumbHalo, x - ThumbHaloHalfWidth);

        if (_isPointerOver && !_isScrubbing && CanInteract)
            UpdateThumbState(_snappedItem is not null ? _snappedItem.Frac * width : _lastPointerX);
        UpdateThumbMarkerAccent();
    }

    private void UpdateThumbState(double pointerX)
    {
        if (!CanInteract || !_isPointerOver)
        {
            SetThumbState(ThumbVisualState.Normal);
            return;
        }

        bool nearThumb = Math.Abs(pointerX - _thumbCenterX) <= ThumbHoverRadius;
        SetThumbState(nearThumb ? ThumbVisualState.Hovered : ThumbVisualState.Normal);
    }

    private void SetThumbState(ThumbVisualState state)
    {
        if (_thumbVisualState == state) return;
        _thumbVisualState = state;

        var (targetScale, targetHaloOpacity, durationMs) = state switch
        {
            ThumbVisualState.Scrubbing => (1.32, 0.38, 100),
            ThumbVisualState.Hovered => (1.24, 0.30, 120),
            _ => (1.0, 0.0, 120),
        };

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(durationMs));

        var scaleXAnim = new DoubleAnimation { To = targetScale, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(scaleXAnim, ThumbScale);
        Storyboard.SetTargetProperty(scaleXAnim, "ScaleX");

        var scaleYAnim = new DoubleAnimation { To = targetScale, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(scaleYAnim, ThumbScale);
        Storyboard.SetTargetProperty(scaleYAnim, "ScaleY");

        var haloAnim = new DoubleAnimation { To = targetHaloOpacity, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(haloAnim, ThumbHalo);
        Storyboard.SetTargetProperty(haloAnim, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(scaleXAnim);
        sb.Children.Add(scaleYAnim);
        sb.Children.Add(haloAnim);
        sb.Begin();
    }

    private MarkerItem? FindSnapMarker(double localX, double width)
    {
        if (width <= 0.0 || double.IsNaN(width) || _markerItems.Count == 0)
            return null;

        MarkerItem? best = null;
        double bestDist = double.PositiveInfinity;
        for (int i = 0; i < _markerItems.Count; i++)
        {
            var item = _markerItems[i];
            double dist = Math.Abs(localX - item.Frac * width);
            if (dist <= SnapRadiusPx && dist < bestDist)
            {
                bestDist = dist;
                best = item;
            }
        }
        return best;
    }

    private MarkerItem? ResolvePosition(
        double rawSeconds,
        double rawFrac,
        double rawLocalX,
        double width,
        out double seconds,
        out double frac,
        out double localX)
    {
        var snapped = FindSnapMarker(rawLocalX, width);
        if (snapped is not null)
        {
            frac = snapped.Frac;
            localX = width > 0.0 ? frac * width : 0.0;
            double markerSeconds = Math.Max(0.0, snapped.Marker.TimeUs / 1_000_000.0);
            seconds = _durationSeconds > 0.0 ? Math.Min(markerSeconds, _durationSeconds) : markerSeconds;
            return snapped;
        }

        seconds = rawSeconds;
        frac = rawFrac;
        localX = rawLocalX;
        return null;
    }

    private void SetSnappedMarker(MarkerItem? snapped)
    {
        if (ReferenceEquals(_snappedItem, snapped))
        {
            UpdateThumbMarkerAccent();
            return;
        }

        var previous = _snappedItem;
        _snappedItem = snapped;
        SnappedMarker = snapped?.Marker;

        if (previous is not null)
            ApplyMarkerVisual(previous, isSnapped: false, isExpanded: _isExpanded, animate: true);

        if (snapped is not null)
            ApplyMarkerVisual(snapped, isSnapped: true, isExpanded: _isExpanded, animate: true);

        UpdateMarkerGlow(snapped);
        UpdateThumbMarkerAccent();
    }

    private void RebuildMarkers()
    {
        StopAllMarkerAnimations();
        _markerItems.Clear();
        _markerRanges.Clear();
        MarkerCanvas.Children.Clear();
        MarkerRangeCanvas.Children.Clear();
        _snappedItem = null;
        SnappedMarker = null;

        double effectiveDurationUs = _markersDurationUs > 0.0 ? _markersDurationUs : _durationSeconds * 1_000_000.0;
        if (effectiveDurationUs <= 0.0 || _markers.Count == 0)
        {
            UpdateMarkerGlow(null);
            UpdateThumbMarkerAccent();
            return;
        }

        double width = RootGrid.ActualWidth;
        for (int i = 0; i < _markers.Count; i++)
        {
            var marker = _markers[i];
            double frac = Math.Clamp(marker.TimeUs / effectiveDurationUs, 0.0, 1.0);
            var scale = new ScaleTransform { ScaleX = 1.0, ScaleY = 1.0 };
            var tick = new Border
            {
                Background = BrushFor(marker.Color),
                BorderBrush = MarkerBorderBrush,
                BorderThickness = new Thickness(1.0),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = scale,
            };
            var item = new MarkerItem(marker, frac, tick, scale);
            ApplyMarkerVisual(item, isSnapped: false, isExpanded: _isExpanded, animate: false);
            _markerItems.Add(item);
            MarkerCanvas.Children.Add(tick);

            if (marker.DurationUs > 0)
            {
                double endFrac = Math.Clamp((marker.TimeUs + marker.DurationUs) / effectiveDurationUs, frac, 1.0);
                var rangeBar = new Border
                {
                    Height = 7,
                    CornerRadius = new CornerRadius(3.5),
                    Background = BrushFor(marker.Color),
                    Opacity = 0.60,
                    IsHitTestVisible = false,
                };
                Canvas.SetTop(rangeBar, (MarkerCanvasHeight - 7.0) * 0.5);
                if (width > 0.0)
                {
                    Canvas.SetLeft(rangeBar, frac * width);
                    rangeBar.Width = Math.Max(4.0, (endFrac - frac) * width);
                }
                _markerRanges.Add((frac, endFrac, rangeBar));
                MarkerRangeCanvas.Children.Add(rangeBar);
            }
        }

        if ((_isPointerOver || _isScrubbing) && CanInteract && width > 0.0)
        {
            SetSnappedMarker(FindSnapMarker(_lastPointerX, width));
        }
        else
        {
            UpdateMarkerGlow(null);
            UpdateThumbMarkerAccent();
        }
    }

    private void RepositionMarkers()
    {
        if (_markerItems.Count == 0) return;

        double effectiveDurationUs = _markersDurationUs > 0.0 ? _markersDurationUs : _durationSeconds * 1_000_000.0;
        if (effectiveDurationUs <= 0.0)
        {
            StopAllMarkerAnimations();
            _markerItems.Clear();
            _snappedItem = null;
            SnappedMarker = null;
            MarkerCanvas.Children.Clear();
            UpdateMarkerGlow(null);
            UpdateThumbMarkerAccent();
            return;
        }

        double width = RootGrid.ActualWidth;
        for (int i = 0; i < _markerItems.Count; i++)
        {
            var item = _markerItems[i];
            double itemWidth = ReferenceEquals(item, _snappedItem) ? MarkerSnappedWidth : MarkerRestWidth;
            Canvas.SetLeft(item.Visual, width > 0.0 ? item.Frac * width - itemWidth * 0.5 : -itemWidth * 0.5);
        }
        for (int i = 0; i < _markerRanges.Count; i++)
        {
            var r = _markerRanges[i];
            if (width > 0.0)
            {
                Canvas.SetLeft(r.Bar, r.StartFrac * width);
                r.Bar.Width = Math.Max(4.0, (r.EndFrac - r.StartFrac) * width);
            }
        }
        UpdateInOutVisual();

        if (_snappedItem is not null && width > 0.0)
            Canvas.SetLeft(MarkerSnapGlow, _snappedItem.Frac * width - MarkerGlowWidth * 0.5);
        else if (width <= 0.0)
            UpdateMarkerGlow(null);
    }

    private void ApplyMarkerVisual(MarkerItem item, bool isSnapped, bool isExpanded, bool animate)
    {
        double targetWidth = isSnapped ? MarkerSnappedWidth : MarkerRestWidth;
        double targetHeight = isSnapped ? MarkerSnappedHeight : (isExpanded ? MarkerExpandedHeight : MarkerRestHeight);
        double targetScale = isSnapped ? MarkerSnappedScale : 1.0;
        double targetTop = (MarkerCanvasHeight - targetHeight) * 0.5;
        double width = RootGrid.ActualWidth;
        double centerX = width > 0.0 ? item.Frac * width : 0.0;
        double targetLeft = width > 0.0 ? centerX - targetWidth * 0.5 : -targetWidth * 0.5;

        double currentHeight = item.Visual.ActualHeight > 0.0 ? item.Visual.ActualHeight : item.Visual.Height;
        if (double.IsNaN(currentHeight) || currentHeight <= 0.0) currentHeight = targetHeight;
        double currentTop = (MarkerCanvasHeight - currentHeight) * 0.5;
        double currentScaleX = item.Scale.ScaleX;
        double currentScaleY = item.Scale.ScaleY;

        item.ActiveStoryboard?.Stop();
        item.ActiveStoryboard = null;

        item.Visual.Width = targetWidth;
        item.Visual.Height = targetHeight;
        item.Visual.CornerRadius = new CornerRadius(targetWidth * 0.5);
        item.Visual.BorderBrush = isSnapped ? MarkerSnappedBorderBrush : MarkerBorderBrush;
        item.Visual.BorderThickness = new Thickness(1.0);
        item.Scale.ScaleX = targetScale;
        item.Scale.ScaleY = targetScale;
        Canvas.SetLeft(item.Visual, targetLeft);
        Canvas.SetTop(item.Visual, targetTop);
        Canvas.SetZIndex(item.Visual, isSnapped ? 10 : 0);

        if (!animate) return;
        if (Math.Abs(currentHeight - targetHeight) < 0.05 &&
            Math.Abs(currentTop - targetTop) < 0.05 &&
            Math.Abs(currentScaleX - targetScale) < 0.005)
            return;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(isSnapped ? 100 : (isExpanded ? 120 : 140)));

        var heightAnim = new DoubleAnimation
        {
            From = currentHeight,
            To = targetHeight,
            Duration = duration,
            EasingFunction = ease,
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(heightAnim, item.Visual);
        Storyboard.SetTargetProperty(heightAnim, "Height");

        var topAnim = new DoubleAnimation
        {
            From = currentTop,
            To = targetTop,
            Duration = duration,
            EasingFunction = ease,
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(topAnim, item.Visual);
        Storyboard.SetTargetProperty(topAnim, "(Canvas.Top)");

        var scaleXAnim = new DoubleAnimation
        {
            From = currentScaleX,
            To = targetScale,
            Duration = duration,
            EasingFunction = ease,
        };
        Storyboard.SetTarget(scaleXAnim, item.Scale);
        Storyboard.SetTargetProperty(scaleXAnim, "ScaleX");

        var scaleYAnim = new DoubleAnimation
        {
            From = currentScaleY,
            To = targetScale,
            Duration = duration,
            EasingFunction = ease,
        };
        Storyboard.SetTarget(scaleYAnim, item.Scale);
        Storyboard.SetTargetProperty(scaleYAnim, "ScaleY");

        var sb = new Storyboard();
        sb.Children.Add(heightAnim);
        sb.Children.Add(topAnim);
        sb.Children.Add(scaleXAnim);
        sb.Children.Add(scaleYAnim);
        item.ActiveStoryboard = sb;
        sb.Begin();
    }

    private void StopAllMarkerAnimations()
    {
        for (int i = 0; i < _markerItems.Count; i++)
        {
            _markerItems[i].ActiveStoryboard?.Stop();
            _markerItems[i].ActiveStoryboard = null;
        }
    }

    private void UpdateMarkerGlow(MarkerItem? snapped)
    {
        double width = RootGrid.ActualWidth;
        if (snapped is null || width <= 0.0)
        {
            AnimateMarkerGlowOpacity(0.0, 120);
            return;
        }

        MarkerSnapGlow.Background = BrushFor(snapped.Marker.Color);
        Canvas.SetLeft(MarkerSnapGlow, snapped.Frac * width - MarkerGlowWidth * 0.5);
        AnimateMarkerGlowOpacity(0.48, 100);
    }

    private void AnimateMarkerGlowOpacity(double targetOpacity, int durationMs)
    {
        _markerGlowStoryboard?.Stop();
        _markerGlowStoryboard = null;

        double currentOpacity = MarkerSnapGlow.Opacity;
        MarkerSnapGlow.Opacity = targetOpacity;
        if (Math.Abs(currentOpacity - targetOpacity) < 0.01) return;

        var anim = new DoubleAnimation
        {
            From = currentOpacity,
            To = targetOpacity,
            Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(anim, MarkerSnapGlow);
        Storyboard.SetTargetProperty(anim, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        _markerGlowStoryboard = sb;
        sb.Begin();
    }

    private void UpdateThumbMarkerAccent()
    {
        bool accentThumb = false;
        if (_snappedItem is not null && RootGrid.ActualWidth > 0.0)
        {
            double snappedX = _snappedItem.Frac * RootGrid.ActualWidth;
            accentThumb = _isScrubbing || (_isPointerOver && Math.Abs(snappedX - _thumbCenterX) <= ThumbHoverRadius);
        }

        if (accentThumb && _snappedItem is not null)
        {
            var brush = BrushFor(_snappedItem.Marker.Color);
            Thumb.BorderBrush = brush;
            Thumb.BorderThickness = new Thickness(2.0);
            ThumbHalo.Background = brush;
        }
        else
        {
            Thumb.BorderBrush = ThumbBorderBrush;
            Thumb.BorderThickness = new Thickness(0.75);
            ThumbHalo.Background = ThumbHaloWhiteBrush;
        }
    }

    private void SetExpanded(bool expanded)
    {
        if (_isExpanded == expanded) return;
        _isExpanded = expanded;
        var radius = new CornerRadius(expanded ? 3.5 : 2.0);
        TrackBg.CornerRadius = radius;
        BufferFill.CornerRadius = radius;
        HoverFill.CornerRadius = radius;
        ProgressFill.CornerRadius = radius;
        if (expanded)
            ExpandSb.Begin();
        else
            CollapseSb.Begin();

        for (int i = 0; i < _markerItems.Count; i++)
        {
            var item = _markerItems[i];
            if (!ReferenceEquals(item, _snappedItem))
                ApplyMarkerVisual(item, isSnapped: false, isExpanded: expanded, animate: true);
        }
    }

    private void UpdateCursor()
    {
        if (CanInteract)
            ProtectedCursor = _handCursor ??= InputSystemCursor.Create(InputSystemCursorShape.Hand);
        else
            ProtectedCursor = null;
    }

    private static double SanitizeNonNegative(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0)
            return 0.0;
        return value;
    }

    private static SolidColorBrush BrushFor(MarkerColor color) => color switch
    {
        MarkerColor.Red => MarkerRedBrush,
        MarkerColor.Orange => MarkerOrangeBrush,
        MarkerColor.Yellow => MarkerYellowBrush,
        MarkerColor.Green => MarkerGreenBrush,
        MarkerColor.Blue => MarkerBlueBrush,
        MarkerColor.Purple => MarkerPurpleBrush,
        MarkerColor.Pink => MarkerPinkBrush,
        _ => MarkerWhiteBrush,
    };
}
