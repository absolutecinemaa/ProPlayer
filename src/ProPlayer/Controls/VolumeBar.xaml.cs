using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace ProPlayer.Controls;

/// <summary>
/// Compact volume slider with click-to-set, pointer capture dragging, and hover expansion.
/// </summary>
public sealed partial class VolumeBar : UserControl
{
    private const double ThumbHalfWidth = 7.5;
    private const double ThumbHaloHalfWidth = 13.0;
    private const double ThumbHoverRadius = 12.0;
    private const float MaxVolume = 3f;
    private const double UnityFraction = 2.0 / 3.0;
    private const double BoostFraction = 1.0 / 3.0;

    private enum ThumbVisualState { Normal, Hovered, Dragging }

    private static readonly SolidColorBrush ActiveFillBrush = new(Color.FromArgb(255, 232, 236, 242));
    private static readonly SolidColorBrush BoostFillBrush = new(Color.FromArgb(255, 245, 184, 65));
    private static readonly SolidColorBrush MutedFillBrush = new(Color.FromArgb(85, 255, 255, 255));

    private float _volume = 1f;
    private double _thumbCenterX;
    private double _lastPointerX;
    private double _lastRawPointerX;
    private const double FineDragScale = 0.125;

    private static bool IsCtrlDown() =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & CoreVirtualKeyStates.Down) != 0;
    private ThumbVisualState _thumbVisualState = ThumbVisualState.Normal;
    private bool _isMuted;
    private bool _isDragging;
    private bool _isPointerOver;
    private bool _isExpanded;
    private uint? _activePointerId;
    private InputSystemCursor? _handCursor;

    public VolumeBar()
    {
        InitializeComponent();
        FillBar.Background = ActiveFillBrush;
    }

    /// <summary>Volume level clamped to [0, 3] (0%..300%).</summary>
    public float Volume
    {
        get => _volume;
        set
        {
            float clamped = float.IsNaN(value) || float.IsInfinity(value) ? 0f : Math.Clamp(value, 0f, MaxVolume);
            if (clamped == _volume) return;
            _volume = clamped;
            UpdateVisuals();
        }
    }

    /// <summary>When true, dims the fill bar without changing <see cref="Volume"/>.</summary>
    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (_isMuted == value) return;
            _isMuted = value;
            UpdateFillBrush();
        }
    }

    /// <summary>Raised when the user clicks or drags to change the volume (0..3).</summary>
    public event Action<float>? VolumeChanged;

    private void OnBarPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOver = true;
        ProtectedCursor = _handCursor ??= InputSystemCursor.Create(InputSystemCursorShape.Hand);
        SetExpanded(true);
        _lastPointerX = e.GetCurrentPoint(TrackHost).Position.X;
        if (!_isDragging)
            UpdateThumbState(_lastPointerX);
    }

    private void OnBarPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOver = false;
        if (!_isDragging)
        {
            SetExpanded(false);
            SetThumbState(ThumbVisualState.Normal);
        }
    }

    private void OnBarPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(TrackHost);
        if (!point.Properties.IsLeftButtonPressed) return;

        _isDragging = true;
        _activePointerId = e.Pointer.PointerId;
        _lastPointerX = point.Position.X;
        _lastRawPointerX = point.Position.X;
        RootGrid.CapturePointer(e.Pointer);
        SetExpanded(true);
        SetThumbState(ThumbVisualState.Dragging);

        float next = ComputeVolume(point.Position.X, snapToUnity: !IsCtrlDown());
        _volume = next;
        UpdateVisuals();

        e.Handled = true;
        VolumeChanged?.Invoke(next);
    }

    private void OnBarPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        double rawX = e.GetCurrentPoint(TrackHost).Position.X;
        _lastPointerX = rawX;

        if (!_isDragging)
        {
            UpdateThumbState(rawX);
            return;
        }
        if (_activePointerId is uint id && e.Pointer.PointerId != id) return;

        float next;
        double width = TrackHost.ActualWidth;
        if (IsCtrlDown() && width > 0.0)
        {
            double deltaX = rawX - _lastRawPointerX;
            double nextFrac = Math.Clamp(VolumeToFraction(_volume) + (deltaX * FineDragScale) / width, 0.0, 1.0);
            next = FractionToVolume(nextFrac);
        }
        else
        {
            next = ComputeVolume(rawX);
        }
        _lastRawPointerX = rawX;
        if (MathF.Abs(next - _volume) > 0.0001f)
        {
            _volume = next;
            UpdateVisuals();
            VolumeChanged?.Invoke(next);
        }

        e.Handled = true;
    }

    private void OnBarPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging) return;
        if (_activePointerId is uint id && e.Pointer.PointerId != id) return;

        double rawX = e.GetCurrentPoint(TrackHost).Position.X;
        _lastPointerX = rawX;
        float next;
        double width = TrackHost.ActualWidth;
        if (IsCtrlDown() && width > 0.0)
        {
            double deltaX = rawX - _lastRawPointerX;
            double nextFrac = Math.Clamp(VolumeToFraction(_volume) + (deltaX * FineDragScale) / width, 0.0, 1.0);
            next = FractionToVolume(nextFrac);
        }
        else
        {
            next = ComputeVolume(rawX);
        }
        _lastRawPointerX = rawX;
        bool changed = MathF.Abs(next - _volume) > 0.0001f;
        _volume = next;
        _isDragging = false;
        _activePointerId = null;

        RootGrid.ReleasePointerCapture(e.Pointer);
        UpdateVisuals();
        if (!_isPointerOver)
        {
            SetExpanded(false);
            SetThumbState(ThumbVisualState.Normal);
        }
        else
        {
            UpdateThumbState(rawX);
        }

        if (changed)
            VolumeChanged?.Invoke(next);

        e.Handled = true;
    }

    private void OnBarPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        _activePointerId = null;
        if (!_isPointerOver)
        {
            SetExpanded(false);
            SetThumbState(ThumbVisualState.Normal);
        }
        else
        {
            UpdateThumbState(_lastPointerX);
        }
    }

    private void OnBarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateVisuals();
    }

    private static double VolumeToFraction(float volume)
    {
        float v = Math.Clamp(volume, 0f, MaxVolume);
        if (v <= 1f)
            return v * UnityFraction;
        return UnityFraction + ((v - 1f) / (MaxVolume - 1f)) * BoostFraction;
    }

    private static float FractionToVolume(double fraction)
    {
        double f = Math.Clamp(fraction, 0.0, 1.0);
        if (f <= UnityFraction)
            return (float)(f / UnityFraction);
        return (float)(1.0 + ((f - UnityFraction) / BoostFraction) * (MaxVolume - 1f));
    }

    private const double UnitySnapRadiusPx = 7.0;

    private float ComputeVolume(double rawX, bool snapToUnity = true)
    {
        double width = TrackHost.ActualWidth;
        if (width <= 0.0 || double.IsNaN(rawX)) return 0f;
        if (snapToUnity && Math.Abs(rawX - UnityFraction * width) <= UnitySnapRadiusPx)
            return 1f;
        return FractionToVolume(rawX / width);
    }

    private void UpdateFillBrush()
    {
        if (_isMuted)
            FillBar.Background = MutedFillBrush;
        else if (_volume > 1.001f)
            FillBar.Background = BoostFillBrush;
        else
            FillBar.Background = ActiveFillBrush;
    }

    private void UpdateVisuals()
    {
        UpdateFillBrush();

        double width = TrackHost.ActualWidth;
        if (width <= 0.0 || double.IsNaN(width))
        {
            _thumbCenterX = 0.0;
            FillBar.Width = 0.0;
            Canvas.SetLeft(Thumb, -ThumbHalfWidth);
            Canvas.SetLeft(ThumbHalo, -ThumbHaloHalfWidth);
            Canvas.SetLeft(UnityTick, -0.75);
            return;
        }

        Canvas.SetLeft(UnityTick, width * UnityFraction - 0.75);

        double x = VolumeToFraction(_volume) * width;
        _thumbCenterX = x;
        FillBar.Width = x;
        Canvas.SetLeft(Thumb, x - ThumbHalfWidth);
        Canvas.SetLeft(ThumbHalo, x - ThumbHaloHalfWidth);

        if (_isPointerOver && !_isDragging)
            UpdateThumbState(_lastPointerX);
    }

    private void UpdateThumbState(double pointerX)
    {
        if (!_isPointerOver)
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
            ThumbVisualState.Dragging => (1.30, 0.38, 100),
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

    private void SetExpanded(bool expanded)
    {
        if (_isExpanded == expanded) return;
        _isExpanded = expanded;
        var radius = new CornerRadius(expanded ? 3.0 : 2.0);
        TrackBg.CornerRadius = radius;
        FillBar.CornerRadius = radius;
        if (expanded)
            ExpandSb.Begin();
        else
            CollapseSb.Begin();
    }
}
