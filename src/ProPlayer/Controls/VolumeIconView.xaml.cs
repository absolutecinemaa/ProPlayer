using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace ProPlayer.Controls;

/// <summary>
/// Animated vector speaker icon whose wave arcs, mute mark, and subtle bounce respond to volume changes.
/// </summary>
public sealed partial class VolumeIconView : UserControl
{
    private const double WaveThreshold2 = 0.35;
    private const double WaveThreshold3 = 0.72;
    private const double WaveHiddenScale = 0.65;
    private const double MuteHiddenScale = 0.5;
    private const float ZeroEpsilon = 0.001f;
    private const float BounceStepThreshold = 0.05f;

    private static readonly TimeSpan LayerDuration = TimeSpan.FromMilliseconds(140);
    private static readonly TimeSpan BouncePeakTime = TimeSpan.FromMilliseconds(70);
    private static readonly TimeSpan BounceEndTime = TimeSpan.FromMilliseconds(180);

    private bool _initialized;
    private float _lastVolume = 1f;
    private float _lastBounceVolume = 1f;
    private bool _lastMuted;
    private bool _lastWave1 = true;
    private bool _lastWave2 = true;
    private bool _lastWave3 = true;
    private bool _lastMuteSlash;

    private Storyboard? _wave1Sb;
    private Storyboard? _wave2Sb;
    private Storyboard? _wave3Sb;
    private Storyboard? _muteSb;
    private Storyboard? _bounceSb;

    public VolumeIconView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Updates the displayed speaker state for <paramref name="volume"/> in [0..1] and <paramref name="muted"/>.
    /// </summary>
    public void SetState(float volume, bool muted, bool animate = true)
    {
        float v = float.IsFinite(volume) ? Math.Clamp(volume, 0f, 1f) : 0f;
        bool isMuted = muted || v <= ZeroEpsilon;
        bool showWave1 = !isMuted && v > ZeroEpsilon;
        bool showWave2 = !isMuted && v >= WaveThreshold2;
        bool showWave3 = !isMuted && v >= WaveThreshold3;
        bool showMute = isMuted;

        bool wave1Changed = !_initialized || showWave1 != _lastWave1;
        bool wave2Changed = !_initialized || showWave2 != _lastWave2;
        bool wave3Changed = !_initialized || showWave3 != _lastWave3;
        bool muteChanged = !_initialized || showMute != _lastMuteSlash;
        bool anyLayerChanged = wave1Changed || wave2Changed || muteChanged || wave3Changed;

        if (_initialized && !anyLayerChanged && isMuted == _lastMuted && MathF.Abs(v - _lastVolume) < ZeroEpsilon)
            return;

        bool shouldAnimate = animate && _initialized;
        bool increasing = !isMuted && (_lastMuted || v > _lastVolume);
        bool shouldBounce = shouldAnimate && (anyLayerChanged || MathF.Abs(v - _lastBounceVolume) >= BounceStepThreshold);

        if (wave1Changed)
            ApplyLayerState(Wave1, Wave1Scale, showWave1, WaveHiddenScale, shouldAnimate, ref _wave1Sb);
        if (wave2Changed)
            ApplyLayerState(Wave2, Wave2Scale, showWave2, WaveHiddenScale, shouldAnimate, ref _wave2Sb);
        if (wave3Changed)
            ApplyLayerState(Wave3, Wave3Scale, showWave3, WaveHiddenScale, shouldAnimate, ref _wave3Sb);
        if (muteChanged)
            ApplyLayerState(MuteSlash, MuteSlashScale, showMute, MuteHiddenScale, shouldAnimate, ref _muteSb);

        if (shouldBounce)
        {
            PlaySpeakerBounce(increasing ? 1.12 : 0.92);
            _lastBounceVolume = v;
        }
        else if (!_initialized || !shouldAnimate)
        {
            _bounceSb?.Stop();
            SpeakerScale.ScaleX = 1.0;
            SpeakerScale.ScaleY = 1.0;
            _lastBounceVolume = v;
        }

        _initialized = true;
        _lastVolume = v;
        _lastMuted = isMuted;
        _lastWave1 = showWave1;
        _lastWave2 = showWave2;
        _lastWave3 = showWave3;
        _lastMuteSlash = showMute;
    }

    private static void ApplyLayerState(
        UIElement element,
        ScaleTransform scale,
        bool visible,
        double hiddenScale,
        bool animate,
        ref Storyboard? activeStoryboard)
    {
        activeStoryboard?.Stop();
        activeStoryboard = null;

        double fromOpacity = visible ? 0.0 : 1.0;
        double fromScale = visible ? hiddenScale : 1.0;
        double targetOpacity = visible ? 1.0 : 0.0;
        double targetScale = visible ? 1.0 : hiddenScale;

        element.Opacity = targetOpacity;
        scale.ScaleX = targetScale;
        scale.ScaleY = targetScale;

        if (!animate)
            return;

        var sb = new Storyboard { FillBehavior = FillBehavior.Stop };

        var opacityAnim = new DoubleAnimation
        {
            From = fromOpacity,
            To = targetOpacity,
            Duration = LayerDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = false
        };
        Storyboard.SetTarget(opacityAnim, element);
        Storyboard.SetTargetProperty(opacityAnim, "Opacity");
        sb.Children.Add(opacityAnim);

        var scaleXAnim = new DoubleAnimation
        {
            From = fromScale,
            To = targetScale,
            Duration = LayerDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = false
        };
        Storyboard.SetTarget(scaleXAnim, scale);
        Storyboard.SetTargetProperty(scaleXAnim, "ScaleX");
        sb.Children.Add(scaleXAnim);

        var scaleYAnim = new DoubleAnimation
        {
            From = fromScale,
            To = targetScale,
            Duration = LayerDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = false
        };
        Storyboard.SetTarget(scaleYAnim, scale);
        Storyboard.SetTargetProperty(scaleYAnim, "ScaleY");
        sb.Children.Add(scaleYAnim);

        activeStoryboard = sb;
        sb.Begin();
    }

    private void PlaySpeakerBounce(double peakScale)
    {
        _bounceSb?.Stop();
        SpeakerScale.ScaleX = 1.0;
        SpeakerScale.ScaleY = 1.0;

        var sb = new Storyboard { FillBehavior = FillBehavior.Stop };

        var scaleXAnim = CreateBounceKeyFrames(peakScale);
        Storyboard.SetTarget(scaleXAnim, SpeakerScale);
        Storyboard.SetTargetProperty(scaleXAnim, "ScaleX");
        sb.Children.Add(scaleXAnim);

        var scaleYAnim = CreateBounceKeyFrames(peakScale);
        Storyboard.SetTarget(scaleYAnim, SpeakerScale);
        Storyboard.SetTargetProperty(scaleYAnim, "ScaleY");
        sb.Children.Add(scaleYAnim);

        _bounceSb = sb;
        sb.Begin();
    }

    private static DoubleAnimationUsingKeyFrames CreateBounceKeyFrames(double peakScale)
    {
        var anim = new DoubleAnimationUsingKeyFrames
        {
            EnableDependentAnimation = false
        };
        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame
        {
            KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero),
            Value = 1.0
        });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame
        {
            KeyTime = KeyTime.FromTimeSpan(BouncePeakTime),
            Value = peakScale,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame
        {
            KeyTime = KeyTime.FromTimeSpan(BounceEndTime),
            Value = 1.0,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        return anim;
    }
}
