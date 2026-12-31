using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using ProPlayer.Media;
using ProPlayer.Rendering;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Color = Windows.UI.Color;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace ProPlayer;

public sealed partial class MainWindow : Window
{
    private const string PlayGlyph = "\uE768";
    private const string PauseGlyph = "\uE769";
    private const string VolumeGlyph = "\uE767";
    private const string LowVolumeGlyph = "\uE993";
    private const string MuteGlyph = "\uE74F";
    private const string StepBackGlyph = "\uE892";
    private const string StepForwardGlyph = "\uE893";
    private const string AudioGlyph = "\uEC4F";
    private const string SubGlyph = "\uE8D2";
    private const string MarkerGlyph = "\uE7C1";
    private const string CopyGlyph = "\uE8C8";
    private const string CloseGlyph = "\uE711";
    private const string EditGlyph = "\uE70F";
    private const string SpeedGlyph = "\uEC4A";
    private const string ZoomInGlyph = "\uE8A3";
    private const string ZoomResetGlyph = "\uE71F";

    private const float SubtitleOffsetFloating = -126f;
    private const float SubtitleOffsetFullWidth = -118f;
    private const float DrawerSlideOffset = 360f;

    private static readonly float[] SpeedStepPresets = { 0.5f, 0.75f, 1f, 1.25f, 1.5f, 1.75f, 2f };
    private static readonly Regex UrlRegex = new(@"https?://[^\s<>""]+|www\.[^\s<>""]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private enum DrawerTab { Markers, Subtitles, Info }

    private static readonly Brush FloatingBarBrush = CreateFloatingBarBrush();
    private static readonly SolidColorBrush SolidFillBarBrush = new(Color.FromArgb(0xFA, 0x1A, 0x1C, 0x22));
    private static readonly SolidColorBrush SolidFillDrawerBrush = new(Color.FromArgb(0xFA, 0x18, 0x1A, 0x20));
    private static readonly SolidColorBrush SolidFillFullWidthBrush = new(Color.FromArgb(0xF5, 0x16, 0x18, 0x1E));
    private static readonly SolidColorBrush FloatingBarBorderBrush = new(Color.FromArgb(0x00, 0x00, 0x00, 0x00));
    private static readonly Brush FullWidthBarBrush = CreateFullWidthBarBrush();
    private static readonly SolidColorBrush TransparentBrush = new(Color.FromArgb(0, 0, 0, 0));
    private static readonly SolidColorBrush DarkWindowBrush = new(Color.FromArgb(255, 14, 16, 21));
    private static readonly SolidColorBrush SpeedActiveButtonBrush = new(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SpeedActiveBorderBrush = new(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SpeedPresetActiveBg = new(Color.FromArgb(0xFF, 0xF0, 0xF3, 0xF8));
    private static readonly SolidColorBrush SpeedPresetActiveFg = new(Color.FromArgb(0xFF, 0x0D, 0x0F, 0x14));
    private static readonly SolidColorBrush SpeedPresetIdleBg = new(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SpeedPresetIdleFg = new(Color.FromArgb(0xFF, 0xDC, 0xE2, 0xEC));
    private static readonly SolidColorBrush MarkerCardBgBrush = new(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush MarkerCardBorderBrush = new(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush MarkerNoteTextBrush = new(Color.FromArgb(0xFF, 0xD6, 0xDC, 0xE6));
    private static readonly SolidColorBrush MarkerLinkBrush = new(Color.FromArgb(0xFF, 0xF4, 0xF6, 0xFA));
    private static readonly SolidColorBrush SelectedDotRingBrush = new(Color.FromArgb(0xFF, 0xF4, 0xF6, 0xFA));
    private static readonly SolidColorBrush SubtitleCardBgBrush = new(Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SubtitleCardActiveBgBrush = new(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SubtitleCardBorderBrush = new(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SubtitleCardActiveBorderBrush = new(Color.FromArgb(0x34, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SubtitleBodyTextBrush = new(Color.FromArgb(0xFF, 0xEA, 0xEF, 0xF6));
    private static readonly SolidColorBrush SubtitleEditBgBrush = new(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SubtitleEditBorderBrush = new(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));

    private readonly DispatcherQueueTimer _hideTimer;
    private readonly DispatcherQueueTimer _cursorHideTimer;
    private bool _cursorHidden;
    private readonly DispatcherQueueTimer _toastHideTimer;
    private readonly DispatcherQueueTimer _toastCollapseTimer;
    private readonly DispatcherQueueTimer _hudHoldTimer;
    private readonly DispatcherQueueTimer _hudCollapseTimer;
    private readonly DispatcherQueueTimer _drawerCollapseTimer;
    private readonly DispatcherQueueTimer _thumbCollapseTimer;
    private readonly DispatcherQueueTimer _dropHideTimer;
    private readonly DispatcherQueueTimer _tapTimer;
    private readonly DispatcherQueueTimer _bufferingDelayTimer;
    private readonly DispatcherQueueTimer _thumbDebounceTimer;
    private readonly DispatcherQueueTimer _initialActivateTimer;
    private readonly DispatcherQueueTimer _shuttleTimer;
    private readonly DispatcherQueueTimer _volPercentHideTimer;

    private Point _lastMouseMovePt = new(-9999, -9999);
    private double _lastPausedScrubSeekSec;

    // Button-hold & keyboard-hold shuttle state
    private int _holdDir;          // -1 or +1, 0 when idle
    private bool _holdFromKeyboard;
    private bool _holdKeyShift;
    private bool _holdKeyCtrl;
    private double _holdStartSec;
    private bool _holdShuttleActive;
    private float _holdCurrentSpeed;
    private float _savedShuttleRate = 1f;
    private bool _savedShuttleWasPlaying;
    private double _lastShuttleTickSec;
    private double _lastShuttleSeekSec;
    private double _shuttleVirtualPosUs;
    private bool _shuttleUsingRate;
    private bool _suppressNextStepClick;

    private readonly Stopwatch _animClock = Stopwatch.StartNew();

    private AppSettings _settings;
    private TimeDisplayMode _timeMode;
    private PlayerBarStyle _barStyle;

    private bool _hasAcrylicBackdrop;
    private readonly List<ProjectorWindow> _projectors = new();
    private bool _projectorsRestored;

    private SmtcService? _smtc;
    private TaskbarStatusService? _taskbar;
    private VideoRenderer? _renderer;
    private VideoPlayer? _player;
    private BrawPlayer? _brawPlayer;
    private Lut3D? _activeLut;
    private bool _activeLutIsAuto;

    private bool HasActiveMedia => _player is not null || _brawPlayer is not null;
    private bool IsAnyPlaying => _player?.IsPlaying == true || _brawPlayer?.IsPlaying == true;
    private double ActivePositionUs => _brawPlayer?.PositionUs ?? _player?.PositionUs ?? 0;
    private double ActiveDurationUs => _brawPlayer?.DurationUs ?? _player?.DurationUs ?? 0;
    private MediaInfo? ActiveMediaInfo => _brawPlayer?.Info ?? _player?.Info;
    private bool ActiveHasVideo => _brawPlayer is not null || _player?.Info.HasVideo == true;

    private VideoFrame? _next;
    private VideoFrame? _shown;
    private VideoFrame? _uploaded;
    private int _lastSeekGen;

    private Thumbnailer? _thumbnailer;
    private readonly Dictionary<long, WriteableBitmap> _thumbCache = new();
    private double _thumbWantedUs = -1;
    private int _thumbW = 176;
    private int _thumbH = 99;
    private bool _thumbVisible;
    private string? _pendingThumbPath;
    private int _pendingThumbW;
    private int _pendingThumbH;
    private double _pendingThumbRequestUs = -1;

    private MediaSourceProfile _currentSourceProfile = MediaSourceProbe.Inspect(null);
    private CancellationTokenSource? _openCts;
    private bool _closing;
    private bool _openingIndicatorPending;
    private bool _playbackBufferingPending;
    private string _pendingBufferingLabel = "Буферизация…";
    private bool _bufferingOverlayVisible;
    private bool _pendingInitialActivate;
    private readonly TaskCompletionSource _rootLoadedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Photo mode
    private bool _isPhoto;
    private int _photoFilmstripSlideDir;
    private List<string> _photoList = new();
    private int _photoIndex = -1;
    private byte[]? _photoBgra;
    private int _photoW, _photoH;
    private CancellationTokenSource? _photoLoadCts;
    private CancellationTokenSource? _filmstripCts;

    // Title marquee
    private const double MarqueeGap = 44.0;
    private const double MarqueeSpeedPxPerSec = 34.0;
    private const double MarqueePauseSec = 1.8;
    private bool _marqueeActive;
    private double _marqueeOffset;
    private double _marqueePauseTimer;
    private double _marqueeCycleWidth;

    // Loop / repeat
    private bool _loopEnabled;

    // GPU zoom / pan
    private bool _panning;
    private bool _panMoved;
    private uint? _panPointerId;
    private Point _panStartPoint;
    private float _panStartX;
    private float _panStartY;
    private bool _suppressNextTap;
    private bool _zoomAnimating;
    private float _targetZoom = 1f;
    private float _targetPanX;
    private float _targetPanY;
    private double _lastRenderTimeSec;

    // Markers
    private MarkerFile _markers = new();
    private string? _markersPath;
    private MarkerColor _selectedMarkerColor = MarkerColor.Blue;
    private string? _editingMarkerId;
    private readonly List<(MarkerColor Color, Button Button)> _markerColorButtons = new();

    // Subtitles & Whisper transcription
    private List<SubtitleEvent> _sidecarSubtitles = new();
    private List<SubtitleEvent> _editableSubtitles = new();
    private bool _useSidecarSubtitles;
    private bool _subtitleOverlayVisible;
    private string _sidecarLabel = "SRT";
    private bool _suppressLoudnessFlyoutSlider;
    private int _editingSubtitleIndex = -1;
    private int _activeSubtitleIndex = -1;
    private string _subtitleSearchQuery = "";
    private readonly List<(int Index, Border Card)> _renderedSubtitleCards = new();
    private CancellationTokenSource? _whisperCts;

    // Waveform (audio-only)
    private WaveformBuilder? _waveformBuilder;

    // Playback speed
    private float _playbackRate = 1f;
    private bool _suppressSpeedSlider;
    private (float Rate, Button Button)[] _speedPresetButtons = Array.Empty<(float, Button)>();

    // State
    private bool _chromeVisible = true;
    private bool _pointerOverChrome;
    private bool _pointerOverDrawer;
    private bool _drawerOpen;
    private DrawerTab _drawerTab = DrawerTab.Markers;
    private bool _drawerEdgePointerDown;
    private bool _drawerEdgeDragging;
    private uint _drawerEdgePointerId;
    private double _drawerEdgeStartX;
    private double _drawerEdgeDragProgress;
    private bool _fullscreen;
    private bool _mediaOpen;
    private bool _dropOverlayVisible;

    private float _volume = 1f;
    private bool _muted;
    private bool _hardwareDecode = true;
    private bool _checkerboard = true;
    private string? _currentPath;
    private long _currentSize;

    // Composition animations & synchronized GPU glass fade state
    private bool _compositionReady;
    private Compositor? _compositor;
    private Visual? _topBarVisual;
    private Visual? _topScrimVisual;
    private Visual? _playerBarVisual;
    private Visual? _subtitleVisual;
    private bool _videoWaveformEnabled;
    private bool _markersDirtyForEmbed;
    private bool _embeddingInProgress;
    private bool _captionButtonsVisible = true;

    // I/O range selection for rapid duration markers
    private long? _inPointUs;
    private long? _outPointUs;

    // On-screen marker annotations (Rect / Ellipse in normalized 0..1 video frame coords)
    private bool _annotationMode;
    private AnnotationShape _annotationShape = AnnotationShape.Rect;
    private int _annotationThickness = 2; // 1=thin, 2=medium (default), 3=thick
    private readonly List<MarkerAnnotation> _pendingAnnotations = new();
    private Marker? _annotatingExistingMarker;
    private bool _isDrawingAnnotation;
    private Point _drawStartNorm;
    private MarkerAnnotation? _liveDraftAnnotation;
    private string _lastAnnotationRenderKey = "";
    private Visual? _drawerVisual;
    private Visual? _drawerEdgeHandleVisual;
    private Visual? _playButtonVisual;
    private bool _playButtonHovered;
    private Visual? _hudVisual;
    private Visual? _toastVisual;
    private Visual? _flashVisual;
    private Visual? _thumbVisual;
    private SpriteVisual? _thumbShadowVisual;

    private float _chromeOpacity = 1f;
    private float _chromeAnimStart = 1f;
    private float _chromeAnimTarget = 1f;
    private double _chromeAnimStartTime;
    private const double ChromeAnimDurationSec = 0.20;

    private float _drawerOpacity;
    private float _drawerAnimStart;
    private float _drawerAnimTarget;
    private double _drawerAnimStartTime;
    private const double DrawerAnimDurationSec = 0.22;

    private float _hudOpacity;
    private float _hudAnimStart;
    private float _hudAnimTarget;
    private double _hudAnimStartTime;
    private double _hudAnimDurationSec = 0.19;
    private float _hudScale = 1f;
    private float _hudScaleStart = 1f;
    private float _hudScaleTarget = 1f;
    private double _hudScaleStartTime;
    private double _hudScaleDurationSec = 0.19;

    private double _lastSubUserScrollSec = -100.0;
    private double _lastSubAutoScrollSec = -100.0;
    private bool _subUserDraggingScroll;
    private const double SubAutoScrollPauseAfterUserSec = 5.0;

    private int _toastGen;
    private int _toastCollapseGen;
    private int _hudGen;
    private int _hudCollapseGen;
    private bool _hudStickyPause;
    private int _drawerGen;
    private int _thumbGen;

    private readonly bool _isPhotoWindow;
    private long _lastProgrammaticMoveTick;
    private DispatcherQueueTimer? _boundsSaveTimer;
    private SavedWindowBounds? _pendingSavedBounds;
    private bool _pendingSavedIsPhoto;

    public MainWindow(string? initialFile = null, bool enableWarmStart = false, bool isPhotoWindow = false)
    {
        _isPhotoWindow = isPhotoWindow;
        InitializeComponent();
        _ = enableWarmStart;

        _settings = SettingsStore.Load();
        Loc.Load(_settings.Language);
        _barStyle = _settings.BarStyle;
        _hardwareDecode = _settings.HardwareDecode;
        _checkerboard = _settings.Checkerboard;
        _volume = Math.Clamp(_settings.Volume, 0f, 3f);
        _timeMode = _settings.TimeMode;

        Title = _isPhotoWindow ? "ProPlayer — Photo" : "ProPlayer";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TopBar);

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (_isPhotoWindow)
        {
            TryConfigurePhotoTaskbarIdentity(hwnd);
            string photoIco = System.IO.Path.Combine(AppContext.BaseDirectory, "icons", "file_photo.ico");
            if (File.Exists(photoIco))
                try { AppWindow.SetIcon(photoIco); } catch { }
        }
        // Defer COM shell integrations (ITaskbarList3 & SMTC) until after first paint so HWND appears faster.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => InitDeferredShellServices(hwnd));
        _hasAcrylicBackdrop = !_settings.SolidFillUi;
        if (_hasAcrylicBackdrop)
        {
            Root.Background = TransparentBrush;
            SystemBackdrop = new FrostedAcrylicBackdrop(hwnd);
        }
        else
        {
            Root.Background = DarkWindowBrush;
            SystemBackdrop = null;
        }

        int dwmValue;
        if (Environment.OSVersion.Version.Build >= 22621)
        {
            dwmValue = 2;
            DwmSetWindowAttribute(hwnd, 33, ref dwmValue, sizeof(int));
            dwmValue = unchecked((int)0xFFFFFFFE);
            DwmSetWindowAttribute(hwnd, 34, ref dwmValue, sizeof(int));
        }
        else
        {
            dwmValue = 1;
            DwmSetWindowAttribute(hwnd, 20, ref dwmValue, sizeof(int));
        }

        if (AppWindow.Presenter is OverlappedPresenter op)
        {
            op.PreferredMinimumWidth = 520;
            op.PreferredMinimumHeight = 320;
        }

        if (initialFile is not null)
        {
            EmptyState.Visibility = Visibility.Collapsed;
            string ext = System.IO.Path.GetExtension(initialFile).ToLowerInvariant();
            if (SiblingAudioExtensions.Contains(ext))
                ApplyAudioWindowBounds(780, 390);
            else if (_isPhotoWindow && _settings.PhotoWindowBounds is { } pb && IsValidSavedBounds(pb))
                MoveAndResizeProgrammatic(pb);
            else
                ApplyWindowSize(16.0 / 9.0);
        }
        else
        {
            ApplyWindowSize(16.0 / 9.0);
        }
        _boundsSaveTimer = CreateTimer(TimeSpan.FromMilliseconds(450), FlushPendingWindowBounds);
        AppWindow.Changed += OnAppWindowChanged;
        ApplyBarStyle(_barStyle);
        ApplyBottomBarButtonVisibility();

        VolumeBar.Volume = _volume;
        UpdateVolumeIcon(animate: false);

        var tb = AppWindow.TitleBar;
        tb.PreferredHeightOption = TitleBarHeightOption.Standard;
        tb.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        tb.ButtonHoverBackgroundColor = Color.FromArgb(28, 255, 255, 255);
        tb.ButtonPressedBackgroundColor = Color.FromArgb(48, 255, 255, 255);
        tb.ButtonForegroundColor = Color.FromArgb(235, 255, 255, 255);
        tb.ButtonInactiveForegroundColor = Color.FromArgb(110, 255, 255, 255);

        _hideTimer = CreateTimer(TimeSpan.FromSeconds(2.6), TryHideChrome);
        _cursorHideTimer = CreateTimer(TimeSpan.FromSeconds(1.4), TryHideCursor);
        _toastHideTimer = CreateTimer(TimeSpan.FromSeconds(3.2), HideToast);
        _toastCollapseTimer = CreateTimer(TimeSpan.FromMilliseconds(200), () =>
        {
            if (_toastCollapseGen == _toastGen)
                ToastBox.Visibility = Visibility.Collapsed;
        });
        _hudHoldTimer = CreateTimer(TimeSpan.FromMilliseconds(680), FadeOutHud);
        _hudCollapseTimer = CreateTimer(TimeSpan.FromMilliseconds(300), () =>
        {
            if (_hudCollapseGen == _hudGen)
            {
                _hudOpacity = 0f;
                CenterHud.Visibility = Visibility.Collapsed;
            }
        });
        _drawerCollapseTimer = CreateTimer(TimeSpan.FromMilliseconds(240), () =>
        {
            if (!_drawerOpen)
                SideDrawer.Visibility = Visibility.Collapsed;
        });
        _thumbCollapseTimer = CreateTimer(TimeSpan.FromMilliseconds(160), () =>
        {
            if (!_thumbVisible)
                ThumbPreview.Visibility = Visibility.Collapsed;
        });
        _dropHideTimer = CreateTimer(TimeSpan.FromMilliseconds(110), () => SetDropOverlayVisible(false));
        _tapTimer = CreateTimer(TimeSpan.FromMilliseconds(150), () =>
        {
            if (HasActiveMedia && !_isPhoto)
                TogglePlay(withHud: true);
        });
        _bufferingDelayTimer = CreateTimer(TimeSpan.FromMilliseconds(180), OnBufferingDelayTick);
        _thumbDebounceTimer = CreateTimer(TimeSpan.FromMilliseconds(220), OnThumbDebounceTick);
        _initialActivateTimer = CreateTimer(TimeSpan.FromMilliseconds(280), CompleteInitialActivate);
        _shuttleTimer = CreateTimer(TimeSpan.FromMilliseconds(60), OnShuttleTick);
        _shuttleTimer.IsRepeating = true;
        _volPercentHideTimer = CreateTimer(TimeSpan.FromMilliseconds(1200), () => VolumePercentText.Opacity = 0);

        Root.Loaded += OnRootLoaded;
        Root.SizeChanged += (_, _) =>
        {
            UpdateSwapChainSize();
            UpdateTitleMarquee();
            UpdateResponsiveBarControls();
        };
        Root.PointerExited += (_, _) => RestoreCursor();
        Root.PointerMoved += (_, e) =>
        {
            var pt = e.GetCurrentPoint(Root).Position;
            if (Math.Abs(pt.X - _lastMouseMovePt.X) >= 2.0 || Math.Abs(pt.Y - _lastMouseMovePt.Y) >= 2.0)
            {
                _lastMouseMovePt = pt;
                RestoreCursor();
                // Moving the mouse over the open SideDrawer must NOT wake hidden TopBar/PlayerBar chrome.
                bool overDrawer = _drawerOpen && (_pointerOverDrawer || IsDescendantOf(e.OriginalSource as DependencyObject, SideDrawer));
                if (!overDrawer)
                    ShowChrome();
            }
        };
        Root.PointerWheelChanged += OnRootPointerWheelChanged;
        Root.DragOver += OnDragOver;
        Root.DragLeave += OnDragLeave;
        Root.Drop += OnDrop;
        Root.PreviewKeyDown += OnRootPreviewKeyDown;
        Root.PreviewKeyUp += OnRootPreviewKeyUp;
        Root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnRootKeyDown), true);
        Root.AddHandler(UIElement.KeyUpEvent, new KeyEventHandler(OnRootKeyUp), true);

        StepBackButton.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => OnTransportHoldPressed(-1, e)), true);
        StepBackButton.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) => OnTransportHoldReleased(-1, e)), true);
        StepBackButton.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndTransportHoldFromCaptureLost(-1)), true);
        StepForwardButton.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => OnTransportHoldPressed(1, e)), true);
        StepForwardButton.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) => OnTransportHoldReleased(1, e)), true);
        StepForwardButton.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndTransportHoldFromCaptureLost(1)), true);

        VideoPanel.DragOver += OnDragOver;
        VideoPanel.Drop += OnDrop;
        VideoPanel.SizeChanged += (_, _) => UpdateSwapChainSize();
        VideoPanel.Tapped += OnVideoTapped;
        VideoPanel.DoubleTapped += OnVideoDoubleTapped;
        VideoPanel.PointerPressed += OnVideoPointerPressed;
        VideoPanel.PointerMoved += OnVideoPointerMoved;
        VideoPanel.PointerReleased += OnVideoPointerReleased;
        VideoPanel.PointerCaptureLost += OnVideoPointerCaptureLost;

        TopScrim.PointerEntered += (_, _) => { _pointerOverChrome = true; ShowChrome(); };
        TopScrim.PointerExited += (_, _) => { _pointerOverChrome = false; ScheduleHide(); };
        TopBar.PointerEntered += (_, _) => { _pointerOverChrome = true; ShowChrome(); };
        TopBar.PointerExited += (_, _) => { _pointerOverChrome = false; ScheduleHide(); };
        PlayerBar.PointerEntered += (_, _) => { _pointerOverChrome = true; ShowChrome(); };
        PlayerBar.PointerExited += (_, _) => { _pointerOverChrome = false; ScheduleHide(); };
        PlayerBar.SizeChanged += (_, _) => UpdateResponsiveBarControls();

        DrawerSubtitlesScroll.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, _) =>
        {
            _lastSubUserScrollSec = _animClock.Elapsed.TotalSeconds;
        }), true);
        DrawerSubtitlesScroll.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) =>
        {
            _subUserDraggingScroll = true;
            _lastSubUserScrollSec = _animClock.Elapsed.TotalSeconds;
        }), true);
        DrawerSubtitlesScroll.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) =>
        {
            _subUserDraggingScroll = false;
            _lastSubUserScrollSec = _animClock.Elapsed.TotalSeconds;
        }), true);
        DrawerSubtitlesScroll.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) =>
        {
            _subUserDraggingScroll = false;
        }), true);
        DrawerSubtitlesScroll.ViewChanged += (_, _) =>
        {
            double now = _animClock.Elapsed.TotalSeconds;
            if (now - _lastSubAutoScrollSec > 0.45)
                _lastSubUserScrollSec = now;
        };

        CursorHelper.SetCursor(SideDrawer, CursorHelper.ArrowCursor);
        SideDrawer.PointerEntered += (_, _) =>
        {
            _pointerOverDrawer = true;
            RestoreCursor();
        };
        SideDrawer.PointerExited += (_, _) =>
        {
            _pointerOverDrawer = false;
            if (!_chromeVisible)
            {
                _cursorHideTimer.Stop();
                _cursorHideTimer.Start();
            }
            else
            {
                ScheduleHide();
            }
        };

        Timeline.SeekRequested += OnTimelineSeekRequested;
        Timeline.ScrubMoved += OnTimelineScrubMoved;
        Timeline.HoverMoved += OnTimelineHoverMoved;
        Timeline.HoverExited += HideThumbPreview;

        WaveformView.ScrubMoved += sec =>
        {
            if (_player is null) return;
            ShowChrome();
            double us = sec * 1_000_000.0;
            CurrentTime.Text = FormatClock(us);
            TotalTime.Text = FormatRightTime(us, _player.DurationUs);
            Timeline.PositionSeconds = sec;
        };
        WaveformView.SeekRequested += sec =>
        {
            if (_player is not null)
                DoSeek(sec * 1_000_000.0);
            ScheduleHide();
        };

        VideoWaveformView.ScrubMoved += sec =>
        {
            if (!HasActiveMedia) return;
            double us = sec * 1_000_000.0;
            CurrentTime.Text = FormatClock(us);
            TotalTime.Text = FormatRightTime(us, ActiveDurationUs);
            Timeline.PositionSeconds = sec;
        };
        VideoWaveformView.SeekRequested += sec =>
        {
            if (HasActiveMedia)
                DoSeek(sec * 1_000_000.0);
        };

        VolumeBar.VolumeChanged += OnVolumeBarChanged;

        _speedPresetButtons = new[]
        {
            (0.5f, SpeedPreset05),
            (1f, SpeedPreset10),
            (1.25f, SpeedPreset125),
            (1.5f, SpeedPreset15),
            (1.75f, SpeedPreset175),
            (2f, SpeedPreset20),
        };
        ApplyMonochromeResources(SpeedSlider.Resources);
        ApplyMonochromeResources(LoudnessFlyoutSlider.Resources);
        ApplyMonochromeResources(MarkerNoteInput.Resources);
        ApplyMonochromeResources(SubtitleSearchInput.Resources);
        var selHighlight = new SolidColorBrush(Color.FromArgb(0xFF, 0x47, 0x55, 0x69));
        MarkerNoteInput.SelectionHighlightColor = selHighlight;
        SubtitleSearchInput.SelectionHighlightColor = selHighlight;
        ConfigureMultilineTextBox(MarkerNoteInput);
        ApplyMonochromeResources(WhisperModelCombo.Resources);
        ApplyMonochromeResources(WhisperLangCombo.Resources);
        ApplyMonochromeResources(WhisperProgressBar.Resources);
        InitWhisperControls();
        UpdateSpeedUi();

        BuildQuickMarkerButtons();
        UpdateDrawerTabStyles();
        ApplyLocalization();

        Closed += OnClosed;
        AppWindow.Closing += OnAppWindowClosing;
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated)
                Root.Focus(FocusState.Programmatic);
            else
                RestoreCursor();
        };
    }

    private DispatcherQueueTimer CreateTimer(TimeSpan interval, Action tick)
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = interval;
        timer.IsRepeating = false;
        timer.Tick += (_, _) => tick();
        return timer;
    }

    // ====================== startup & composition ======================

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        _rootLoadedTcs.TrySetResult();
        // Keep D3D11 VideoRenderer lazy on first media open for fast startup.
        InitComposition();
        UpdateTitleMarquee();
        PopulateEmptyRecentList();
        Root.Focus(FocusState.Programmatic);
        CompositionTarget.Rendering += OnRendering;
        if (_settings.CheckUpdatesOnStart)
            _ = CheckUpdatesSilentlyAsync();
    }

    private async Task CheckUpdatesSilentlyAsync()
    {
        var info = await UpdateService.CheckForUpdateAsync();
        if (_closing || info is null) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closing)
                ShowToast(Loc.T("update.available_body", info.LatestVersion, UpdateService.CurrentVersion));
        });
    }

    private void ApplyLocalization()
    {
        EmptyTitleText.Text = Loc.T("empty.title");
        EmptySubtitleText.Text = Loc.T("empty.subtitle");
        EmptyOpenText.Text = Loc.T("empty.open");
        EmptyRecentHeader.Text = Loc.T("empty.recent");
        DropHintText.Text = Loc.T("empty.drop_hint");

        ToolTipService.SetToolTip(ZoomBadgeButton, Loc.T("controls.zoom_reset"));

        DrawerTabInfo.Content = Loc.T("drawer.tab_info");
        DrawerTabMarkers.Content = Loc.T("drawer.tab_markers");
        DrawerTabSubtitles.Content = Loc.T("drawer.tab.subtitles");
        ToolTipService.SetToolTip(DrawerCloseButton, Loc.T("app.close_esc"));
        ToolTipService.SetToolTip(DrawerEdgeHandle, Loc.CurrentLanguage == "ru"
            ? "Боковая панель (потяните влево или нажмите)"
            : "Side panel (drag left or click)");
        DrawerQuickMarkerHeader.Text = Loc.T("drawer.quick_marker");
        MarkerNoteInput.PlaceholderText = Loc.T("drawer.marker_placeholder");
        ToolTipService.SetToolTip(AddMarkerConfirmButton, Loc.T("drawer.marker_add_tooltip"));
        SubtitleSearchInput.PlaceholderText = Loc.T("subs.searchPlaceholder");
        LoadSubtitleFileText.Text = Loc.T("subtitles.open_file_short");
        ToolTipService.SetToolTip(LoadSubtitleFileButton, Loc.T("subtitles.open_file"));
        LoudnessFlyoutHeader.Text = Loc.T("settings.loudness_norm");
        UpdateWhisperLocalizedLabels();
        UpdateWhisperButtonLabel();

        ToolTipService.SetToolTip(TotalTimeButton, Loc.T("controls.time_mode_tooltip"));
        ToolTipService.SetToolTip(MuteButton, Loc.T("controls.mute"));
        ToolTipService.SetToolTip(StepBackButton, Loc.T("controls.step_back"));
        ToolTipService.SetToolTip(StepForwardButton, Loc.T("controls.step_forward"));
        ToolTipService.SetToolTip(PrevButton, Loc.T("controls.prev_photo"));
        ToolTipService.SetToolTip(NextButton, Loc.T("controls.next_photo"));
        ToolTipService.SetToolTip(AudioTracksButton, Loc.T("controls.audio_tracks"));
        ToolTipService.SetToolTip(SubtitlesButton, Loc.T("controls.subtitles"));
        ToolTipService.SetToolTip(LoopButton, Loc.T("controls.loop"));
        ToolTipService.SetToolTip(SpeedButton, Loc.T("controls.speed_tooltip"));
        SpeedFlyoutHeader.Text = Loc.T("controls.speed");
        ToolTipService.SetToolTip(MarkerButton, Loc.T("controls.add_marker"));
        ToolTipService.SetToolTip(ScreenshotButton, Loc.T("controls.screenshot"));
        ToolTipService.SetToolTip(FullscreenButton, Loc.T("controls.fullscreen"));
        ToolTipService.SetToolTip(MoreButton, Loc.T("app.more"));

        MoreMenuOpen.Text = Loc.T("app.open_ellipsis");
        MoreMenuInfo.Text = Loc.T("context.file_info");
        MoreMenuMarkers.Text = Loc.T("context.markers");
        MoreMenuSubtitles.Text = Loc.T("drawer.tab.subtitles");
        MoreMenuSettings.Text = Loc.T("app.settings");
        MoreMenuExit.Text = Loc.T("app.exit");

        if (!_openingIndicatorPending)
            BufferingText.Text = Loc.T("toast.buffering");

        foreach (var (color, btn) in _markerColorButtons)
            ToolTipService.SetToolTip(btn, Loc.T("drawer.marker_color_tooltip", ColorName(color)));

        RefreshDrawerIfOpen();
    }

    private void InitComposition()
    {
        if (_compositionReady) return;
        _compositionReady = true;

        _topBarVisual = PrepareTranslationVisual(TitleHostPanel);
        _topScrimVisual = PrepareTranslationVisual(TopScrim);
        _playerBarVisual = PrepareTranslationVisual(PlayerBar);
        _subtitleVisual = PrepareTranslationVisual(SubtitleBox);
        _drawerVisual = PrepareTranslationVisual(SideDrawer);
        _drawerEdgeHandleVisual = PrepareTranslationVisual(DrawerEdgeHandle);
        _playButtonVisual = ElementCompositionPreview.GetElementVisual(PlayButton);
        _hudVisual = ElementCompositionPreview.GetElementVisual(CenterHud);
        _toastVisual = PrepareTranslationVisual(ToastBox);
        _flashVisual = ElementCompositionPreview.GetElementVisual(ScreenshotFlash);
        _thumbVisual = ElementCompositionPreview.GetElementVisual(ThumbPreview);

        _compositor = _playerBarVisual.Compositor;

        _drawerVisual.Opacity = 0f;
        _drawerVisual.Properties.InsertVector3("Translation", new Vector3(DrawerSlideOffset, 0f, 0f));

        _hudVisual.Opacity = 0f;
        if (ToastBox.Visibility == Visibility.Visible)
        {
            _toastVisual.Opacity = 1f;
            _toastVisual.Properties.InsertVector3("Translation", Vector3.Zero);
        }
        else
        {
            _toastVisual.Opacity = 0f;
            _toastVisual.Properties.InsertVector3("Translation", new Vector3(0f, -8f, 0f));
        }
        _flashVisual.Opacity = 0f;
        ScreenshotFlash.Opacity = 1.0; // Drive flash solely via Composition visual opacity.
        _thumbVisual.Opacity = 0f;

        var thumbShadow = _compositor.CreateDropShadow();
        thumbShadow.Color = Color.FromArgb(220, 0, 0, 0);
        thumbShadow.BlurRadius = 32f;
        thumbShadow.Offset = new Vector3(0f, 10f, 0f);
        thumbShadow.Opacity = 0.85f;
        _thumbShadowVisual = _compositor.CreateSpriteVisual();
        _thumbShadowVisual.Shadow = thumbShadow;
        UpdateThumbShadowSize();
        ElementCompositionPreview.SetElementChildVisual(ThumbShadowHost, _thumbShadowVisual);

        UpdateSubtitleShift(animate: false);
    }

    private static Visual PrepareTranslationVisual(UIElement element)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        return ElementCompositionPreview.GetElementVisual(element);
    }

    private CompositionEasingFunction CreateEaseOut()
    {
        return _compositor!.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));
    }

    private void AnimateScalar(Visual visual, string property, float to, int ms, float? from = null)
    {
        if (_compositor is null) return;
        var anim = _compositor.CreateScalarKeyFrameAnimation();
        anim.Duration = TimeSpan.FromMilliseconds(ms);
        if (from.HasValue)
            anim.InsertKeyFrame(0f, from.Value);
        anim.InsertKeyFrame(1f, to, CreateEaseOut());
        visual.StartAnimation(property, anim);
    }

    private void EnsureRenderer()
    {
        if (_renderer is not null) return;
        _renderer = new VideoRenderer(VideoPanel);
        _renderer.SetBlurEnabled(!_settings.SolidFillUi);
        _renderer.SetCheckerboard(_checkerboard);
        _renderer.SetLut(_activeLut);
        UpdateSwapChainSize();
    }

    private void SetActiveLut(Lut3D? lut, bool isAuto, bool notify = false)
    {
        bool nextAuto = lut is not null && isAuto;
        bool changed = !ReferenceEquals(_activeLut, lut) || _activeLutIsAuto != nextAuto;
        _activeLut = lut;
        _activeLutIsAuto = nextAuto;
        _renderer?.SetLut(lut);
        RefreshDrawerIfOpen();
        if (changed)
        {
            if (lut is not null)
                DiagnosticsLog.Info("LUT", $"Applied {(isAuto ? "auto " : "")}{lut.Name}");
            else
                DiagnosticsLog.Info("LUT", "Cleared");
        }
        if (notify)
        {
            string autoTag = Loc.CurrentLanguage == "ru" ? "авто" : "auto";
            ShowToast(lut is null
                ? Loc.T("toast.lut_cleared")
                : (isAuto ? $"LUT ({autoTag}): {lut.Name}" : Loc.T("context.lut_applied", lut.Name)));
        }
    }

    private void UpdateSwapChainSize()
    {
        if (_renderer is null) return;
        int w = (int)Math.Round(VideoPanel.ActualWidth * VideoPanel.CompositionScaleX);
        int h = (int)Math.Round(VideoPanel.ActualHeight * VideoPanel.CompositionScaleY);
        if (w > 0 && h > 0) _renderer.Resize(w, h);
    }

    // ====================== render loop ======================

    private void OnRendering(object? sender, object e)
    {
        double now = _animClock.Elapsed.TotalSeconds;
        double dt = _lastRenderTimeSec > 0 ? Math.Clamp(now - _lastRenderTimeSec, 0.001, 0.05) : 0.016;
        _lastRenderTimeSec = now;

        _chromeOpacity = EvaluateEasedOpacity(now, _chromeAnimStartTime, ChromeAnimDurationSec, _chromeAnimStart, _chromeAnimTarget);
        if (!_drawerEdgeDragging)
            _drawerOpacity = EvaluateEasedOpacity(now, _drawerAnimStartTime, DrawerAnimDurationSec, _drawerAnimStart, _drawerAnimTarget);
        _hudOpacity = EvaluateEasedOpacity(now, _hudAnimStartTime, _hudAnimDurationSec, _hudAnimStart, _hudAnimTarget);
        _hudScale = EvaluateEasedOpacity(now, _hudScaleStartTime, _hudScaleDurationSec, _hudScaleStart, _hudScaleTarget);

        if (_hudVisual is not null && CenterHud.Visibility == Visibility.Visible)
        {
            float cx = (float)(CenterHud.ActualWidth * 0.5);
            float cy = (float)(CenterHud.ActualHeight * 0.5);
            if (cx > 0 && cy > 0)
                _hudVisual.CenterPoint = new Vector3(cx, cy, 0f);
            _hudVisual.Opacity = _hudOpacity;
            _hudVisual.Scale = new Vector3(_hudScale, _hudScale, 1f);
            if (_hudOpacity <= 0.001f && _hudAnimTarget <= 0f)
                CenterHud.Visibility = Visibility.Collapsed;
        }

        if (_marqueeActive)
        {
            if (_marqueePauseTimer > 0)
            {
                _marqueePauseTimer -= dt;
            }
            else
            {
                _marqueeOffset += MarqueeSpeedPxPerSec * dt;
                if (_marqueeOffset >= _marqueeCycleWidth)
                {
                    _marqueeOffset = 0;
                    _marqueePauseTimer = MarqueePauseSec;
                }
            }
            Canvas.SetLeft(TitleText, -_marqueeOffset);
            Canvas.SetLeft(TitleTextClone, _marqueeCycleWidth - _marqueeOffset);
        }

        if (_mediaOpen && !_isPhoto && _inPointUs.HasValue)
            Timeline.TickInOutPulse(now);

        if (_mediaOpen && !_isPhoto && _player is not null && !_player.Info.HasVideo)
            WaveformView.TickAnimation(dt);
        if (_mediaOpen && !_isPhoto && VideoWaveformBox.Visibility == Visibility.Visible)
            VideoWaveformView.TickAnimation(dt);

        if (_renderer is not null)
        {
            if (_zoomAnimating)
            {
                double viewW = VideoPanel.ActualWidth * VideoPanel.CompositionScaleX;
                double viewH = VideoPanel.ActualHeight * VideoPanel.CompositionScaleY;
                ClampTargetPan(viewW, viewH);

                float alpha = 1f - MathF.Exp(-16f * (float)dt);
                float nextZoom = _renderer.Zoom + (_targetZoom - _renderer.Zoom) * alpha;
                float nextPanX = _renderer.PanX + (_targetPanX - _renderer.PanX) * alpha;
                float nextPanY = _renderer.PanY + (_targetPanY - _renderer.PanY) * alpha;

                if (MathF.Abs(_targetZoom - nextZoom) < 0.002f &&
                    MathF.Abs(_targetPanX - nextPanX) < 0.3f &&
                    MathF.Abs(_targetPanY - nextPanY) < 0.3f)
                {
                    _renderer.SetViewTransform(_targetZoom, _targetPanX, _targetPanY);
                    _targetZoom = _renderer.Zoom;
                    _targetPanX = _renderer.PanX;
                    _targetPanY = _renderer.PanY;
                    _zoomAnimating = false;
                }
                else
                {
                    _renderer.SetViewTransform(nextZoom, nextPanX, nextPanY);
                }
            }

            UpdateGpuGlassBlur();
        }

        if (_brawPlayer is not null)
        {
            double pos = _brawPlayer.PositionUs;
            double dur = _brawPlayer.DurationUs;
            int seekGen = _brawPlayer.SeekGeneration;
            if (seekGen != _lastSeekGen)
            {
                _lastSeekGen = seekGen;
                _next = null;
            }

            if (_next is null) _brawPlayer.TryTakeFrame(out _next);
            while (_next is not null && _next.PtsUs <= pos + 800)
            {
                _shown = _next;
                _next = null;
                if (!_brawPlayer.TryTakeFrame(out _next)) break;
            }

            if (_renderer is not null && _shown is not null && !ReferenceEquals(_shown, _uploaded))
            {
                _renderer.Upload(_shown);
                _uploaded = _shown;
            }

            if (!_loopEnabled && _brawPlayer.IsPlaying && dur > 0 && pos >= dur - 1500)
            {
                _brawPlayer.Pause();
                _brawPlayer.SetPosition(dur);
                SetPlayButtonState(playing: false);
                _smtc?.SetPlaybackState(false, true);
                _taskbar?.SetPlaybackState(hasMedia: true, isPlaying: false);
                ShowChrome();
            }

            UpdateTimeUi(pos);
            _taskbar?.SetProgress(pos, dur);
            Timeline.BufferedSeconds = dur / 1_000_000.0;
            SyncPlaybackBufferingIndicator(false);
            SubtitleBox.Visibility = Visibility.Collapsed;
            UpdateVisibleAnnotations(pos);
        }
        else if (_player is not null)
        {
            double pos = _player.PositionUs;
            int seekGen = _player.SeekGeneration;
            if (seekGen != _lastSeekGen)
            {
                _lastSeekGen = seekGen;
                if (_next is not null)
                {
                    if (!ReferenceEquals(_next, _shown) && !ReferenceEquals(_next, _uploaded))
                        _player.ReturnFrame(_next);
                    _next = null;
                }
            }

            if (_next is null) _player.TryTakeFrame(out _next);
            while (_next is not null && _next.PtsUs <= pos + 800)
            {
                if (_shown is not null && !ReferenceEquals(_shown, _uploaded))
                    _player.ReturnFrame(_shown);
                _shown = _next;
                _next = null;
                if (!_player.TryTakeFrame(out _next)) break;
            }

            if (_renderer is not null && _shown is not null && !ReferenceEquals(_shown, _uploaded))
            {
                var prevUploaded = _uploaded;
                _renderer.Upload(_shown);
                _uploaded = _shown;
                if (prevUploaded is not null && !ReferenceEquals(prevUploaded, _shown))
                    _player.ReturnFrame(prevUploaded);
            }

            if (!_loopEnabled && _player.IsPlaying && _player.DurationUs > 0 && pos >= _player.DurationUs - 1500)
            {
                _player.Pause();
                _player.SetPosition(_player.DurationUs);
                SetPlayButtonState(playing: false);
                _smtc?.SetPlaybackState(false, true);
                _taskbar?.SetPlaybackState(hasMedia: true, isPlaying: false);
                ShowChrome();
            }

            UpdateTimeUi(pos);
            _taskbar?.SetProgress(pos, _player.DurationUs);
            Timeline.BufferedSeconds = _player.BufferedUntilUs / 1_000_000.0;
            SyncPlaybackBufferingIndicator(_player.IsBuffering);
            UpdateSubtitle(pos);
            if (!_isPhoto && !_player.Info.HasVideo)
                WaveformView.SetPosition(pos / 1_000_000.0);
            if (!_isPhoto && VideoWaveformBox.Visibility == Visibility.Visible)
                VideoWaveformView.SetPosition(pos / 1_000_000.0);
            if (!_isPhoto && _player.Info.HasVideo)
                UpdateVisibleAnnotations(pos);
        }

        _renderer?.Render();
    }

    private static float EvaluateEasedOpacity(double now, double startTime, double duration, float from, float to)
    {
        if (Math.Abs(to - from) < 0.0005f) return to;
        double t = Math.Clamp((now - startTime) / duration, 0.0, 1.0);
        double inv = 1.0 - t;
        double eased = 1.0 - inv * inv * inv;
        return (float)(from + (to - from) * eased);
    }

    private void UpdateGpuGlassBlur()
    {
        if (_renderer is null) return;

        if (!_mediaOpen || VideoPanel.Visibility != Visibility.Visible)
        {
            TitleButton.Background = SolidFillBarBrush;
            _renderer.SetChromeBlur(0, 0, 0f);
            _renderer.SetGlassRegions(default, default);
            return;
        }
        TitleButton.Background = _settings.SolidFillUi ? SolidFillBarBrush : FloatingBarBrush;

        // Fast path: when all chrome, drawer and video waveform are hidden, skip TransformToVisual() completely.
        if (_chromeOpacity <= 0.001f && _drawerOpacity <= 0.001f && VideoWaveformBox.Visibility != Visibility.Visible)
        {
            _renderer.SetChromeBlur(0, 0, 0f);
            _renderer.SetGlassRegions(default, default);
            return;
        }

        double scaleX = VideoPanel.CompositionScaleX;
        double scaleY = VideoPanel.CompositionScaleY;

        GlassRegion drawerRegion = default;
        if (_drawerOpacity > 0.001f && SideDrawer.Visibility == Visibility.Visible && SideDrawer.ActualWidth > 0 && SideDrawer.ActualHeight > 0)
        {
            try
            {
                var pt = SideDrawer.TransformToVisual(VideoPanel).TransformPoint(new Point(0, 0));
                float slideX = (1f - _drawerOpacity) * DrawerSlideOffset;
                drawerRegion = new GlassRegion(
                    (float)((pt.X + slideX) * scaleX),
                    (float)(pt.Y * scaleY),
                    (float)(SideDrawer.ActualWidth * scaleX),
                    (float)(SideDrawer.ActualHeight * scaleY),
                    (float)(16.0 * scaleX),
                    _drawerOpacity);
            }
            catch
            {
                drawerRegion = default;
            }
        }

        GlassRegion topPillRegion = default;
        if (_chromeOpacity > 0.001f && TitleButton.Visibility == Visibility.Visible && TitleButton.ActualWidth > 0 && TitleButton.ActualHeight > 0)
        {
            try
            {
                var pt = TitleButton.TransformToVisual(VideoPanel).TransformPoint(new Point(0, 0));
                float slideY = (1f - _chromeOpacity) * -10f;
                topPillRegion = new GlassRegion(
                    (float)(pt.X * scaleX),
                    (float)((pt.Y + slideY) * scaleY),
                    (float)(TitleButton.ActualWidth * scaleX),
                    (float)(TitleButton.ActualHeight * scaleY),
                    (float)(17.0 * scaleX),
                    _chromeOpacity,
                    ShadowStrength: 0.40f);
            }
            catch
            {
                topPillRegion = default;
            }
        }

        // CenterHud uses a clean smoked dark XAML badge without GPU blur so scale/fade animations
        // stay 100% locked with zero DWM/SwapChain 1-frame phase lag.
        GlassRegion hudRegion = default;

        GlassRegion waveformRegion = default;
        if (VideoWaveformBox.Visibility == Visibility.Visible && VideoWaveformBox.ActualWidth > 0 && VideoWaveformBox.ActualHeight > 0)
        {
            // Drive both XAML Translation.Y and GPU blur rect from the exact same eased offset
            // so there is zero double-offset and zero phase lag during chrome show/hide.
            float waveShiftY = _chromeOpacity * (_barStyle == PlayerBarStyle.Floating ? SubtitleOffsetFloating : SubtitleOffsetFullWidth);
            VideoWaveformBox.Translation = new Vector3(0f, waveShiftY, 0f);
            double waveX = (VideoPanel.ActualWidth - VideoWaveformBox.ActualWidth) * 0.5;
            double waveY = VideoPanel.ActualHeight - VideoWaveformBox.ActualHeight - 22.0 + waveShiftY;
            waveformRegion = new GlassRegion(
                (float)(waveX * scaleX),
                (float)(waveY * scaleY),
                (float)(VideoWaveformBox.ActualWidth * scaleX),
                (float)(VideoWaveformBox.ActualHeight * scaleY),
                (float)(16.0 * scaleX),
                1f,
                ShadowStrength: 0.45f);
        }

        if (_barStyle == PlayerBarStyle.Floating)
        {
            GlassRegion barRegion = default;
            if (_chromeOpacity > 0.001f && PlayerBar.ActualWidth > 0 && PlayerBar.ActualHeight > 0)
            {
                try
                {
                    var pt = PlayerBar.TransformToVisual(VideoPanel).TransformPoint(new Point(0, 0));
                    float slideY = (1f - _chromeOpacity) * 12f;
                    barRegion = new GlassRegion(
                        (float)(pt.X * scaleX),
                        (float)((pt.Y + slideY) * scaleY),
                        (float)(PlayerBar.ActualWidth * scaleX),
                        (float)(PlayerBar.ActualHeight * scaleY),
                        (float)(20.0 * scaleX),
                        _chromeOpacity);
                }
                catch
                {
                    barRegion = default;
                }
            }

            _renderer.SetChromeBlur(0, 0, 0f);
            _renderer.SetGlassRegions(barRegion, drawerRegion, topPillRegion, hudRegion, waveformRegion);
        }
        else
        {
            int bottomPx = _chromeOpacity > 0.001f ? (int)Math.Round(PlayerBar.ActualHeight * scaleY) : 0;
            _renderer.SetChromeBlur(0, bottomPx, _chromeOpacity);
            _renderer.SetGlassRegions(default, drawerRegion, topPillRegion, hudRegion, waveformRegion);
        }
    }

    private void UpdateSubtitle(double posUs)
    {
        if (_player is null || _isPhoto)
        {
            SetActiveSubtitleHighlight(-1);
            SubtitleBox.Visibility = Visibility.Collapsed;
            return;
        }

        int activeIdx = FindSubtitleIndexAt(_editableSubtitles, posUs);
        SetActiveSubtitleHighlight(activeIdx);

        if (!_subtitleOverlayVisible)
        {
            SubtitleBox.Visibility = Visibility.Collapsed;
            return;
        }

        string? text = activeIdx >= 0 ? _editableSubtitles[activeIdx].Text : null;
        if (string.IsNullOrWhiteSpace(text))
        {
            SubtitleBox.Visibility = Visibility.Collapsed;
            return;
        }

        if (!string.Equals(SubtitleText.Text, text, StringComparison.Ordinal))
            SubtitleText.Text = text;
        SubtitleBox.Visibility = Visibility.Visible;
    }

    private static int FindSubtitleIndexAt(IReadOnlyList<SubtitleEvent> events, double positionUs)
    {
        int count = events.Count;
        if (count == 0) return -1;

        int lo = 0, hi = count - 1, idx = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (events[mid].StartUs <= positionUs)
            {
                idx = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        for (int i = idx; i >= 0; i--)
        {
            var ev = events[i];
            if (positionUs >= ev.StartUs && positionUs < ev.EndUs)
                return i;
        }
        return -1;
    }

    private void SetActiveSubtitleHighlight(int activeIdx)
    {
        if (_activeSubtitleIndex == activeIdx) return;
        _activeSubtitleIndex = activeIdx;
        if (_renderedSubtitleCards.Count == 0) return;

        Border? activeCard = null;
        foreach (var (idx, card) in _renderedSubtitleCards)
        {
            bool active = idx == activeIdx;
            card.Background = active ? SubtitleCardActiveBgBrush : SubtitleCardBgBrush;
            card.BorderBrush = active ? SubtitleCardActiveBorderBrush : SubtitleCardBorderBrush;
            if (active) activeCard = card;
        }

        if (activeCard is not null &&
            _drawerOpen &&
            _drawerTab == DrawerTab.Subtitles &&
            _editingSubtitleIndex < 0 &&
            !_subUserDraggingScroll &&
            (_animClock.Elapsed.TotalSeconds - _lastSubUserScrollSec) >= SubAutoScrollPauseAfterUserSec &&
            DrawerSubtitlesScroll.ViewportHeight > 0)
        {
            try
            {
                var pt = activeCard.TransformToVisual(DrawerSubtitlesList).TransformPoint(new Point(0, 0));
                double targetOffset = Math.Max(0, pt.Y - DrawerSubtitlesScroll.ViewportHeight * 0.35);
                double maxOffset = Math.Max(0, DrawerSubtitlesScroll.ScrollableHeight);
                targetOffset = Math.Min(targetOffset, maxOffset);
                if (Math.Abs(targetOffset - DrawerSubtitlesScroll.VerticalOffset) > 6.0)
                {
                    _lastSubAutoScrollSec = _animClock.Elapsed.TotalSeconds;
                    DrawerSubtitlesScroll.ChangeView(null, targetOffset, null, disableAnimation: false);
                }
            }
            catch
            {
            }
        }
    }

    private void UpdateTimeUi(double posUs)
    {
        double totalUs = ActiveDurationUs;
        if (!Timeline.IsScrubbing && !WaveformView.IsScrubbing && !VideoWaveformView.IsScrubbing)
        {
            CurrentTime.Text = FormatClock(posUs);
            TotalTime.Text = FormatRightTime(posUs, totalUs);

            if (HasActiveMedia && totalUs > 0)
                Timeline.PositionSeconds = posUs / 1_000_000.0;
        }
    }

    private string FormatRightTime(double posUs, double totalUs)
    {
        if (_isPhoto) return "";
        return _timeMode switch
        {
            TimeDisplayMode.Remaining => "-" + FormatClock(Math.Max(0, totalUs - posUs)),
            TimeDisplayMode.Timecode => FormatTimecode(posUs, ActiveMediaInfo?.Fps ?? 25.0),
            _ => FormatClock(totalUs),
        };
    }

    private static string FormatClock(double us)
    {
        if (us < 0 || double.IsNaN(us)) us = 0;
        var ts = TimeSpan.FromSeconds(us / 1_000_000.0);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
            : $"{ts.Minutes:00}:{ts.Seconds:00}";
    }

    private static string FormatTimecode(double us, double fps)
    {
        if (us < 0 || double.IsNaN(us)) us = 0;
        double safeFps = fps > 0.001 && !double.IsNaN(fps) ? fps : 25.0;
        int nominalFps = Math.Max(1, (int)Math.Round(safeFps));
        long totalFrames = (long)Math.Floor((us / 1_000_000.0) * safeFps + 1e-6);
        long ff = totalFrames % nominalFps;
        long totalSec = totalFrames / nominalFps;
        long s = totalSec % 60;
        long m = (totalSec / 60) % 60;
        long h = totalSec / 3600;
        return $"{h:00}:{m:00}:{s:00}:{ff:00}";
    }

    private void OnTotalTimeClick(object sender, RoutedEventArgs e)
    {
        if (!HasActiveMedia || _isPhoto) return;

        _timeMode = _timeMode switch
        {
            TimeDisplayMode.Duration => TimeDisplayMode.Remaining,
            TimeDisplayMode.Remaining => TimeDisplayMode.Timecode,
            _ => TimeDisplayMode.Duration,
        };
        _settings.TimeMode = _timeMode;
        SettingsStore.Save(_settings);

        TotalTime.Text = FormatRightTime(ActivePositionUs, ActiveDurationUs);
        string label = _timeMode switch
        {
            TimeDisplayMode.Remaining => Loc.T("controls.time_remaining"),
            TimeDisplayMode.Timecode => Loc.T("controls.time_timecode"),
            _ => Loc.T("controls.time_duration"),
        };
        ShowToast(label);
        Root.Focus(FocusState.Programmatic);
    }

    // ====================== bar styles ======================

    private void ApplyBarStyle(PlayerBarStyle style)
    {
        _barStyle = style;

        if (style == PlayerBarStyle.Floating)
        {
            PlayerBar.HorizontalAlignment = HorizontalAlignment.Stretch;
            PlayerBar.MaxWidth = _isPhoto ? 560 : 860;
            PlayerBar.Margin = new Thickness(24, 0, 24, 20);
            PlayerBar.CornerRadius = new CornerRadius(20);
            PlayerBar.BorderThickness = new Thickness(0);
            PlayerBar.BorderBrush = FloatingBarBorderBrush;
            PlayerBar.Background = _settings.SolidFillUi ? SolidFillBarBrush : FloatingBarBrush;
            PlayerBarContent.Padding = new Thickness(22, 14, 22, 16);
            SideDrawer.Margin = new Thickness(0, 62, 16, 142);
        }
        else
        {
            PlayerBar.HorizontalAlignment = HorizontalAlignment.Stretch;
            PlayerBar.MaxWidth = double.PositiveInfinity;
            PlayerBar.Margin = new Thickness(0);
            PlayerBar.CornerRadius = new CornerRadius(0);
            PlayerBar.BorderThickness = new Thickness(0);
            PlayerBar.BorderBrush = TransparentBrush;
            PlayerBar.Background = _settings.SolidFillUi ? SolidFillFullWidthBrush : FullWidthBarBrush;
            PlayerBarContent.Padding = new Thickness(28, 36, 28, 16);
            SideDrawer.Margin = new Thickness(0, 62, 16, 130);
        }

        SideDrawer.Background = _settings.SolidFillUi
            ? SolidFillDrawerBrush
            : GetBrush("GlassSurfaceStrongBrush", Color.FromArgb(0xAD, 0x0C, 0x0E, 0x14));
        bool useGpuGlass = !_settings.SolidFillUi && _mediaOpen && VideoPanel.Visibility == Visibility.Visible;
        TitleButton.Background = useGpuGlass ? FloatingBarBrush : SolidFillBarBrush;
        VideoWaveformBox.Background = _settings.SolidFillUi ? SolidFillBarBrush : FloatingBarBrush;
        CenterHud.Background = _settings.SolidFillUi
            ? SolidFillBarBrush
            : new SolidColorBrush(Color.FromArgb(0xC8, 0x09, 0x0B, 0x10));
        _renderer?.SetBlurEnabled(!_settings.SolidFillUi);

        UpdateSubtitleShift(animate: _compositionReady);
        UpdateResponsiveBarControls();
    }

    private void ApplyBottomBarButtonVisibility() => UpdateResponsiveBarControls();

    private void UpdateResponsiveBarControls()
    {
        bool isAudioOnly = _mediaOpen && !_isPhoto && !ActiveHasVideo;
        bool isVideo = _mediaOpen && !_isPhoto && ActiveHasVideo;
        bool allowMediaButtons = !_isPhoto;
        bool canScreenshot = !isAudioOnly;
        double w = Root.ActualWidth > 0 ? Root.ActualWidth : 900;

        StepBackButton.Visibility = allowMediaButtons && _settings.ShowStepButtons ? Visibility.Visible : Visibility.Collapsed;
        StepForwardButton.Visibility = allowMediaButtons && _settings.ShowStepButtons ? Visibility.Visible : Visibility.Collapsed;
        LoopButton.Visibility = allowMediaButtons && _settings.ShowLoopButton && w >= 540 ? Visibility.Visible : Visibility.Collapsed;
        SpeedButton.Visibility = allowMediaButtons && _settings.ShowSpeedButton && w >= 520 ? Visibility.Visible : Visibility.Collapsed;
        MarkerButton.Visibility = allowMediaButtons && _mediaOpen && _settings.ShowMarkerButton && w >= 540 ? Visibility.Visible : Visibility.Collapsed;
        ScreenshotButton.Visibility = canScreenshot && _settings.ShowScreenshotButton && w >= 560 ? Visibility.Visible : Visibility.Collapsed;
        FullscreenButton.Visibility = _settings.ShowFullscreenButton ? Visibility.Visible : Visibility.Collapsed;
        VolumeBar.Visibility = !_isPhoto && w >= 680 ? Visibility.Visible : Visibility.Collapsed;
        WaveformView.Visibility = _settings.ShowAudioWaveform ? Visibility.Visible : Visibility.Collapsed;
        VideoWaveformBox.Width = Math.Clamp(w - 80, 320, 680);
        UpdateTitleMarquee();
    }

    private void UpdateSubtitleShift(bool animate)
    {
        float baseY = _chromeVisible
            ? (_barStyle == PlayerBarStyle.Floating ? SubtitleOffsetFloating : SubtitleOffsetFullWidth)
            : 0f;

        if (!animate)
            VideoWaveformBox.Translation = new Vector3(0f, baseY, 0f);

        if (_subtitleVisual is null) return;
        float subY = baseY + (VideoWaveformBox.Visibility == Visibility.Visible ? -84f : 0f);

        if (animate)
            AnimateScalar(_subtitleVisual, "Translation.Y", subY, 200);
        else
            _subtitleVisual.Properties.InsertVector3("Translation", new Vector3(0f, subY, 0f));
    }

    // ====================== drag & drop / opening media ======================

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        if (e.DragUIOverride is not null)
        {
            e.DragUIOverride.Caption = Loc.T("empty.drag_caption");
            e.DragUIOverride.IsCaptionVisible = true;
        }
        _dropHideTimer.Stop();
        SetDropOverlayVisible(true);
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        _dropHideTimer.Stop();
        _dropHideTimer.Start();
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        _dropHideTimer.Stop();
        SetDropOverlayVisible(false);
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        if (items.Count > 0 && items[0] is StorageFile file)
            OpenPath(file.Path);
    }

    private void SetDropOverlayVisible(bool visible)
    {
        if (_dropOverlayVisible == visible) return;
        _dropOverlayVisible = visible;
        DropOverlay.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnOpenClick(object sender, RoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        await PickFileAsync();
    }

    private async void OpenFileDialog() => await PickFileAsync();

    private async Task PickFileAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            picker.FileTypeFilter.Add("*");
            picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;

            var file = await picker.PickSingleFileAsync();
            if (file is not null) OpenPath(file.Path);
        }
        catch (Exception ex)
        {
            ShowError(Loc.T("toast.open_dialog_error", ex.Message));
        }
    }

    public void OpenInitialFileAndActivate(string path)
    {
        _pendingInitialActivate = true;
        _initialActivateTimer.Stop();
        _initialActivateTimer.Start();
        OpenFile(path);
    }

    private void CompleteInitialActivate()
    {
        if (!_pendingInitialActivate) return;
        _pendingInitialActivate = false;
        _initialActivateTimer.Stop();
        if (!_closing)
        {
            Activate();
        }
    }

    public void OpenFile(string path) => OpenPath(path);

    private void OpenPath(string path)
    {
        if (_embeddingInProgress) return;
        if (App.Instance is not null)
        {
            bool targetIsPhoto = ImageLoader.IsImage(path);
            if (targetIsPhoto && !_isPhotoWindow && _mediaOpen && !_isPhoto)
            {
                App.Instance.OpenFileRouted(path);
                return;
            }
            if (!targetIsPhoto && _isPhotoWindow)
            {
                App.Instance.OpenFileRouted(path);
                return;
            }
        }

        if (_markersDirtyForEmbed && _markersPath is not null &&
            !string.Equals(_markersPath, path, StringComparison.OrdinalIgnoreCase) &&
            MarkerStore.CanEmbed(_markersPath))
        {
            _ = EmbedPendingMarkersThenOpenAsync(path);
            return;
        }
        _markersDirtyForEmbed = false;
        ClearInOutRange();
        ExitAnnotationMode(clearPending: true);

        if (BrawSupport.IsBraw(path))
        {
            if (BrawSupport.NeedsSdkInstall(path))
            {
                CompleteInitialActivate();
                _ = ShowBrawSdkMissingDialogAsync();
                return;
            }
            _ = OpenBrawAsync(path);
            return;
        }

        if (ImageLoader.IsImage(path))
            _ = OpenPhotoAsync(path);
        else
            _ = OpenMediaAsync(path);
    }

    private async Task ShowBrawSdkMissingDialogAsync()
    {
        if (_closing || Root.XamlRoot is null) return;
        try
        {
            var dialog = new ContentDialog
            {
                Title = "Требуется Blackmagic RAW",
                Content = "Для воспроизведения файлов Blackmagic RAW (.braw) необходимо установить бесплатный Blackmagic RAW Player / SDK с официального сайта Blackmagic Design.\n\nПосле установки просто откройте файл снова — ProPlayer подхватит его автоматически.",
                PrimaryButtonText = "Скачать с сайта Blackmagic",
                CloseButtonText = "Закрыть",
                DefaultButton = ContentDialogButton.Primary,
                RequestedTheme = ElementTheme.Dark,
                XamlRoot = Root.XamlRoot,
            };
            ApplyMonochromeResources(dialog.Resources);

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(BrawSupport.OfficialDownloadUrl) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    ShowError(Loc.T("toast.link_open_error", ex.Message));
                }
            }
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private async Task OpenBrawAsync(string path)
    {
        CancelMediaOpen();
        CancelPhotoLoad();
        CancelFilmstripLoad();
        CancelWhisperTranscription();

        var cts = new CancellationTokenSource();
        _openCts = cts;
        var ct = cts.Token;

        BeginOpeningIndicator(Loc.T("toast.opening"));

        try
        {
            var opened = await Task.Run(() =>
            {
                var bp = BrawPlayer.Open(path, out string? err);
                if (bp is null)
                    throw new InvalidOperationException(err ?? "Не удалось открыть файл Blackmagic RAW (.braw).");
                long sz = 0;
                try { sz = new System.IO.FileInfo(path).Length; } catch { }
                var mk = MarkerStore.Load(path);
                return (Player: bp, Size: sz, Markers: mk);
            });

            if (_closing || !ReferenceEquals(_openCts, cts) || ct.IsCancellationRequested)
            {
                opened.Player.Dispose();
                return;
            }

            ImageLoader.ClearCache();
            DisposeWaveformBuilder();
            WaveformView.Reset();
            VideoWaveformView.Reset();
            VideoWaveformBox.Visibility = Visibility.Collapsed;

            _player?.Dispose();
            _player = null;
            _brawPlayer?.Dispose();
            var bp = opened.Player;
            _brawPlayer = bp;
            bp.LoopEnabled = _loopEnabled;

            _currentSourceProfile = MediaSourceProbe.Inspect(path);
            _currentSize = opened.Size;
            _markers = opened.Markers;
            _markersPath = path;
            _sidecarSubtitles = new List<SubtitleEvent>();
            _editableSubtitles = new List<SubtitleEvent>();
            _useSidecarSubtitles = false;
            _subtitleOverlayVisible = false;
            _sidecarLabel = "SRT";
            _editingSubtitleIndex = -1;
            _activeSubtitleIndex = -1;
            _renderedSubtitleCards.Clear();
            _subtitleSearchQuery = "";
            SubtitleSearchInput.Text = "";
            UpdateWhisperButtonLabel();

            _playbackBufferingPending = false;
            EndOpeningIndicator();

            _isPhoto = false;
            _photoBgra = null;
            _photoList = new();
            _photoIndex = -1;
            _editingMarkerId = null;

            PhotoFilmstrip.Visibility = Visibility.Collapsed;
            PhotoFilmstrip.Children.Clear();
            ControlsLeftCol.Width = new GridLength(1, GridUnitType.Star);
            ControlsCenterCol.Width = GridLength.Auto;
            ControlsRightCol.Width = new GridLength(1, GridUnitType.Star);
            ControlsCenterGrid.HorizontalAlignment = HorizontalAlignment.Center;
            if (_barStyle == PlayerBarStyle.Floating)
                PlayerBar.MaxWidth = 860;

            PhotoTransportPanel.Visibility = Visibility.Collapsed;
            VideoTransportPanel.Visibility = Visibility.Visible;
            TimelineRow.Visibility = Visibility.Visible;
            PlayerBarContent.RowSpacing = 8;
            VolumePanel.Visibility = Visibility.Visible;
            AudioTracksButton.Visibility = Visibility.Collapsed;
            SubtitlesButton.Visibility = Visibility.Collapsed;

            SetPlaybackRate(1f, withHud: false);

            _next = null;
            _shown = null;
            _uploaded = null;
            _lastSeekGen = bp.SeekGeneration;

            var info = bp.Info;
            if (_pendingInitialActivate)
            {
                ApplyWindowSize((double)info.DisplayWidth / Math.Max(1, info.DisplayHeight));
                CompleteInitialActivate();
                if (!Root.IsLoaded) await _rootLoadedTcs.Task;
                if (ct.IsCancellationRequested || _closing) return;
            }

            EnsureRenderer();
            _renderer?.SetVideoInfo(info);
            _renderer?.SetCheckerboard(_checkerboard);
            if (_settings.AutoApplyLut)
            {
                string? autoId = LutEngine.DetectAutoLutId(path, info, isRawPhoto: false);
                SetActiveLut(autoId is not null ? LutEngine.GetBuiltIn(autoId) : null, isAuto: autoId is not null, notify: autoId is not null);
            }
            else
            {
                SetActiveLut(null, false);
            }

            _zoomAnimating = false;
            _targetZoom = 1f;
            _targetPanX = 0f;
            _targetPanY = 0f;
            _renderer?.ResetViewTransform();
            UpdateZoomBadge();

            _currentPath = path;
            _mediaOpen = true;
            UpdateDrawerEdgeHandleVisibility();
            EmptyState.Visibility = Visibility.Collapsed;
            AudioPlaceholder.Visibility = Visibility.Collapsed;
            VideoPanel.Visibility = Visibility.Visible;
            SubtitleBox.Visibility = Visibility.Collapsed;
            UpdateAlphaGlassBackdrop();

            double durSec = bp.DurationUs > 0 ? bp.DurationUs / 1_000_000.0 : 0;
            Timeline.DurationSeconds = durSec;
            Timeline.PositionSeconds = 0;
            Timeline.BufferedSeconds = durSec;
            Timeline.IsInteractive = durSec > 0;

            _pendingThumbPath = null;
            _pendingThumbW = 0;
            _pendingThumbH = 0;
            _pendingThumbRequestUs = -1;
            _thumbDebounceTimer.Stop();
            DisposeThumbnailer();
            _thumbCache.Clear();
            ThumbImage.Source = null;
            _thumbWantedUs = -1;
            HideThumbPreview();

            ApplyWindowSize((double)info.DisplayWidth / Math.Max(1, info.DisplayHeight));
            SyncTimelineMarkers();
            RestoreSavedProjectorsIfNeeded();
            ApplyBottomBarButtonVisibility();
            UpdateTrackIndicators();

            DiagnosticsLog.Info(
                "BRAW",
                $"Opened {System.IO.Path.GetFileName(path)} | {info.Width}x{info.Height} fps={info.Fps:0.##} frames={info.FrameCount} cam={info.CameraType}");

            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            TitleText.Text = name;
            UpdateTitleMarquee();
            Title = $"{name} — ProPlayer";
            TitleChevron.Visibility = Visibility.Visible;

            UpdateTimeUi(0);

            bp.Play();
            SetPlayButtonState(bp.IsPlaying);
            _smtc?.SetMedia(name, info.ShortLabel, isAudioOnly: false);
            _smtc?.SetPlaybackState(bp.IsPlaying, hasMedia: true);
            _taskbar?.SetPlaybackState(hasMedia: true, isPlaying: bp.IsPlaying);

            RecentStore.Add(path);
            RefreshDrawerIfOpen();
            UpdateResponsiveBarControls();

            if (_pendingInitialActivate && _shown is null && bp.TryTakeFrame(out var firstBrawFrame))
            {
                _shown = firstBrawFrame;
                _renderer?.Upload(firstBrawFrame);
                _uploaded = firstBrawFrame;
            }
            CompleteInitialActivate();

            ShowChrome();
            ScheduleHide();
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_openCts, cts))
            {
                EndOpeningIndicator();
                CompleteInitialActivate();
                if (!_closing)
                    ShowError(ex.Message);
            }
        }
    }

    private async Task OpenMediaAsync(string path)
    {
        CancelMediaOpen();
        CancelPhotoLoad();
        CancelFilmstripLoad();
        CancelWhisperTranscription();

        var cts = new CancellationTokenSource();
        _openCts = cts;
        var ct = cts.Token;

        var profile = MediaSourceProbe.Inspect(path);
        BeginOpeningIndicator(profile.Kind == MediaSourceKind.Network
            ? Loc.T("toast.opening_network")
            : Loc.T("toast.opening"));

        try
        {
            bool hardwareDecode = _hardwareDecode;
            float initialVol = _muted ? 0f : _volume;
            float initialLoudness = _settings.LoudnessNormStrength;
            string? audioDeviceId = string.IsNullOrWhiteSpace(_settings.AudioOutputDeviceId)
                ? null
                : _settings.AudioOutputDeviceId;
            var opened = await Task.Run(() =>
            {
                var p = new VideoPlayer();
                try
                {
                    p.SetVolume(initialVol);
                    p.SetLoudnessNormalization(initialLoudness);
                    // Initialize WASAPI on a clean MTA thread right inside the background open
                    // so the UI STA thread never blocks on audio device init and window resize never stutters audio.
                    p.Open(path, hardwareDecode, profile.IsSlow, deferAudioInit: false, audioDeviceId: audioDeviceId);
                    long sz = 0;
                    try { sz = new System.IO.FileInfo(path).Length; } catch { }
                    var mk = MarkerStore.Load(path);
                    var sidecarSubs = SubtitleStore.LoadSrt(SubtitleStore.GetSidecarPath(path));
                    byte[]? coverBytes = !p.Info.HasVideo ? FfShim.ReadAttachedPic(path) : null;
                    return (Player: p, Size: sz, Markers: mk, SidecarSubtitles: sidecarSubs, CoverBytes: coverBytes);
                }
                catch
                {
                    p.Dispose();
                    throw;
                }
            });

            if (_closing || !ReferenceEquals(_openCts, cts) || ct.IsCancellationRequested)
            {
                opened.Player.Dispose();
                return;
            }

            ImageLoader.ClearCache();
            DisposeWaveformBuilder();
            WaveformView.Reset();
            VideoWaveformView.Reset();
            VideoWaveformBox.Visibility = Visibility.Collapsed;

            DisposePlayerAsync(_brawPlayer);
            _brawPlayer = null;
            DisposePlayerAsync(_player);
            var player = opened.Player;
            _player = player;
            player.LoopEnabled = _loopEnabled;
            player.SetVolume(_muted ? 0f : _volume);
            player.SetLoudnessNormalization(_settings.LoudnessNormStrength);
            player.InitializeAudioAndStart(); // no-op when already started on MTA thread
            bool hasAudioCover = opened.CoverBytes is { Length: >= 16 };
            int audioTargetH = hasAudioCover ? 560 : 390;
            _currentSourceProfile = profile;
            _currentSize = opened.Size;
            _markers = opened.Markers;
            _markersPath = path;
            _sidecarSubtitles = opened.SidecarSubtitles;
            _sidecarLabel = "SRT";
            _editingSubtitleIndex = -1;
            _activeSubtitleIndex = -1;
            _renderedSubtitleCards.Clear();
            _useSidecarSubtitles = _sidecarSubtitles.Count > 0;
            _subtitleOverlayVisible = _sidecarSubtitles.Count > 0;
            _editableSubtitles = _useSidecarSubtitles ? new List<SubtitleEvent>(_sidecarSubtitles) : new List<SubtitleEvent>();
            _subtitleSearchQuery = "";
            SubtitleSearchInput.Text = "";
            UpdateWhisperButtonLabel();

            _playbackBufferingPending = false;
            EndOpeningIndicator();

            _isPhoto = false;
            _photoBgra = null;
            _photoList = new();
            _photoIndex = -1;
            _editingMarkerId = null;

            PhotoFilmstrip.Visibility = Visibility.Collapsed;
            PhotoFilmstrip.Children.Clear();
            ControlsLeftCol.Width = new GridLength(1, GridUnitType.Star);
            ControlsCenterCol.Width = GridLength.Auto;
            ControlsRightCol.Width = new GridLength(1, GridUnitType.Star);
            ControlsCenterGrid.HorizontalAlignment = HorizontalAlignment.Center;
            if (_barStyle == PlayerBarStyle.Floating)
                PlayerBar.MaxWidth = 860;

            PhotoTransportPanel.Visibility = Visibility.Collapsed;
            VideoTransportPanel.Visibility = Visibility.Visible;
            TimelineRow.Visibility = Visibility.Visible;
            PlayerBarContent.RowSpacing = 8;
            VolumePanel.Visibility = Visibility.Visible;
            AudioTracksButton.Visibility = Visibility.Collapsed;
            SubtitlesButton.Visibility = Visibility.Collapsed;

            SetPlaybackRate(1f, withHud: false);

            _next = null;
            _shown = null;
            _uploaded = null;
            _lastSeekGen = player.SeekGeneration;

            var info = player.Info;
            bool windowSized = false;
            if (_pendingInitialActivate)
            {
                if (info.HasVideo)
                    ApplyWindowSize((double)info.DisplayWidth / Math.Max(1, info.DisplayHeight));
                else
                    ApplyAudioWindowBounds(780, audioTargetH);
                windowSized = true;
                CompleteInitialActivate();
                if (info.HasVideo && !Root.IsLoaded) await _rootLoadedTcs.Task;
                if (ct.IsCancellationRequested || _closing) return;
            }

            if (info.HasVideo)
            {
                EnsureRenderer();
                _renderer?.SetVideoInfo(info);
                _renderer?.SetCheckerboard(_checkerboard);
            }
            if (info.HasVideo && _settings.AutoApplyLut)
            {
                string? autoId = LutEngine.DetectAutoLutId(path, info, isRawPhoto: false);
                if (_renderer?.IsHdrDisplay == true && autoId is "pq709" or "hlg709")
                    autoId = null;
                SetActiveLut(autoId is not null ? LutEngine.GetBuiltIn(autoId) : null, isAuto: autoId is not null, notify: autoId is not null);
            }
            else
            {
                SetActiveLut(null, false);
            }
            _zoomAnimating = false;
            _targetZoom = 1f;
            _targetPanX = 0f;
            _targetPanY = 0f;
            _renderer?.ResetViewTransform();
            UpdateZoomBadge();

            _currentPath = path;

            _mediaOpen = true;
            UpdateDrawerEdgeHandleVisibility();
            EmptyState.Visibility = Visibility.Collapsed;
            SubtitleBox.Visibility = Visibility.Collapsed;
            UpdateAlphaGlassBackdrop();

            double durSec = player.DurationUs > 0 ? player.DurationUs / 1_000_000.0 : 0;
            Timeline.DurationSeconds = durSec;
            Timeline.PositionSeconds = 0;
            Timeline.BufferedSeconds = 0;
            Timeline.IsInteractive = durSec > 0;

            _pendingThumbPath = null;
            _pendingThumbW = 0;
            _pendingThumbH = 0;
            _pendingThumbRequestUs = -1;
            _thumbDebounceTimer.Stop();
            HideThumbPreview();

            if (info.HasVideo)
            {
                AudioPlaceholder.Visibility = Visibility.Collapsed;
                VideoPanel.Visibility = Visibility.Visible;
                // Always initialize Thumbnailer lazily on first Timeline hover so startup never opens a second FFmpeg instance.
                DisposeThumbnailer();
                _thumbCache.Clear();
                ThumbImage.Source = null;
                _thumbWantedUs = -1;
                _pendingThumbPath = path;
                _pendingThumbW = info.Width;
                _pendingThumbH = info.Height;
                if (!windowSized)
                    ApplyWindowSize((double)info.DisplayWidth / Math.Max(1, info.DisplayHeight));
                SyncTimelineMarkers();
                RestoreSavedProjectorsIfNeeded();
                if (_videoWaveformEnabled && info.AudioStreams > 0)
                {
                    VideoWaveformBox.Visibility = Visibility.Visible;
                    StartWaveformBuilderDeferred(path, durSec, profile.IsSlow, cts.Token);
                    UpdateSubtitleShift(animate: false);
                }
                else
                {
                    VideoWaveformBox.Visibility = Visibility.Collapsed;
                    UpdateSubtitleShift(animate: false);
                }
            }
            else
            {
                VideoPanel.Visibility = Visibility.Collapsed;
                AudioPlaceholder.Visibility = Visibility.Visible;
                VideoWaveformBox.Visibility = Visibility.Collapsed;
                WaveformView.Visibility = _settings.ShowAudioWaveform ? Visibility.Visible : Visibility.Collapsed;
                ResetAudioCoverArt();
                DisposeThumbnailer();
                _thumbCache.Clear();
                ThumbImage.Source = null;
                _thumbWantedUs = -1;
                if (!windowSized)
                    ApplyAudioWindowBounds(780, audioTargetH);
                if (hasAudioCover)
                    _ = LoadAudioCoverArtAsync(path, opened.CoverBytes, cts.Token);
                SyncTimelineMarkers();
                SubtitlesButton.Visibility = Visibility.Collapsed;

                // Start playback first; build waveform 220 ms later and animate it out from the center playhead.
                StartWaveformBuilderDeferred(path, durSec, profile.IsSlow, cts.Token);
            }

            ApplyBottomBarButtonVisibility();
            UpdateTrackIndicators();

            DiagnosticsLog.Info(
                "Media",
                $"Opened {System.IO.Path.GetFileName(path)} | fmt={info.Format} codec={(info.HasVideo ? info.Codec : info.AudioCodec)} {info.Width}x{info.Height} fps={info.Fps:0.##} hasVideo={info.HasVideo} alpha={info.HasAlpha} hdr={info.IsHdr} hw={info.HardwareDecode} slow={profile.IsSlow}");

            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            TitleText.Text = name;
            UpdateTitleMarquee();
            Title = $"{name} — ProPlayer";
            TitleChevron.Visibility = Visibility.Visible;

            UpdateTimeUi(0);

            player.SetVolume(_muted ? 0f : _volume);
            player.Play();
            SetPlayButtonState(player.IsPlaying);

            _smtc?.SetMedia(name, info.ShortLabel, isAudioOnly: !info.HasVideo);
            _smtc?.SetPlaybackState(player.IsPlaying, hasMedia: true);
            _taskbar?.SetPlaybackState(hasMedia: true, isPlaying: player.IsPlaying);
            if (info.HasVideo && !profile.IsSlow)
            {
                string smtcPath = path;
                string smtcName = name;
                string smtcSubtitle = info.ShortLabel;
                _ = Task.Run(() =>
                {
                    var thumb = Thumbnailer.GrabPixels(smtcPath, 160, 160);
                    if (thumb is not { } t) return;
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (!_closing && !_isPhoto && string.Equals(_currentPath, smtcPath, StringComparison.OrdinalIgnoreCase))
                            _smtc?.SetMedia(smtcName, smtcSubtitle, isAudioOnly: false, t.Pixels, t.Width, t.Height);
                    });
                });
            }

            RecentStore.Add(path);
            RefreshDrawerIfOpen();
            UpdateResponsiveBarControls();

            if (_pendingInitialActivate && info.HasVideo && _shown is null && player.TryTakeFrame(out var firstFrame))
            {
                _shown = firstFrame;
                _renderer?.Upload(firstFrame);
                _uploaded = firstFrame;
            }
            CompleteInitialActivate();

            ShowChrome();
            ScheduleHide();
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_openCts, cts))
            {
                EndOpeningIndicator();
                CompleteInitialActivate();
                if (!_closing)
                    ShowError(ex.Message);
            }
        }
    }

    private void CancelMediaOpen()
    {
        var cts = _openCts;
        _openCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CancelPhotoLoad()
    {
        var cts = _photoLoadCts;
        _photoLoadCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CancelFilmstripLoad()
    {
        var cts = _filmstripCts;
        _filmstripCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void OnTitleMarqueeHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width > 0 && e.NewSize.Height > 0)
            TitleMarqueeHost.Clip = new RectangleGeometry { Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
    }

    private void UpdateTitleMarquee()
    {
        TitleText.Measure(new Size(double.PositiveInfinity, 30));
        double textW = TitleText.DesiredSize.Width;
        double rootW = Root.ActualWidth > 0 ? Root.ActualWidth : 960;
        double sideMargin = rootW < 440 ? 138 : 148;
        TitleHostPanel.Margin = new Thickness(sideMargin, 0, sideMargin, 0);
        double availW = Math.Clamp(rootW - sideMargin * 2 - 58, 64, 360);
        TitleMarqueeHost.MaxWidth = availW;

        if (textW <= 0)
        {
            _marqueeActive = false;
            TitleMarqueeHost.Width = double.NaN;
            TitleTextClone.Visibility = Visibility.Collapsed;
            Canvas.SetLeft(TitleText, 0);
            return;
        }

        if (textW <= availW + 1)
        {
            _marqueeActive = false;
            _marqueeOffset = 0;
            _marqueePauseTimer = 0;
            _marqueeCycleWidth = 0;
            TitleMarqueeHost.Width = Math.Ceiling(textW);
            TitleTextClone.Visibility = Visibility.Collapsed;
            Canvas.SetLeft(TitleText, 0);
        }
        else
        {
            _marqueeActive = true;
            TitleMarqueeHost.Width = availW;
            _marqueeCycleWidth = textW + MarqueeGap;
            TitleTextClone.Text = TitleText.Text;
            TitleTextClone.Visibility = Visibility.Visible;
            _marqueeOffset = 0;
            _marqueePauseTimer = MarqueePauseSec;
            Canvas.SetLeft(TitleText, 0);
            Canvas.SetLeft(TitleTextClone, _marqueeCycleWidth);
        }

        double clipW = TitleMarqueeHost.Width > 0 && !double.IsNaN(TitleMarqueeHost.Width) ? TitleMarqueeHost.Width : availW;
        TitleMarqueeHost.Clip = new RectangleGeometry { Rect = new Rect(0, 0, clipW, 20) };
    }

    private void UpdatePhotoFilmstrip()
    {
        CancelFilmstripLoad();
        PhotoFilmstrip.Children.Clear();

        int count = _photoList.Count;
        if (!_isPhoto || count <= 1)
        {
            PhotoFilmstrip.Visibility = Visibility.Collapsed;
            PlayerBarContent.RowSpacing = 0;
            return;
        }

        PhotoFilmstrip.Visibility = Visibility.Visible;
        PlayerBarContent.RowSpacing = 8;

        var indices = new List<int>(Math.Min(7, count));
        if (count <= 7)
        {
            for (int i = 0; i < count; i++)
                indices.Add(i);
        }
        else
        {
            for (int offset = -3; offset <= 3; offset++)
                indices.Add(((_photoIndex + offset) % count + count) % count);
        }

        var currentBorderBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xF5, 0xF7, 0xFA));
        var neighborBorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        var thumbBgBrush = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));

        var pending = new List<(string Path, Image Img)>();
        foreach (int idx in indices)
        {
            string p = _photoList[idx];
            bool isCurrent = idx == _photoIndex;

            var img = new Image { Stretch = Stretch.UniformToFill };
            var cached = ImageLoader.TryGetCachedThumbnail(p);
            if (cached is not null)
                img.Source = Thumbnailer.ToBitmap(cached.Bgra, cached.Width, cached.Height);
            else
                pending.Add((p, img));

            var border = new Border
            {
                Width = isCurrent ? 64 : 54,
                Height = isCurrent ? 44 : 38,
                CornerRadius = new CornerRadius(isCurrent ? 7 : 6),
                BorderBrush = isCurrent ? currentBorderBrush : neighborBorderBrush,
                BorderThickness = new Thickness(isCurrent ? 2 : 1),
                Background = thumbBgBrush,
                Opacity = isCurrent ? 1.0 : 0.72,
                VerticalAlignment = VerticalAlignment.Center,
                Child = img,
            };

            var btn = new Button
            {
                Padding = new Thickness(0),
                MinWidth = 0,
                MinHeight = 0,
                Background = TransparentBrush,
                BorderThickness = new Thickness(0),
                UseSystemFocusVisuals = false,
                VerticalAlignment = VerticalAlignment.Center,
                Content = border,
            };
            ToolTipService.SetToolTip(btn, System.IO.Path.GetFileNameWithoutExtension(p));
            int capturedIdx = idx;
            btn.Click += (_, _) =>
            {
                if (capturedIdx == _photoIndex || capturedIdx < 0 || capturedIdx >= _photoList.Count) return;
                _photoFilmstripSlideDir = capturedIdx > _photoIndex ? 1 : -1;
                _photoIndex = capturedIdx;
                _ = OpenPhotoAsync(_photoList[capturedIdx], addToRecent: false, resizeWindow: false);
            };

            PhotoFilmstrip.Children.Add(btn);

            if (isCurrent && _photoFilmstripSlideDir != 0)
            {
                var cardVis = ElementCompositionPreview.GetElementVisual(border);
                var comp = cardVis.Compositor;
                cardVis.CenterPoint = new Vector3(32f, 22f, 0f);
                var ease = comp.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));

                var scaleAnim = comp.CreateVector3KeyFrameAnimation();
                scaleAnim.InsertKeyFrame(0f, new Vector3(0.86f, 0.86f, 1f));
                scaleAnim.InsertKeyFrame(1f, new Vector3(1f, 1f, 1f), ease);
                scaleAnim.Duration = TimeSpan.FromMilliseconds(210);
                cardVis.StartAnimation("Scale", scaleAnim);

                var opAnim = comp.CreateScalarKeyFrameAnimation();
                opAnim.InsertKeyFrame(0f, 0.62f);
                opAnim.InsertKeyFrame(1f, 1f, ease);
                opAnim.Duration = TimeSpan.FromMilliseconds(210);
                cardVis.StartAnimation("Opacity", opAnim);
            }
        }

        if (_photoFilmstripSlideDir != 0)
        {
            int dir = _photoFilmstripSlideDir;
            _photoFilmstripSlideDir = 0;
            ElementCompositionPreview.SetIsTranslationEnabled(PhotoFilmstrip, true);
            var stripVis = ElementCompositionPreview.GetElementVisual(PhotoFilmstrip);
            var comp = stripVis.Compositor;
            var ease = comp.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));
            var slideAnim = comp.CreateScalarKeyFrameAnimation();
            slideAnim.InsertKeyFrame(0f, dir * 36f);
            slideAnim.InsertKeyFrame(1f, 0f, ease);
            slideAnim.Duration = TimeSpan.FromMilliseconds(210);
            stripVis.StartAnimation("Translation.X", slideAnim);
        }

        if (pending.Count > 0)
        {
            var cts = new CancellationTokenSource();
            _filmstripCts = cts;
            _ = LoadFilmstripThumbnailsAsync(pending, cts, cts.Token);
        }
    }

    private async Task LoadFilmstripThumbnailsAsync(
        List<(string Path, Image Img)> pending,
        CancellationTokenSource cts,
        CancellationToken ct)
    {
        try
        {
            foreach (var (path, img) in pending)
            {
                if (ct.IsCancellationRequested || !ReferenceEquals(_filmstripCts, cts))
                    return;

                ImageLoader.LoadedImage? thumb = null;
                try
                {
                    thumb = await ImageLoader.LoadThumbnailAsync(path, 128, ct, slowSource: _currentSourceProfile.IsSlow);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch
                {
                    continue;
                }

                if (ct.IsCancellationRequested || !ReferenceEquals(_filmstripCts, cts))
                    return;

                if (thumb is not null)
                    img.Source = Thumbnailer.ToBitmap(thumb.Bgra, thumb.Width, thumb.Height);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task OpenPhotoAsync(string path, bool addToRecent = true, bool resizeWindow = true)
    {
        CancelMediaOpen();
        CancelPhotoLoad();
        CancelWhisperTranscription();
        var cts = new CancellationTokenSource();
        _photoLoadCts = cts;
        var ct = cts.Token;
        bool openingShown = false;

        try
        {
            var profile = MediaSourceProbe.Inspect(path);
            _currentSourceProfile = profile;
            _playbackBufferingPending = false;

            _brawPlayer?.Dispose();
            _brawPlayer = null;
            _player?.Dispose();
            _player = null;
            _next = _shown = _uploaded = null;
            _editingMarkerId = null;
            _sidecarSubtitles = new List<SubtitleEvent>();
            _editableSubtitles = new List<SubtitleEvent>();
            _useSidecarSubtitles = false;
            _subtitleOverlayVisible = false;
            _sidecarLabel = "SRT";
            _editingSubtitleIndex = -1;
            _activeSubtitleIndex = -1;
            _renderedSubtitleCards.Clear();
            _subtitleSearchQuery = "";
            SubtitleSearchInput.Text = "";
            UpdateWhisperButtonLabel();
            DisposeWaveformBuilder();
            WaveformView.Reset();
            VideoWaveformView.Reset();
            VideoWaveformBox.Visibility = Visibility.Collapsed;
            _pendingThumbPath = null;
            _pendingThumbW = 0;
            _pendingThumbH = 0;
            _pendingThumbRequestUs = -1;
            _thumbDebounceTimer.Stop();
            DisposeThumbnailer();
            HideThumbPreview();

            _isPhoto = true;
            _currentPath = path;
            if (profile.IsSlow)
            {
                _currentSize = 0;
            }
            else
            {
                try { _currentSize = new System.IO.FileInfo(path).Length; } catch { _currentSize = 0; }
            }

            bool needsSiblingList = _photoList.Count == 0 || _photoIndex < 0 ||
                                    !_photoList.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            if (needsSiblingList)
            {
                if (profile.IsSlow)
                {
                    _photoList = new List<string> { path };
                    _photoIndex = 0;
                }
                else
                {
                    _photoList = ImageLoader.ListSiblingImages(path);
                    _photoIndex = _photoList.FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
                    if (_photoIndex < 0) { _photoList = new List<string> { path }; _photoIndex = 0; }
                }
            }

            ImageLoader.LoadedImage? img = ImageLoader.TryGetCached(path);
            if (img is null)
            {
                if (profile.IsSlow)
                {
                    openingShown = true;
                    BeginOpeningIndicator(Loc.T("toast.loading_photo"));
                }
                else
                {
                    EndOpeningIndicator();
                }

                try
                {
                    img = await ImageLoader.LoadCachedAsync(path, ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                if (_closing || !ReferenceEquals(_photoLoadCts, cts) || ct.IsCancellationRequested)
                    return;
            }

            if (openingShown)
            {
                openingShown = false;
                EndOpeningIndicator();
            }
            else
            {
                EndOpeningIndicator();
            }

            if (img is null)
            {
                CompleteInitialActivate();
                ShowError(Loc.T("toast.open_image_error", System.IO.Path.GetFileName(path)));
                return;
            }

            _photoBgra = img.Bgra;
            _photoW = img.Width;
            _photoH = img.Height;

            if (_pendingInitialActivate)
            {
                if (resizeWindow)
                    ApplyPhotoWindowBounds((double)img.Width / Math.Max(1, img.Height));
                CompleteInitialActivate();
                if (!Root.IsLoaded) await _rootLoadedTcs.Task;
                if (ct.IsCancellationRequested || _closing) return;
            }

            EnsureRenderer();
            _renderer?.SetVideoInfo(new MediaInfo { Width = img.Width, Height = img.Height, Fps = 0 });
            _renderer?.SetCheckerboard(_checkerboard);
            if (_settings.AutoApplyLut)
            {
                string? autoId = LutEngine.DetectAutoLutId(path, null, isRawPhoto: ImageLoader.IsRawImage(path));
                SetActiveLut(autoId is not null ? LutEngine.GetBuiltIn(autoId) : null, isAuto: autoId is not null, notify: autoId is not null);
            }
            else
            {
                SetActiveLut(null, false);
            }
            _zoomAnimating = false;
            _targetZoom = 1f;
            _targetPanX = 0f;
            _targetPanY = 0f;
            _renderer?.ResetViewTransform();

            _mediaOpen = true;
            UpdateDrawerEdgeHandleVisibility();
            EmptyState.Visibility = Visibility.Collapsed;
            AudioPlaceholder.Visibility = Visibility.Collapsed;
            VideoPanel.Visibility = Visibility.Visible;
            SubtitleBox.Visibility = Visibility.Collapsed;
            UpdateAlphaGlassBackdrop();

            UploadPhoto();
            if (resizeWindow)
                ApplyPhotoWindowBounds((double)img.Width / Math.Max(1, img.Height));
            RestoreSavedProjectorsIfNeeded();

            UpdateZoomBadge();
            if (!profile.IsSlow || !needsSiblingList)
                ImageLoader.PrefetchNeighbors(_photoList, _photoIndex, profile.PhotoPrefetchRadius, slowSource: profile.IsSlow);

            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            TitleText.Text = name;
            UpdateTitleMarquee();
            Title = $"{name} — ProPlayer";
            TitleChevron.Visibility = Visibility.Visible;

            if (!_isPhotoWindow)
            {
                _smtc?.SetMedia(name, $"{_photoW}×{_photoH}", isAudioOnly: false);
                _smtc?.SetPlaybackState(false, hasMedia: false);
            }
            _taskbar?.SetPlaybackState(hasMedia: false, isPlaying: false);

            VideoTransportPanel.Visibility = Visibility.Collapsed;
            PhotoTransportPanel.Visibility = Visibility.Visible;
            TimelineRow.Visibility = Visibility.Collapsed;
            VolumePanel.Visibility = Visibility.Collapsed;
            AudioTracksButton.Visibility = Visibility.Collapsed;
            SubtitlesButton.Visibility = Visibility.Collapsed;
            ApplyBottomBarButtonVisibility();

            DiagnosticsLog.Info(
                "Photo",
                $"Opened {System.IO.Path.GetFileName(path)} | {img.Width}x{img.Height} raw={ImageLoader.IsRawImage(path)} slow={profile.IsSlow}");

            ControlsLeftCol.Width = new GridLength(1, GridUnitType.Star);
            ControlsCenterCol.Width = GridLength.Auto;
            ControlsRightCol.Width = new GridLength(1, GridUnitType.Star);
            ControlsCenterGrid.HorizontalAlignment = HorizontalAlignment.Center;
            if (_barStyle == PlayerBarStyle.Floating)
                PlayerBar.MaxWidth = 560;

            bool multi = _photoList.Count > 1;
            int totalPhotos = Math.Max(1, _photoList.Count);
            PrevButton.Visibility = Visibility.Visible;
            NextButton.Visibility = Visibility.Visible;
            PhotoCounter.Visibility = Visibility.Visible;
            PrevButton.IsEnabled = multi;
            NextButton.IsEnabled = multi;
            PrevButton.Opacity = multi ? 1.0 : 0.35;
            NextButton.Opacity = multi ? 1.0 : 0.35;
            PhotoCounter.Opacity = multi ? 1.0 : 0.48;
            PhotoCounter.Text = $"{_photoIndex + 1} / {totalPhotos}";

            UpdatePhotoFilmstrip();

            Timeline.DurationSeconds = 0;
            Timeline.PositionSeconds = 0;
            Timeline.BufferedSeconds = 0;
            Timeline.IsInteractive = false;
            Timeline.ClearMarkers();
            CurrentTime.Text = "";
            TotalTime.Text = "";
            _markers = new MarkerFile();
            _markersPath = null;

            if (addToRecent) RecentStore.Add(path);
            RefreshDrawerIfOpen();
            UpdateResponsiveBarControls();
            CompleteInitialActivate();

            if (resizeWindow)
            {
                ShowChrome();
            }
            else if (_chromeVisible)
            {
                ScheduleHide();
            }

            if (profile.IsSlow)
            {
                if (needsSiblingList)
                {
                    var (siblings, sz) = await Task.Run(() =>
                    {
                        long len = 0;
                        try { len = new System.IO.FileInfo(path).Length; } catch { }
                        return (ImageLoader.ListSiblingImages(path), len);
                    });

                    if (_closing || !ReferenceEquals(_photoLoadCts, cts) || ct.IsCancellationRequested)
                        return;

                    _currentSize = sz;
                    if (siblings.Count > 0)
                    {
                        int idx = siblings.FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
                        if (idx < 0)
                        {
                            siblings.Insert(0, path);
                            idx = 0;
                        }
                        _photoList = siblings;
                        _photoIndex = idx;
                        bool multiNow = _photoList.Count > 1;
                        int totalNow = Math.Max(1, _photoList.Count);
                        PrevButton.Visibility = Visibility.Visible;
                        NextButton.Visibility = Visibility.Visible;
                        PhotoCounter.Visibility = Visibility.Visible;
                        PrevButton.IsEnabled = multiNow;
                        NextButton.IsEnabled = multiNow;
                        PrevButton.Opacity = multiNow ? 1.0 : 0.35;
                        NextButton.Opacity = multiNow ? 1.0 : 0.35;
                        PhotoCounter.Opacity = multiNow ? 1.0 : 0.48;
                        PhotoCounter.Text = $"{_photoIndex + 1} / {totalNow}";
                        UpdatePhotoFilmstrip();
                        ImageLoader.PrefetchNeighbors(_photoList, _photoIndex, profile.PhotoPrefetchRadius, slowSource: true);
                    }
                    RefreshDrawerIfOpen();
                }
                else
                {
                    long sz = await Task.Run(() =>
                    {
                        try { return new System.IO.FileInfo(path).Length; } catch { return 0L; }
                    });
                    if (_closing || !ReferenceEquals(_photoLoadCts, cts) || ct.IsCancellationRequested)
                        return;
                    _currentSize = sz;
                    RefreshDrawerIfOpen();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_photoLoadCts, cts))
            {
                CompleteInitialActivate();
                if (!_closing)
                    ShowError(ex.Message);
            }
        }
        finally
        {
            if (openingShown && ReferenceEquals(_photoLoadCts, cts))
                EndOpeningIndicator();
        }
    }

    private void UploadPhoto()
    {
        if (_renderer is null || _photoBgra is null) return;
        var frame = new VideoFrame
        {
            Width = _photoW,
            Height = _photoH,
            Layout = 4,
            Depth = 8,
            HasAlpha = true,
            Planes = new[] { _photoBgra },
            RowPitch = new[] { _photoW * 4 },
            PlaneWidth = new[] { _photoW },
            PlaneHeight = new[] { _photoH },
            ColorSpace = 1,
            ColorRange = 2,
        };
        _renderer.Upload(frame);
    }

    private void OnPrevPhotoClick(object sender, RoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        StepPhoto(-1);
    }

    private void OnNextPhotoClick(object sender, RoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        StepPhoto(1);
    }

    private void StepPhoto(int delta)
    {
        if (!_isPhoto || _photoList.Count < 2) return;
        _photoFilmstripSlideDir = delta >= 0 ? 1 : -1;
        _photoIndex = (_photoIndex + delta + _photoList.Count) % _photoList.Count;
        _ = OpenPhotoAsync(_photoList[_photoIndex], addToRecent: false, resizeWindow: false);
    }

    // ====================== badges ======================

    private static string FormatAudioCodecBadge(string? codec)
    {
        var c = (codec ?? "").Trim().ToUpperInvariant();
        return c switch
        {
            "OPUS" => "Opus",
            "VORBIS" => "Vorbis",
            "AC3" => "AC-3",
            "EAC3" => "E-AC-3",
            "PCM_S16LE" or "PCM_S24LE" or "PCM_S32LE" or "PCM_F32LE" or "PCM_S16BE" or "PCM_S24BE" => "PCM",
            _ => c,
        };
    }

    // ====================== zoom & pan ======================

    private void UpdateZoomBadge(float? zoomOverride = null)
    {
        float z = zoomOverride ?? _renderer?.Zoom ?? 1f;
        bool panned = _renderer is not null && (MathF.Abs(_renderer.PanX) > 2f || MathF.Abs(_renderer.PanY) > 2f);
        if ((MathF.Abs(z - 1f) > 0.01f || panned) && _mediaOpen && VideoPanel.Visibility == Visibility.Visible)
        {
            ZoomBadgeText.Text = $"{Math.Round(z * 100f)}%";
            ZoomBadgeButton.Visibility = Visibility.Visible;
        }
        else
        {
            ZoomBadgeButton.Visibility = Visibility.Collapsed;
        }
    }

    private void OnZoomBadgeClick(object sender, RoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        ResetZoom(withHud: true);
    }

    private void ResetZoom(bool withHud = true)
    {
        if (_renderer is null) return;
        bool wasTransformed = MathF.Abs(_renderer.Zoom - 1f) > 0.01f
            || MathF.Abs(_targetZoom - 1f) > 0.01f
            || MathF.Abs(_renderer.PanX) > 2f
            || MathF.Abs(_renderer.PanY) > 2f;
        _targetZoom = 1f;
        _targetPanX = 0f;
        _targetPanY = 0f;
        _zoomAnimating = true;
        UpdateZoomBadge(1f);
        if (withHud && wasTransformed)
            ShowHud(ZoomResetGlyph, "100%");
    }

    private void AnimateZoomAt(float targetZoom, float focusPixelX, float focusPixelY, bool withHud = true)
    {
        if (!_mediaOpen || _renderer is null || VideoPanel.Visibility != Visibility.Visible) return;

        float clampedTarget = float.IsFinite(targetZoom) ? Math.Clamp(targetZoom, VideoRenderer.MinZoom, VideoRenderer.MaxZoom) : 1f;
        double w = VideoPanel.ActualWidth * VideoPanel.CompositionScaleX;
        double h = VideoPanel.ActualHeight * VideoPanel.CompositionScaleY;

        if (!float.IsFinite(focusPixelX)) focusPixelX = (float)(w * 0.5);
        if (!float.IsFinite(focusPixelY)) focusPixelY = (float)(h * 0.5);

        float ratio = clampedTarget / Math.Max(VideoRenderer.MinZoom, _targetZoom);
        float cx = focusPixelX - (float)(w * 0.5);
        float cy = focusPixelY - (float)(h * 0.5);
        _targetPanX = cx - (cx - _targetPanX) * ratio;
        _targetPanY = cy - (cy - _targetPanY) * ratio;
        _targetZoom = clampedTarget;
        if (MathF.Abs(_targetZoom - 1f) < 0.005f)
        {
            _targetZoom = 1f;
            _targetPanX = 0f;
            _targetPanY = 0f;
        }
        else
        {
            ClampTargetPan(w, h);
        }

        _zoomAnimating = true;
        UpdateZoomBadge(_targetZoom);
        if (withHud)
            ShowHud(MathF.Abs(_targetZoom - 1f) > 0.01f ? ZoomInGlyph : ZoomResetGlyph, $"{Math.Round(_targetZoom * 100f)}%");
    }

    private void ClampTargetPan(double viewW, double viewH)
    {
        double contentW = _isPhoto ? _photoW : (ActiveMediaInfo?.DisplayWidth ?? 0);
        double contentH = _isPhoto ? _photoH : (ActiveMediaInfo?.DisplayHeight ?? 0);
        if (contentW <= 0 || contentH <= 0 || viewW <= 0 || viewH <= 0)
            return;

        double scale = Math.Min(viewW / contentW, viewH / contentH);
        double scaledW = contentW * scale * _targetZoom;
        double scaledH = contentH * scale * _targetZoom;
        double marginX = Math.Min(scaledW * 0.5, 24.0);
        double marginY = Math.Min(scaledH * 0.5, 24.0);
        float maxPanX = (float)Math.Max(0.0, (scaledW + viewW) * 0.5 - marginX);
        float maxPanY = (float)Math.Max(0.0, (scaledH + viewH) * 0.5 - marginY);
        _targetPanX = Math.Clamp(_targetPanX, -maxPanX, maxPanX);
        _targetPanY = Math.Clamp(_targetPanY, -maxPanY, maxPanY);
    }

    private void ZoomByFactor(float factor, float focusPx, float focusPy, bool isZoomOut)
    {
        if (!_mediaOpen || _renderer is null || VideoPanel.Visibility != Visibility.Visible) return;
        float target = _targetZoom * factor;
        // Soft magnetic detent at 100% when crossing 1.0 in either direction; allows zooming down to 5%.
        if ((isZoomOut && _targetZoom > 1.02f && target < 1.02f && target > 0.88f)
            || (!isZoomOut && _targetZoom < 0.98f && target > 0.98f && target < 1.12f))
        {
            target = 1f;
        }
        AnimateZoomAt(target, focusPx, focusPy);
    }

    private void ZoomAroundCenter(float factor, bool isZoomOut)
    {
        float cx = (float)(VideoPanel.ActualWidth * 0.5 * VideoPanel.CompositionScaleX);
        float cy = (float)(VideoPanel.ActualHeight * 0.5 * VideoPanel.CompositionScaleY);
        ZoomByFactor(factor, cx, cy, isZoomOut);
    }

    private void OnVideoPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        _suppressNextTap = false;

        if (!_mediaOpen || _renderer is null) return;
        var pt = e.GetCurrentPoint(VideoPanel);
        bool isMiddle = pt.Properties.IsMiddleButtonPressed;
        bool isLeft = pt.Properties.IsLeftButtonPressed;
        // Middle mouse button pans the canvas at any zoom (5%..1200%); LMB pans when zoomed in.
        if (!isMiddle && !(isLeft && _renderer.Zoom > 1.01f)) return;

        _zoomAnimating = false;
        _targetZoom = _renderer.Zoom;
        _targetPanX = _renderer.PanX;
        _targetPanY = _renderer.PanY;

        _panning = true;
        _panMoved = false;
        _panPointerId = e.Pointer.PointerId;
        _panStartPoint = pt.Position;
        _panStartX = _renderer.PanX;
        _panStartY = _renderer.PanY;
        VideoPanel.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnVideoPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_panning || _renderer is null) return;
        if (_panPointerId is uint id && e.Pointer.PointerId != id) return;

        var cur = e.GetCurrentPoint(VideoPanel).Position;
        double dx = cur.X - _panStartPoint.X;
        double dy = cur.Y - _panStartPoint.Y;
        if (!_panMoved && (dx * dx + dy * dy) > 16.0)
            _panMoved = true;

        if (_panMoved)
        {
            _renderer.SetViewTransform(
                _renderer.Zoom,
                (float)(_panStartX + dx * VideoPanel.CompositionScaleX),
                (float)(_panStartY + dy * VideoPanel.CompositionScaleY));
            _targetZoom = _renderer.Zoom;
            _targetPanX = _renderer.PanX;
            _targetPanY = _renderer.PanY;
            UpdateZoomBadge();
            e.Handled = true;
        }
    }

    private void OnVideoPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_panning) return;
        if (_panPointerId is uint id && e.Pointer.PointerId != id) return;

        _suppressNextTap = _panMoved;
        _panning = false;
        _panMoved = false;
        _panPointerId = null;
        VideoPanel.ReleasePointerCapture(e.Pointer);
        if (_suppressNextTap)
            e.Handled = true;
    }

    private void OnVideoPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_panning) return;
        _suppressNextTap = _panMoved;
        _panning = false;
        _panMoved = false;
        _panPointerId = null;
    }

    // ====================== playback ======================

    private void OnVideoTapped(object sender, TappedRoutedEventArgs e)
    {
        if (_suppressNextTap)
        {
            _suppressNextTap = false;
            return;
        }
        if (!HasActiveMedia || _isPhoto) return;
        _tapTimer.Stop();
        _tapTimer.Start();
    }

    private void OnVideoDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        _tapTimer.Stop();
        if (!_mediaOpen) return;

        if (_isPhoto && _renderer is not null)
        {
            var pt = e.GetPosition(VideoPanel);
            float px = (float)(pt.X * VideoPanel.CompositionScaleX);
            float py = (float)(pt.Y * VideoPanel.CompositionScaleY);
            if (_targetZoom > 1.01f || _renderer.Zoom > 1.01f)
                AnimateZoomAt(1f, px, py);
            else
                AnimateZoomAt(2f, px, py);
            return;
        }

        ToggleFullscreen();
    }

    private void TogglePlay(bool withHud = false)
    {
        bool playing;
        if (_brawPlayer is not null)
        {
            _brawPlayer.TogglePlay();
            playing = _brawPlayer.IsPlaying;
        }
        else if (_player is not null)
        {
            _player.TogglePlay();
            playing = _player.IsPlaying;
        }
        else
        {
            return;
        }

        SetPlayButtonState(playing);
        _smtc?.SetPlaybackState(playing, true);
        _taskbar?.SetPlaybackState(hasMedia: true, isPlaying: playing);
        AnimatePlayButtonPulse();
        // Do NOT wake hidden chrome on Space / Pause / Video tap:
        // pin the center Pause icon ONLY when pause is triggered while UI chrome is already hidden.
        if (withHud)
        {
            bool pinPause = !playing && !_chromeVisible;
            _hudStickyPause = pinPause;
            ShowHud(playing ? PlayGlyph : PauseGlyph, label: null, sticky: pinPause);
        }
        else if (playing && CenterHud.Visibility == Visibility.Visible)
        {
            _hudStickyPause = false;
            FadeOutHud();
        }
        if (playing && _chromeVisible)
            ScheduleHide();
    }

    private void SetPlayButtonState(bool playing)
    {
        PlayVector.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
        PauseVector.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetPlayButtonCenterPoint()
    {
        if (_playButtonVisual is null) return;
        float cx = (float)(PlayButton.ActualWidth * 0.5);
        float cy = (float)(PlayButton.ActualHeight * 0.5);
        if (cx <= 0 || cy <= 0) { cx = 24f; cy = 24f; }
        _playButtonVisual.CenterPoint = new Vector3(cx, cy, 0f);
    }

    private void AnimatePlayButtonScale(float target, int ms)
    {
        if (_compositor is null || _playButtonVisual is null) return;
        SetPlayButtonCenterPoint();
        var scale = _compositor.CreateVector3KeyFrameAnimation();
        scale.Duration = TimeSpan.FromMilliseconds(ms);
        scale.InsertKeyFrame(1f, new Vector3(target, target, 1f), CreateEaseOut());
        _playButtonVisual.StartAnimation("Scale", scale);
    }

    private void OnPlayButtonPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _playButtonHovered = true;
        AnimatePlayButtonScale(1.08f, 120);
    }

    private void OnPlayButtonPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _playButtonHovered = false;
        AnimatePlayButtonScale(1f, 120);
    }

    private void AnimatePlayButtonPulse()
    {
        if (_compositor is null || _playButtonVisual is null) return;
        SetPlayButtonCenterPoint();
        float rest = _playButtonHovered ? 1.08f : 1f;

        var scale = _compositor.CreateVector3KeyFrameAnimation();
        scale.Duration = TimeSpan.FromMilliseconds(160);
        scale.InsertKeyFrame(0.35f, new Vector3(0.94f, 0.94f, 1f), CreateEaseOut());
        scale.InsertKeyFrame(1f, new Vector3(rest, rest, 1f), CreateEaseOut());
        _playButtonVisual.StartAnimation("Scale", scale);
    }

    private void OnLoopClick(object sender, RoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        ToggleLoop();
    }

    private void ToggleLoop()
    {
        if (_isPhoto) return;
        _loopEnabled = !_loopEnabled;
        if (_player is not null) _player.LoopEnabled = _loopEnabled;
        if (_brawPlayer is not null) _brawPlayer.LoopEnabled = _loopEnabled;
        LoopActiveDot.Opacity = _loopEnabled ? 1 : 0;
        ShowHud("\uE8EE", _loopEnabled ? Loc.T("controls.loop_on") : Loc.T("controls.loop_off"));
    }

    private void OnPlayClick(object sender, RoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        TogglePlay(withHud: false);
    }

    private void OnStepBackClick(object sender, RoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        if (_suppressNextStepClick)
        {
            _suppressNextStepClick = false;
            return;
        }
        StepFolderMedia(-1);
    }

    private void OnStepForwardClick(object sender, RoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        if (_suppressNextStepClick)
        {
            _suppressNextStepClick = false;
            return;
        }
        StepFolderMedia(1);
    }

    private static readonly HashSet<string> SiblingVideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".ts", ".m2ts", ".mts", ".mxf",
        ".mpg", ".mpeg", ".flv", ".3gp", ".ogv", ".vob", ".braw", ".r3d",
    };

    private static readonly HashSet<string> SiblingAudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".opus", ".wma", ".alac", ".aiff", ".aif",
    };

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string psz1, string psz2);

    private static List<string> ListSiblingMedia(string currentPath, bool audioOnly)
    {
        var list = new List<string>();
        try
        {
            string? dir = System.IO.Path.GetDirectoryName(currentPath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return list;
            var allowed = audioOnly ? SiblingAudioExtensions : SiblingVideoExtensions;
            foreach (string f in Directory.EnumerateFiles(dir))
            {
                if (allowed.Contains(System.IO.Path.GetExtension(f)))
                    list.Add(f);
            }
            ExplorerOrderHelper.SortLikeExplorer(dir, list);
        }
        catch { }
        return list;
    }

    private void StepFolderMedia(int delta)
    {
        if (string.IsNullOrEmpty(_currentPath) || _isPhoto) return;
        bool audioOnly = !ActiveHasVideo;
        var siblings = ListSiblingMedia(_currentPath, audioOnly);
        if (siblings.Count < 2)
        {
            ShowToast(delta > 0 ? "Это последний файл в папке" : "Это первый файл в папке");
            return;
        }
        int idx = siblings.FindIndex(p => string.Equals(p, _currentPath, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = 0;
        int nextIdx = (idx + delta + siblings.Count) % siblings.Count;
        OpenPath(siblings[nextIdx]);
    }

    private void OnTransportHoldPressed(int dir, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(Root).Properties.IsLeftButtonPressed) return;
        if (!HasActiveMedia || _isPhoto) return;

        CancelActiveHold();
        _holdDir = dir;
        _holdFromKeyboard = false;
        _holdKeyShift = false;
        _holdStartSec = _animClock.Elapsed.TotalSeconds;
        _holdShuttleActive = false;
        _suppressNextStepClick = false;
        _holdCurrentSpeed = 0f;
        _shuttleTimer.Start();
    }

    private void OnTransportHoldReleased(int dir, PointerRoutedEventArgs e)
    {
        if (_holdDir != dir || _holdFromKeyboard) return;

        EndShuttleIfActive();
        _holdDir = 0;
        _shuttleTimer.Stop();
        Root.Focus(FocusState.Programmatic);
    }

    private void EndTransportHoldFromCaptureLost(int dir)
    {
        if (_holdDir != dir || _holdFromKeyboard) return;
        // Button releases pointer capture right before Click fires: end shuttle cleanly
        // without interfering with Click (which checks _suppressNextStepClick).
        EndShuttleIfActive();
        _holdDir = 0;
        _shuttleTimer.Stop();
    }

    private void CancelActiveHold()
    {
        if (_holdDir == 0) return;
        EndShuttleIfActive();
        _holdDir = 0;
        _shuttleTimer.Stop();
    }

    private void OnShuttleTick()
    {
        if (_holdDir == 0 || !HasActiveMedia || _isPhoto)
        {
            CancelActiveHold();
            return;
        }

        double now = _animClock.Elapsed.TotalSeconds;
        double elapsed = now - _holdStartSec;
        double threshold = _holdFromKeyboard ? 0.28 : 0.30;
        if (elapsed < threshold) return;

        // UI transport buttons (|< / >|): hold jumps ±10 seconds repeatedly without switching files.
        if (!_holdFromKeyboard)
        {
            if (!_holdShuttleActive)
            {
                _holdShuttleActive = true;
                _suppressNextStepClick = true;
                _lastShuttleSeekSec = 0;
            }
            if (now - _lastShuttleSeekSec >= 0.35)
            {
                _lastShuttleSeekSec = now;
                SeekBy(_holdDir * 10_000_000.0, withHud: true);
            }
            return;
        }

        // Keyboard arrows while playing: continuous real shuttle 2× -> (+5s) 4× -> (+5s, >5m) 8× -> (+5s, >20m) 16×.
        double holdDur = elapsed - threshold;
        double durSec = ActiveDurationUs / 1_000_000.0;
        float targetSpeed = 2f;
        if (holdDur >= 15.0 && durSec > 1200.0)
            targetSpeed = 16f;
        else if (holdDur >= 10.0 && durSec > 300.0)
            targetSpeed = 8f;
        else if (holdDur >= 5.0)
            targetSpeed = 4f;

        if (!_holdShuttleActive)
        {
            _holdShuttleActive = true;
            _savedShuttleRate = _playbackRate;
            _savedShuttleWasPlaying = IsAnyPlaying;
            _lastShuttleTickSec = now;
            _lastShuttleSeekSec = 0;
            _shuttleVirtualPosUs = ActivePositionUs;
            _shuttleUsingRate = false;
        }

        double dt = Math.Clamp(now - _lastShuttleTickSec, 0.01, 0.25);
        _lastShuttleTickSec = now;

        // Forward 2× and 4× use real continuous playback rate (smooth real frames + audio, no keyframe jumping).
        bool useRate = _savedShuttleWasPlaying && _holdDir > 0 && targetSpeed <= 4.01f && _player is not null;
        if (useRate)
        {
            if (!_shuttleUsingRate || MathF.Abs(_holdCurrentSpeed - targetSpeed) > 0.01f)
            {
                _shuttleUsingRate = true;
                _player!.SetPlaybackRate(targetSpeed);
                if (!_player.IsPlaying)
                {
                    _player.Play();
                    SetPlayButtonState(true);
                }
            }
            _shuttleVirtualPosUs = ActivePositionUs;
        }
        else
        {
            if (_shuttleUsingRate)
            {
                _shuttleUsingRate = false;
                _player?.SetPlaybackRate(_savedShuttleRate);
            }
            if (IsAnyPlaying)
            {
                _player?.Pause();
                _brawPlayer?.Pause();
            }

            double dur = ActiveDurationUs;
            double nextUs = _shuttleVirtualPosUs + _holdDir * targetSpeed * dt * 1_000_000.0;
            if (dur > 0) nextUs = Math.Clamp(nextUs, 0, dur);
            else nextUs = Math.Max(0, nextUs);
            _shuttleVirtualPosUs = nextUs;

            UpdateTimeUi(nextUs);
            if (now - _lastShuttleSeekSec >= 0.13)
            {
                _lastShuttleSeekSec = now;
                _next = null;
                _brawPlayer?.Seek(nextUs);
                _player?.Seek(nextUs);
            }
        }

        if (MathF.Abs(_holdCurrentSpeed - targetSpeed) > 0.01f)
        {
            _holdCurrentSpeed = targetSpeed;
            string sign = _holdDir < 0 ? "−" : "";
            ShowHud(_holdDir > 0 ? StepForwardGlyph : StepBackGlyph, $"{sign}{targetSpeed:0}×");
        }
    }

    private void EndShuttleIfActive()
    {
        if (!_holdShuttleActive) return;
        _holdShuttleActive = false;
        _holdCurrentSpeed = 0f;

        if (!_holdFromKeyboard)
            return;

        if (_shuttleUsingRate)
        {
            _shuttleUsingRate = false;
            _player?.SetPlaybackRate(_savedShuttleRate);
        }

        if (_savedShuttleWasPlaying)
        {
            if (_brawPlayer is not null && !_brawPlayer.IsPlaying) _brawPlayer.Play();
            if (_player is not null && !_player.IsPlaying) _player.Play();
            SetPlayButtonState(true);
        }
        else
        {
            if (_brawPlayer is not null && _brawPlayer.IsPlaying) _brawPlayer.Pause();
            if (_player is not null && _player.IsPlaying) _player.Pause();
            SetPlayButtonState(false);
        }
    }

    private void SeekBy(double deltaUs, bool withHud = false)
    {
        if (!HasActiveMedia) return;
        DoSeek(ActivePositionUs + deltaUs);
        if (withHud)
        {
            double sec = deltaUs / 1_000_000.0;
            ShowHud(deltaUs >= 0 ? StepForwardGlyph : StepBackGlyph, Loc.T("toast.seconds_delta", sec));
        }
    }

    private void DoSeek(double us)
    {
        if (_brawPlayer is not null)
        {
            _next = null;
            _brawPlayer.Seek(us);
            UpdateTimeUi(_brawPlayer.PositionUs);
            ShowChrome();
            return;
        }
        if (_player is null) return;
        _next = null;
        _player.Seek(us);
        UpdateTimeUi(_player.PositionUs);
        ShowChrome();
    }

    private void Step(int direction, bool withHud = false, bool pauseIfPlaying = false)
    {
        if (!HasActiveMedia) return;

        // Audio-only files have no video frames: step ±1 second.
        if (!ActiveHasVideo)
        {
            SeekBy(direction * 1_000_000.0, withHud: withHud);
            return;
        }

        if (_renderer is null) return;

        if (_brawPlayer is not null)
        {
            if (pauseIfPlaying && _brawPlayer.IsPlaying)
            {
                _brawPlayer.Pause();
                SetPlayButtonState(playing: false);
                _smtc?.SetPlaybackState(false, true);
                _taskbar?.SetPlaybackState(hasMedia: true, isPlaying: false);
            }
            _next = null;
            if (_brawPlayer.IsPlaying)
                _brawPlayer.Seek(Math.Max(0, _brawPlayer.PositionUs + direction * _brawPlayer.Info.FrameDurationUs));
            else
                _brawPlayer.Step(direction);
            UpdateTimeUi(_brawPlayer.PositionUs);
            if (withHud)
                ShowHud(direction > 0 ? StepForwardGlyph : StepBackGlyph, Loc.T(direction > 0 ? "toast.frame_plus" : "toast.frame_minus"));
            return;
        }

        if (_player is null) return;

        if (pauseIfPlaying && _player.IsPlaying)
        {
            _player.Pause();
            SetPlayButtonState(playing: false);
            _smtc?.SetPlaybackState(false, true);
            _taskbar?.SetPlaybackState(hasMedia: true, isPlaying: false);
        }

        double frameDur = _player.Info.FrameDurationUs > 0 ? _player.Info.FrameDurationUs : 40_000.0;

        if (_player.IsPlaying)
        {
            DoSeek(Math.Max(0, _player.PositionUs + direction * frameDur));
            if (withHud)
                ShowHud(direction > 0 ? StepForwardGlyph : StepBackGlyph, Loc.T(direction > 0 ? "toast.frame_plus" : "toast.frame_minus"));
            return;
        }

        double anchorUs = _shown is not null ? _shown.PtsUs : _player.PositionUs;

        if (direction > 0)
        {
            // Skip any queued duplicate frame whose PTS is not strictly ahead of the currently shown frame.
            while (true)
            {
                if (_next is null && !_player.TryTakeFrame(out _next)) break;
                if (_next is null) break;
                if (_shown is not null && _next.PtsUs <= _shown.PtsUs + 500)
                {
                    if (!ReferenceEquals(_next, _shown) && !ReferenceEquals(_next, _uploaded))
                        _player.ReturnFrame(_next);
                    _next = null;
                    continue;
                }
                break;
            }

            if (_next is not null)
            {
                var prevShown = _shown;
                var prevUploaded = _uploaded;
                _shown = _next;
                _next = null;
                _player.SetPosition(_shown.PtsUs);
                _renderer.Upload(_shown);
                _uploaded = _shown;
                if (prevShown is not null && !ReferenceEquals(prevShown, _shown))
                    _player.ReturnFrame(prevShown);
                if (prevUploaded is not null && !ReferenceEquals(prevUploaded, prevShown) && !ReferenceEquals(prevUploaded, _shown))
                    _player.ReturnFrame(prevUploaded);
                UpdateTimeUi(_shown.PtsUs);
                if (withHud) ShowHud(StepForwardGlyph, Loc.T("toast.frame_plus"));
                return;
            }
            DoSeek(anchorUs + frameDur * 0.9);
            if (withHud) ShowHud(StepForwardGlyph, Loc.T("toast.frame_plus"));
        }
        else
        {
            DoSeek(Math.Max(0, anchorUs - frameDur * 1.15));
            if (withHud) ShowHud(StepBackGlyph, Loc.T("toast.frame_minus"));
        }
    }

    // ====================== timeline & thumb preview ======================

    private void OnTimelineScrubMoved(double seconds, double frac, double localX)
    {
        if (!HasActiveMedia || _isPhoto) return;
        ShowChrome();
        double us = seconds * 1_000_000.0;
        CurrentTime.Text = FormatClock(us);
        TotalTime.Text = FormatRightTime(us, ActiveDurationUs);
        UpdateThumbPreviewAt(us, localX);

        // Live frame preview on main canvas while paused (stay paused).
        if (!IsAnyPlaying)
        {
            double now = _animClock.Elapsed.TotalSeconds;
            if (now - _lastPausedScrubSeekSec >= 0.055)
            {
                _lastPausedScrubSeekSec = now;
                _next = null;
                _brawPlayer?.Seek(us);
                _player?.Seek(us);
            }
        }
    }

    private void OnTimelineHoverMoved(double seconds, double frac, double localX)
    {
        if (!HasActiveMedia || _isPhoto) return;
        UpdateThumbPreviewAt(seconds * 1_000_000.0, localX);
    }

    private void OnTimelineSeekRequested(double seconds)
    {
        if (HasActiveMedia && !_isPhoto)
            DoSeek(seconds * 1_000_000.0);
        if (!_pointerOverChrome) HideThumbPreview();
        ScheduleHide();
    }

    private void UpdateThumbPreviewAt(double us, double localX)
    {
        if (_player is null || _isPhoto || _player.DurationUs <= 0) return;

        if (_thumbnailer is null)
        {
            if (_pendingThumbPath is null) return;
            SetupThumbnailer(_pendingThumbPath, _pendingThumbW, _pendingThumbH);
            _pendingThumbPath = null;
            if (_thumbnailer is null) return;
        }

        ThumbTime.Text = FormatClock(us);

        var snapped = Timeline.SnappedMarker;
        if (snapped is not null)
        {
            ThumbMarkerDot.Fill = new SolidColorBrush(ColorOf(snapped.Color));
            ThumbMarkerText.Text = string.IsNullOrWhiteSpace(snapped.Note)
                ? Capitalize(ColorName(snapped.Color))
                : snapped.Note;
            ThumbMarkerDot.Visibility = Visibility.Visible;
            ThumbMarkerText.Visibility = Visibility.Visible;
        }
        else
        {
            ThumbMarkerDot.Visibility = Visibility.Collapsed;
            ThumbMarkerText.Visibility = Visibility.Collapsed;
        }

        _thumbCollapseTimer.Stop();

        if (!_thumbVisible)
        {
            _thumbVisible = true;
            ThumbPreview.Visibility = Visibility.Visible;
            if (_thumbVisual is not null)
                AnimateScalar(_thumbVisual, "Opacity", 1f, 120);
        }

        try
        {
            var origin = Timeline.TransformToVisual(OverlayCanvas).TransformPoint(new Point(0, 0));
            double w = _thumbW;
            double h = _thumbH;
            double x = Math.Clamp(origin.X + localX - w * 0.5, 8, Math.Max(8, Root.ActualWidth - w - 8));
            double y = Math.Max(8, origin.Y - h - 18);
            Canvas.SetLeft(ThumbPreview, x);
            Canvas.SetTop(ThumbPreview, y);
        }
        catch { }

        long bucket = (long)Math.Round(us / 1_000_000.0);
        if (_thumbCache.TryGetValue(bucket, out var cached))
        {
            _thumbDebounceTimer.Stop();
            _pendingThumbRequestUs = -1;
            _thumbWantedUs = bucket * 1_000_000.0;
            ThumbImage.Source = cached;
            return;
        }

        _thumbWantedUs = bucket * 1_000_000.0;
        if (_currentSourceProfile.ThumbDebounceMs > 0)
        {
            _pendingThumbRequestUs = _thumbWantedUs;
            _thumbDebounceTimer.Stop();
            _thumbDebounceTimer.Interval = TimeSpan.FromMilliseconds(_currentSourceProfile.ThumbDebounceMs);
            _thumbDebounceTimer.Start();
        }
        else
        {
            _thumbnailer.Request(_thumbWantedUs);
        }
    }

    private void OnThumbDebounceTick()
    {
        if (_closing || !_thumbVisible || _thumbnailer is null || _pendingThumbRequestUs < 0)
            return;
        _thumbnailer.Request(_pendingThumbRequestUs);
    }

    private void OnThumbReady(double us, byte[] pixels)
    {
        if (Math.Abs(us - _thumbWantedUs) > 2000) return;

        long bucket = (long)Math.Round(us / 1_000_000.0);
        var bitmap = Thumbnailer.ToBitmap(pixels, _thumbW, _thumbH);
        if (_thumbCache.Count > 240) _thumbCache.Clear();
        _thumbCache[bucket] = bitmap;
        ThumbImage.Source = bitmap;
    }

    private void HideThumbPreview()
    {
        _thumbDebounceTimer.Stop();
        _pendingThumbRequestUs = -1;
        if (!_thumbVisible) return;
        _thumbVisible = false;
        int gen = ++_thumbGen;
        if (_thumbVisual is not null)
        {
            AnimateScalar(_thumbVisual, "Opacity", 0f, 120);
            _thumbCollapseTimer.Stop();
            _thumbCollapseTimer.Start();
        }
        else if (gen == _thumbGen)
        {
            ThumbPreview.Visibility = Visibility.Collapsed;
        }
    }

    private void SetupThumbnailer(string path, int videoWidth, int videoHeight)
    {
        DisposeThumbnailer();
        _thumbCache.Clear();
        ThumbImage.Source = null;
        _thumbWantedUs = -1;

        if (videoWidth <= 0 || videoHeight <= 0) return;

        var thumbnails = new Thumbnailer(path, videoWidth, videoHeight, DispatcherQueue);
        _thumbnailer = thumbnails;
        _thumbW = thumbnails.Width;
        _thumbH = thumbnails.Height;
        ThumbFrame.Width = _thumbW;
        ThumbFrame.Height = _thumbH;
        ThumbOverlayRow.MaxWidth = Math.Max(60, _thumbW - 16);
        UpdateThumbShadowSize();
        thumbnails.Ready += OnThumbReady;
    }

    private void UpdateThumbShadowSize()
    {
        float shadowW = Math.Max(16f, _thumbW - 8f);
        float shadowH = Math.Max(16f, _thumbH - 8f);
        ThumbShadowHost.Width = shadowW;
        ThumbShadowHost.Height = shadowH;
        if (_thumbShadowVisual is not null)
            _thumbShadowVisual.Size = new Vector2(shadowW, shadowH);
    }

    private void DisposeThumbnailer()
    {
        _thumbDebounceTimer.Stop();
        _pendingThumbRequestUs = -1;
        if (_thumbnailer is null) return;
        _thumbnailer.Ready -= OnThumbReady;
        _thumbnailer.Dispose();
        _thumbnailer = null;
    }

    // ====================== tracks & subtitles ======================

    private void UpdateTrackButtonsVisibility()
    {
        if (_player is null || _isPhoto)
        {
            AudioTracksButton.Visibility = Visibility.Collapsed;
            SubtitlesButton.Visibility = Visibility.Collapsed;
            return;
        }

        int audioCount = _player.Streams.Count(s => s.Type == 1);
        int subCount = _player.Streams.Count(s => s.Type == 2);
        AudioTracksButton.Visibility = audioCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        SubtitlesButton.Visibility = _player.Info.HasVideo && (subCount > 0 || _sidecarSubtitles.Count > 0 || _editableSubtitles.Count > 0)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateTrackIndicators()
    {
        UpdateTrackButtonsVisibility();
        if (_player is null)
        {
            SubActiveDot.Opacity = 0;
            return;
        }

        AudioTracksButton.Opacity = 1.0;
        SubActiveDot.Opacity = (_subtitleOverlayVisible && _editableSubtitles.Count > 0) ? 1.0 : 0.0;
    }

    private void OnAudioFlyoutOpening(object sender, object e)
    {
        AudioTracksFlyout.Items.Clear();
        if (_player is null) return;

        foreach (var s in _player.Streams)
        {
            if (s.Type != 1) continue;
            string label = FormatAudioStream(s);
            var item = new ToggleMenuFlyoutItem { Text = label, IsChecked = s.Index == _player.AudioStreamIndex };
            int index = s.Index;
            item.Click += (_, _) =>
            {
                if (_player is not null && _player.SelectAudio(index))
                {
                    ShowToast(Loc.T("tracks.audio_selected", label));
                    ShowHud(AudioGlyph, string.IsNullOrWhiteSpace(s.Language) || s.Language == "und" ? s.Codec : s.Language);
                }
            };
            AudioTracksFlyout.Items.Add(item);
        }

        if (AudioTracksFlyout.Items.Count == 0)
            AudioTracksFlyout.Items.Add(new MenuFlyoutItem { Text = Loc.T("tracks.no_audio"), IsEnabled = false });
    }

    private static string FormatAudioStream(MediaStream s)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(s.Language) && s.Language != "und") parts.Add(s.Language);
        if (!string.IsNullOrWhiteSpace(s.Title)) parts.Add(s.Title);
        parts.Add(string.IsNullOrWhiteSpace(s.Codec) ? "audio" : s.Codec);
        if (s.Channels > 0) parts.Add(s.Channels == 2 ? Loc.T("tracks.stereo") : Loc.T("tracks.channels_short", s.Channels));
        if (s.SampleRate > 0) parts.Add($"{s.SampleRate / 1000.0:0.#} kHz");
        return string.Join(" · ", parts);
    }

    private void CycleAudio()
    {
        if (_player is null) return;
        var audio = _player.Streams.Where(s => s.Type == 1).ToList();
        if (audio.Count == 0) return;

        int cur = audio.FindIndex(s => s.Index == _player.AudioStreamIndex);
        var next = audio[(cur + 1) % audio.Count];
        if (_player.SelectAudio(next.Index))
        {
            ShowToast(Loc.T("tracks.audio_selected", FormatAudioStream(next)));
            ShowHud(AudioGlyph, string.IsNullOrWhiteSpace(next.Language) || next.Language == "und" ? next.Codec : next.Language);
        }
    }

    private void CycleSubtitle()
    {
        if (_player is null || _isPhoto) return;
        var subs = _player.Streams.Where(s => s.Type == 2).ToList();
        if (subs.Count == 0)
        {
            if (_sidecarSubtitles.Count > 0 || _editableSubtitles.Count > 0)
            {
                if (!_subtitleOverlayVisible)
                {
                    if (_editableSubtitles.Count == 0 && _sidecarSubtitles.Count > 0)
                    {
                        _useSidecarSubtitles = true;
                        _editableSubtitles = new List<SubtitleEvent>(_sidecarSubtitles);
                        _activeSubtitleIndex = -1;
                        RefreshDrawerSubtitlesIfOpen();
                    }
                    _subtitleOverlayVisible = true;
                    UpdateTrackIndicators();
                    UpdateSubtitle(_player.PositionUs);
                    ShowToast(Loc.T("tracks.subtitles_selected", _sidecarLabel));
                    ShowHud(SubGlyph, _sidecarLabel);
                }
                else
                {
                    // Toggle center overlay only; keep SideDrawer list and live active-line highlight intact.
                    _subtitleOverlayVisible = false;
                    SubtitleBox.Visibility = Visibility.Collapsed;
                    UpdateTrackIndicators();
                    ShowToast(Loc.T("tracks.subtitles_off"));
                    ShowHud(SubGlyph, Loc.T("tracks.subtitles_off_short"));
                }
                return;
            }

            ShowToast(Loc.T("tracks.no_subtitles"));
            return;
        }

        if (_subtitleOverlayVisible && _useSidecarSubtitles)
        {
            // Toggle center overlay only; keep SideDrawer list and live active-line highlight intact.
            _subtitleOverlayVisible = false;
            SubtitleBox.Visibility = Visibility.Collapsed;
            UpdateTrackIndicators();
            ShowToast(Loc.T("tracks.subtitles_off"));
            ShowHud(SubGlyph, Loc.T("tracks.subtitles_off_short"));
            return;
        }

        int cur = subs.FindIndex(s => s.Index == _player.SubtitleStreamIndex);
        int nextPos = !_subtitleOverlayVisible ? 0 : cur + 1;
        if (nextPos >= subs.Count)
        {
            if (_sidecarSubtitles.Count > 0)
            {
                _useSidecarSubtitles = true;
                _subtitleOverlayVisible = true;
                _editableSubtitles = new List<SubtitleEvent>(_sidecarSubtitles);
                _editingSubtitleIndex = -1;
                _activeSubtitleIndex = -1;
                UpdateTrackIndicators();
                RefreshDrawerSubtitlesIfOpen();
                UpdateSubtitle(_player.PositionUs);
                ShowToast(Loc.T("tracks.subtitles_selected", _sidecarLabel));
                ShowHud(SubGlyph, _sidecarLabel);
                return;
            }

            // Toggle center overlay only; keep SideDrawer list and live active-line highlight intact.
            _subtitleOverlayVisible = false;
            SubtitleBox.Visibility = Visibility.Collapsed;
            UpdateTrackIndicators();
            ShowToast(Loc.T("tracks.subtitles_off"));
            ShowHud(SubGlyph, Loc.T("tracks.subtitles_off_short"));
            return;
        }

        var next = subs[nextPos];
        string label = string.IsNullOrWhiteSpace(next.Language) || next.Language == "und" ? next.Codec : next.Language;
        if (!_useSidecarSubtitles && next.Index == _player.SubtitleStreamIndex && _editableSubtitles.Count > 0)
        {
            _subtitleOverlayVisible = true;
            UpdateTrackIndicators();
            UpdateSubtitle(_player.PositionUs);
            ShowToast(Loc.T("tracks.subtitles_selected", label));
            ShowHud(SubGlyph, label);
        }
        else if (_player.SelectSubtitle(next.Index))
        {
            _useSidecarSubtitles = false;
            _subtitleOverlayVisible = true;
            _editingSubtitleIndex = -1;
            _activeSubtitleIndex = -1;
            _editableSubtitles = new List<SubtitleEvent>(_player.GetSubtitleEvents());
            UpdateTrackIndicators();
            RefreshDrawerSubtitlesIfOpen();
            UpdateSubtitle(_player.PositionUs);
            ShowToast(Loc.T("tracks.subtitles_selected", label));
            ShowHud(SubGlyph, label);
        }
        else
        {
            ShowToast(Loc.T("tracks.subtitles_unsupported"));
        }
    }

    private void OnSubtitlesFlyoutOpening(object sender, object e)
    {
        SubtitlesFlyout.Items.Clear();
        if (_player is null) return;

        bool sidecarActive = _subtitleOverlayVisible && _useSidecarSubtitles && _sidecarSubtitles.Count > 0;
        var off = new ToggleMenuFlyoutItem
        {
            Text = Loc.T("tracks.subtitles_off_short"),
            IsChecked = !_subtitleOverlayVisible,
        };
        off.Click += (_, _) =>
        {
            // Toggle center overlay only; keep SideDrawer list and live active-line highlight intact.
            _subtitleOverlayVisible = false;
            SubtitleBox.Visibility = Visibility.Collapsed;
            UpdateTrackIndicators();
            ShowHud(SubGlyph, Loc.T("tracks.subtitles_off_short"));
        };
        SubtitlesFlyout.Items.Add(off);

        if (_sidecarSubtitles.Count > 0)
        {
            string extLabel = _sidecarLabel;
            var sidecarItem = new ToggleMenuFlyoutItem
            {
                Text = extLabel,
                IsChecked = sidecarActive,
            };
            sidecarItem.Click += (_, _) =>
            {
                if (_useSidecarSubtitles && _editableSubtitles.Count > 0)
                {
                    _subtitleOverlayVisible = true;
                }
                else
                {
                    _useSidecarSubtitles = true;
                    _subtitleOverlayVisible = true;
                    _editingSubtitleIndex = -1;
                    _activeSubtitleIndex = -1;
                    _editableSubtitles = new List<SubtitleEvent>(_sidecarSubtitles);
                    RefreshDrawerSubtitlesIfOpen();
                }
                UpdateTrackIndicators();
                UpdateSubtitle(_player?.PositionUs ?? 0);
                ShowHud(SubGlyph, extLabel);
            };
            SubtitlesFlyout.Items.Add(sidecarItem);
        }

        foreach (var s in _player.Streams)
        {
            if (s.Type != 2) continue;
            string label = string.IsNullOrWhiteSpace(s.Language) || s.Language == "und"
                ? (string.IsNullOrWhiteSpace(s.Title) ? s.Codec : s.Title)
                : s.Language + (string.IsNullOrWhiteSpace(s.Title) ? "" : " · " + s.Title);
            var item = new ToggleMenuFlyoutItem
            {
                Text = label,
                IsChecked = _subtitleOverlayVisible && !sidecarActive && s.Index == _player.SubtitleStreamIndex,
            };
            int index = s.Index;
            item.Click += (_, _) =>
            {
                if (_player is not null && !_useSidecarSubtitles && index == _player.SubtitleStreamIndex && _editableSubtitles.Count > 0)
                {
                    _subtitleOverlayVisible = true;
                    UpdateTrackIndicators();
                    UpdateSubtitle(_player.PositionUs);
                    ShowHud(SubGlyph, label);
                }
                else if (_player is not null && _player.SelectSubtitle(index))
                {
                    _useSidecarSubtitles = false;
                    _subtitleOverlayVisible = true;
                    _editingSubtitleIndex = -1;
                    _activeSubtitleIndex = -1;
                    _editableSubtitles = new List<SubtitleEvent>(_player.GetSubtitleEvents());
                    UpdateTrackIndicators();
                    RefreshDrawerSubtitlesIfOpen();
                    UpdateSubtitle(_player.PositionUs);
                    ShowHud(SubGlyph, label);
                }
                else
                {
                    ShowToast(Loc.T("tracks.subtitles_unsupported"));
                }
            };
            SubtitlesFlyout.Items.Add(item);
        }

        if (SubtitlesFlyout.Items.Count == 1)
            SubtitlesFlyout.Items.Add(new MenuFlyoutItem { Text = Loc.T("tracks.no_subtitles"), IsEnabled = false });

        SubtitlesFlyout.Items.Add(new MenuFlyoutSeparator());
        var openFileItem = new MenuFlyoutItem { Text = Loc.T("subtitles.open_file") };
        openFileItem.Click += (_, _) => _ = PickSubtitleFileAsync();
        SubtitlesFlyout.Items.Add(openFileItem);
    }

    private void OnOpenSubtitleFileClick(object sender, RoutedEventArgs e)
    {
        _ = PickSubtitleFileAsync();
    }

    private async Task PickSubtitleFileAsync()
    {
        if (_player is null || _isPhoto) return;
        try
        {
            var picker = new FileOpenPicker();
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            picker.FileTypeFilter.Add(".srt");
            picker.FileTypeFilter.Add(".vtt");
            picker.FileTypeFilter.Add(".ass");
            picker.FileTypeFilter.Add(".ssa");
            picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;

            var file = await picker.PickSingleFileAsync();
            if (file is null || _closing) return;

            string subPath = file.Path;
            var events = await Task.Run(() => SubtitleStore.LoadFromFile(subPath));
            if (_closing || _player is null) return;

            string fileName = System.IO.Path.GetFileName(subPath);
            if (events.Count == 0)
            {
                ShowToast(Loc.T("tracks.no_subtitles"));
                return;
            }

            _sidecarSubtitles = events;
            _sidecarLabel = fileName;
            _editableSubtitles = new List<SubtitleEvent>(events);
            _useSidecarSubtitles = true;
            _subtitleOverlayVisible = true;
            _editingSubtitleIndex = -1;
            _activeSubtitleIndex = -1;

            UpdateTrackIndicators();
            RefreshDrawerSubtitlesIfOpen();
            UpdateSubtitle(_player.PositionUs);
            ShowToast(Loc.T("tracks.subtitles_selected", fileName));
        }
        catch (Exception ex)
        {
            ShowError(Loc.T("toast.open_dialog_error", ex.Message));
        }
    }

    // ====================== playback speed ======================

    private static string FormatRate(float rate) =>
        rate.ToString("0.##", CultureInfo.InvariantCulture) + "×";

    private void SetPlaybackRate(float rate, bool withHud = false)
    {
        if (!float.IsFinite(rate)) rate = 1f;
        rate = Math.Clamp(rate, 0.25f, 2.5f);
        _playbackRate = rate;
        _player?.SetPlaybackRate(rate);
        _brawPlayer?.SetPlaybackRate(rate);
        UpdateSpeedUi();
        if (withHud)
            ShowHud(SpeedGlyph, FormatRate(rate));
    }

    private void StepPlaybackRate(int direction)
    {
        float next;
        if (direction > 0)
        {
            next = SpeedStepPresets[^1];
            foreach (float p in SpeedStepPresets)
            {
                if (p > _playbackRate + 0.01f)
                {
                    next = p;
                    break;
                }
            }
        }
        else
        {
            next = SpeedStepPresets[0];
            for (int i = SpeedStepPresets.Length - 1; i >= 0; i--)
            {
                if (SpeedStepPresets[i] < _playbackRate - 0.01f)
                {
                    next = SpeedStepPresets[i];
                    break;
                }
            }
        }
        SetPlaybackRate(next, withHud: true);
    }

    private void UpdateSpeedUi()
    {
        string text = FormatRate(_playbackRate);
        SpeedButtonText.Text = text;
        SpeedFlyoutValue.Text = text;

        bool isCustom = Math.Abs(_playbackRate - 1f) > 0.01f;
        SpeedButton.Background = isCustom ? SpeedActiveButtonBrush : TransparentBrush;
        SpeedButton.BorderBrush = isCustom ? SpeedActiveBorderBrush : TransparentBrush;

        _suppressSpeedSlider = true;
        try
        {
            if (Math.Abs(SpeedSlider.Value - _playbackRate) > 0.001)
                SpeedSlider.Value = _playbackRate;
        }
        finally
        {
            _suppressSpeedSlider = false;
        }

        foreach (var (presetRate, btn) in _speedPresetButtons)
        {
            bool active = Math.Abs(presetRate - _playbackRate) < 0.01f;
            btn.Background = active ? SpeedPresetActiveBg : SpeedPresetIdleBg;
            btn.Foreground = active ? SpeedPresetActiveFg : SpeedPresetIdleFg;
        }
    }

    private void OnSpeedFlyoutOpening(object sender, object e)
    {
        ApplyMonochromeResources(SpeedSlider.Resources);
        UpdateSpeedUi();
    }

    private void OnSpeedPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag &&
            float.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out float rate))
        {
            SetPlaybackRate(rate, withHud: false);
        }
    }

    private void OnSpeedSliderValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_suppressSpeedSlider) return;
        float snapped = MathF.Round((float)e.NewValue * 20f) / 20f;
        SetPlaybackRate(snapped, withHud: false);
    }

    // ====================== markers ======================

    private void SyncTimelineMarkers()
    {
        double durUs = ActiveDurationUs;
        if (!HasActiveMedia || durUs <= 0)
        {
            Timeline.ClearMarkers();
            WaveformView.SetMarkers(null);
            VideoWaveformView.SetMarkers(null);
        }
        else
        {
            Timeline.SetMarkers(_markers.Markers, (long)durUs);
            WaveformView.SetMarkers(_markers.Markers);
            VideoWaveformView.SetMarkers(_markers.Markers);
        }
    }

    private void OnMarkerFlyoutOpening(object sender, object e)
    {
        MarkerFlyout.Items.Clear();
        if (!HasActiveMedia || _isPhoto) return;

        foreach (MarkerColor color in Enum.GetValues<MarkerColor>())
        {
            var item = new MenuFlyoutItem
            {
                Text = Loc.T("drawer.marker_label", ColorName(color)),
                Icon = new FontIcon { Glyph = MarkerGlyph, Foreground = new SolidColorBrush(ColorOf(color)) },
            };
            var c = color;
            item.Click += (_, _) => AddMarker(c);
            MarkerFlyout.Items.Add(item);
        }
    }

    private void BuildQuickMarkerButtons()
    {
        DrawerMarkerAddBar.Children.Clear();
        _markerColorButtons.Clear();
        foreach (MarkerColor color in Enum.GetValues<MarkerColor>())
        {
            var c = color;
            var btn = new Button
            {
                Width = 26,
                Height = 26,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(13),
                Background = TransparentBrush,
                BorderThickness = new Thickness(1.5),
                BorderBrush = TransparentBrush,
                UseSystemFocusVisuals = false,
                Content = new Ellipse
                {
                    Width = 16,
                    Height = 16,
                    Fill = new SolidColorBrush(ColorOf(c)),
                    Stroke = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
                    StrokeThickness = 1,
                },
            };
            ToolTipService.SetToolTip(btn, Loc.T("drawer.marker_color_tooltip", ColorName(c)));
            btn.Click += (_, _) =>
            {
                PauseForMarkerEditing();
                _selectedMarkerColor = c;
                UpdateSelectedMarkerColorUi();
                if (_inPointUs.HasValue)
                {
                    string note = MarkerNoteInput.Text.Trim();
                    MarkerNoteInput.Text = "";
                    AddMarker(c, note, withHud: true);
                }
            };
            _markerColorButtons.Add((c, btn));
            DrawerMarkerAddBar.Children.Add(btn);
        }
        UpdateSelectedMarkerColorUi();
    }

    private void PauseForMarkerEditing()
    {
        if (_brawPlayer is { IsPlaying: true })
        {
            _brawPlayer.Pause();
            SetPlayButtonState(false);
            _smtc?.SetPlaybackState(false, true);
            _taskbar?.SetPlaybackState(hasMedia: true, isPlaying: false);
            ShowChrome(keepOpen: true);
        }
        else if (_player is { IsPlaying: true })
        {
            _player.Pause();
            SetPlayButtonState(false);
            _smtc?.SetPlaybackState(false, true);
            _taskbar?.SetPlaybackState(hasMedia: true, isPlaying: false);
            ShowChrome(keepOpen: true);
        }
    }

    private void OnMarkerNoteInputGotFocus(object sender, RoutedEventArgs e) => PauseForMarkerEditing();

    private void OnAddMarkerConfirmClick(object sender, RoutedEventArgs e) => CommitDrawerMarker();

    private void CommitDrawerMarker()
    {
        string note = MarkerNoteInput.Text.Trim();
        AddMarker(_selectedMarkerColor, note, withHud: false);
        MarkerNoteInput.Text = "";
        Root.Focus(FocusState.Programmatic);
    }

    private void UpdateSelectedMarkerColorUi()
    {
        foreach (var (color, btn) in _markerColorButtons)
            btn.BorderBrush = color == _selectedMarkerColor ? SelectedDotRingBrush : TransparentBrush;
    }

    private void OnMarkerNoteInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        bool shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (shift) return;
        e.Handled = true;
        CommitDrawerMarker();
    }

    private void AddMarker(MarkerColor color, bool withHud = false) =>
        AddMarker(color, "", withHud);

    private void AddMarker(MarkerColor color, string note, bool withHud = false)
    {
        if (!HasActiveMedia || _markersPath is null || _isPhoto) return;

        long timeUs;
        long durationUs = 0;
        if (_inPointUs.HasValue)
        {
            PauseForMarkerEditing();
            long inUs = _inPointUs.Value;
            long outUs = _outPointUs ?? (long)Math.Max(0, ActivePositionUs);
            if (outUs < inUs) (inUs, outUs) = (outUs, inUs);
            timeUs = inUs;
            durationUs = Math.Max(0, outUs - inUs);
            ClearInOutRange();
        }
        else
        {
            timeUs = (long)Math.Max(0, ActivePositionUs);
        }

        var annots = _pendingAnnotations.Select(a => new MarkerAnnotation
        {
            Shape = a.Shape,
            X = a.X,
            Y = a.Y,
            W = a.W,
            H = a.H,
            Thickness = a.Thickness,
            Color = a.Color,
        }).ToList();

        if (_annotationMode || _pendingAnnotations.Count > 0)
            ExitAnnotationMode(clearPending: true);

        _markers.Markers.Add(new Marker
        {
            TimeUs = timeUs,
            DurationUs = durationUs,
            Color = color,
            Note = note ?? "",
            Annotations = annots,
        });
        MarkerStore.Save(_markersPath, _markers);
        _markersDirtyForEmbed = true;
        SyncTimelineMarkers();
        if (_drawerOpen && _drawerTab == DrawerTab.Markers)
            PopulateDrawerMarkers();
        _lastAnnotationRenderKey = "";
        UpdateVisibleAnnotations(ActivePositionUs);
        string clockLabel = durationUs > 0
            ? $"{FormatClock(timeUs)} → {FormatClock(timeUs + durationUs)}"
            : FormatClock(timeUs);
        ShowToast(Loc.T("drawer.marker_added", clockLabel, ColorName(color)));
        if (withHud) ShowHud(MarkerGlyph, clockLabel);
    }

    private void SaveMarkerNote(Marker marker, string newNote) =>
        SaveMarkerEdits(marker, newNote, null, null);

    private void SaveMarkerEdits(Marker marker, string newNote, string? startText, string? endText)
    {
        if (_markersPath is null) return;

        long newStartUs = marker.TimeUs;
        long newDurationUs = marker.DurationUs;

        if (startText is not null)
        {
            if (!TryParseMarkerTimeUs(startText, out long parsedStart))
            {
                ShowToast(Loc.CurrentLanguage == "ru" ? "Неверный формат времени начала (мм:сс)" : "Invalid start time (mm:ss)");
                return;
            }
            double maxDur = ActiveDurationUs;
            if (maxDur > 0 && parsedStart > maxDur) parsedStart = (long)maxDur;
            newStartUs = Math.Max(0, parsedStart);
        }

        if (endText is not null)
        {
            string trimmedEnd = endText.Trim();
            if (string.IsNullOrEmpty(trimmedEnd))
            {
                newDurationUs = 0;
            }
            else
            {
                if (!TryParseMarkerTimeUs(trimmedEnd, out long parsedEnd))
                {
                    ShowToast(Loc.CurrentLanguage == "ru" ? "Неверный формат времени конца (мм:сс)" : "Invalid end time (mm:ss)");
                    return;
                }
                if (parsedEnd <= newStartUs)
                {
                    ShowToast(Loc.CurrentLanguage == "ru" ? "Время конца должно быть больше начала" : "End time must be greater than start time");
                    return;
                }
                double maxDur = ActiveDurationUs;
                if (maxDur > 0 && parsedEnd > maxDur) parsedEnd = (long)maxDur;
                newDurationUs = Math.Max(0, parsedEnd - newStartUs);
            }
        }

        marker.TimeUs = newStartUs;
        marker.DurationUs = newDurationUs;
        marker.Note = (newNote ?? "").Trim();
        _editingMarkerId = null;
        MarkerStore.Save(_markersPath, _markers);
        _markersDirtyForEmbed = true;
        SyncTimelineMarkers();
        PopulateDrawerMarkers();
        _lastAnnotationRenderKey = "";
        UpdateVisibleAnnotations(ActivePositionUs);
        Root.Focus(FocusState.Programmatic);
    }

    private static string FormatMarkerEditTime(long us)
    {
        if (us < 0) us = 0;
        var ts = TimeSpan.FromMilliseconds(us / 1000.0);
        if (ts.TotalHours >= 1.0)
            return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds / 10:00}";
        return $"{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds / 10:00}";
    }

    private static bool TryParseMarkerTimeUs(string raw, out long us)
    {
        us = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim().Replace(',', '.');
        var parts = s.Split(':');
        if (parts.Length is < 1 or > 3) return false;

        double totalSec = 0;
        if (parts.Length == 1)
        {
            if (!double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out totalSec))
                return false;
        }
        else if (parts.Length == 2)
        {
            if (!int.TryParse(parts[0], out int mins) || mins < 0) return false;
            if (!double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double secs) || secs < 0)
                return false;
            totalSec = mins * 60.0 + secs;
        }
        else
        {
            if (!int.TryParse(parts[0], out int hrs) || hrs < 0) return false;
            if (!int.TryParse(parts[1], out int mins) || mins < 0) return false;
            if (!double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double secs) || secs < 0)
                return false;
            totalSec = hrs * 3600.0 + mins * 60.0 + secs;
        }

        if (!double.IsFinite(totalSec) || totalSec < 0) return false;
        us = (long)Math.Round(totalSec * 1_000_000.0);
        return true;
    }

    private void DeleteMarker(Marker marker)
    {
        if (_markersPath is null) return;
        if (_editingMarkerId == marker.Id) _editingMarkerId = null;
        _markers.Markers.RemoveAll(m => m.Id == marker.Id);
        MarkerStore.Save(_markersPath, _markers);
        _markersDirtyForEmbed = true;
        SyncTimelineMarkers();
        PopulateDrawerMarkers();
        ShowToast(Loc.T("drawer.marker_deleted"));
    }

    private static Color ColorOf(MarkerColor c) => c switch
    {
        MarkerColor.Red => Color.FromArgb(255, 255, 69, 58),
        MarkerColor.Orange => Color.FromArgb(255, 255, 159, 10),
        MarkerColor.Yellow => Color.FromArgb(255, 255, 214, 10),
        MarkerColor.Green => Color.FromArgb(255, 48, 209, 88),
        MarkerColor.Blue => Color.FromArgb(255, 10, 132, 255),
        MarkerColor.Purple => Color.FromArgb(255, 191, 90, 242),
        MarkerColor.Pink => Color.FromArgb(255, 255, 55, 95),
        _ => Color.FromArgb(255, 242, 242, 247),
    };

    private static string ColorName(MarkerColor c) => c switch
    {
        MarkerColor.Red => Loc.T("color.red"),
        MarkerColor.Orange => Loc.T("color.orange"),
        MarkerColor.Yellow => Loc.T("color.yellow"),
        MarkerColor.Green => Loc.T("color.green"),
        MarkerColor.Blue => Loc.T("color.blue"),
        MarkerColor.Purple => Loc.T("color.purple"),
        MarkerColor.Pink => Loc.T("color.pink"),
        _ => Loc.T("color.white"),
    };

    private void UpdateAlphaGlassBackdrop()
    {
        bool showGlass = _mediaOpen && !_checkerboard && (_isPhoto || (ActiveHasVideo && ActiveMediaInfo?.HasAlpha == true));
        AlphaGlassBackdrop.Visibility = showGlass ? Visibility.Visible : Visibility.Collapsed;
        if (showGlass && _hasAcrylicBackdrop)
            Root.Background = TransparentBrush;
        else
            Root.Background = _hasAcrylicBackdrop ? TransparentBrush : DarkWindowBrush;
    }

    // ====================== projectors ======================

    private void OnVideoContextOpening(object sender, object e)
    {
        VideoContextFlyout.Items.Clear();

        var projectorSub = new MenuFlyoutSubItem
        {
            Text = Loc.T("context.projector"),
            Icon = new FontIcon { Glyph = "\uE7F4" },
        };

        var displays = DisplayArea.FindAll();
        for (int i = 0; i < displays.Count; i++)
        {
            var d = displays[i];
            string key = ProjectorWindow.GetDisplayKey(d);
            string label = Loc.T("context.projector_monitor", i + 1, d.OuterBounds.Width, d.OuterBounds.Height)
                + (d.IsPrimary ? Loc.T("context.projector_primary") : "");
            var item = new ToggleMenuFlyoutItem
            {
                Text = label,
                IsChecked = _projectors.Any(p => p.DisplayKey == key),
            };
            var capturedDisplay = d;
            var capturedKey = key;
            item.Click += (_, _) => ToggleProjector(capturedDisplay, capturedKey);
            projectorSub.Items.Add(item);
        }

        if (_projectors.Count > 0)
        {
            projectorSub.Items.Add(new MenuFlyoutSeparator());
            var closeAll = new MenuFlyoutItem { Text = Loc.T("context.projector_close_all") };
            closeAll.Click += (_, _) => CloseAllProjectors();
            projectorSub.Items.Add(closeAll);
        }

        VideoContextFlyout.Items.Add(projectorSub);

        var lutSub = new MenuFlyoutSubItem
        {
            Text = Loc.T("context.lut"),
            Icon = new FontIcon { Glyph = "\uE790" },
        };

        var lutNone = new ToggleMenuFlyoutItem
        {
            Text = Loc.T("context.lut_none"),
            IsChecked = _activeLut is null,
        };
        lutNone.Click += (_, _) => SetActiveLut(null, isAuto: false, notify: true);
        lutSub.Items.Add(lutNone);
        lutSub.Items.Add(new MenuFlyoutSeparator());

        string autoTag = Loc.CurrentLanguage == "ru" ? "авто" : "auto";
        foreach (var (id, name) in LutEngine.BuiltInList)
        {
            bool isCurrent = string.Equals(_activeLut?.Id, id, StringComparison.OrdinalIgnoreCase);
            string lutId = id;
            var lutItem = new ToggleMenuFlyoutItem
            {
                Text = isCurrent && _activeLutIsAuto ? $"{name} ({autoTag})" : name,
                IsChecked = isCurrent,
            };
            lutItem.Click += (_, _) => SetActiveLut(LutEngine.GetBuiltIn(lutId), isAuto: false, notify: true);
            lutSub.Items.Add(lutItem);
        }

        if (_activeLut is not null && _activeLut.Id.StartsWith("custom:", StringComparison.Ordinal))
        {
            lutSub.Items.Add(new MenuFlyoutSeparator());
            var activeCustom = new ToggleMenuFlyoutItem
            {
                Text = _activeLut.Name,
                IsChecked = true,
            };
            var capturedLut = _activeLut;
            activeCustom.Click += (_, _) => SetActiveLut(capturedLut, isAuto: false, notify: true);
            lutSub.Items.Add(activeCustom);
        }

        lutSub.Items.Add(new MenuFlyoutSeparator());
        var loadCubeItem = new MenuFlyoutItem { Text = Loc.T("context.lut_load") };
        loadCubeItem.Click += (_, _) => _ = PickCustomLutAsync();
        lutSub.Items.Add(loadCubeItem);

        VideoContextFlyout.Items.Add(lutSub);

        if (!_isPhoto && ActiveHasVideo && ActiveMediaInfo is { AudioStreams: > 0 })
        {
            var waveformToggle = new ToggleMenuFlyoutItem
            {
                Text = Loc.T("context.audio_waveform"),
                IsChecked = _videoWaveformEnabled,
            };
            waveformToggle.Click += (_, _) => ToggleVideoWaveform();
            VideoContextFlyout.Items.Add(waveformToggle);
        }

        VideoContextFlyout.Items.Add(new MenuFlyoutSeparator());

        var infoItem = new MenuFlyoutItem { Text = Loc.T("context.file_info") };
        infoItem.Click += OnContextFileInfo;
        VideoContextFlyout.Items.Add(infoItem);

        var markersItem = new MenuFlyoutItem { Text = Loc.T("context.markers") };
        markersItem.Click += OnContextMarkers;
        VideoContextFlyout.Items.Add(markersItem);

        var subsItem = new MenuFlyoutItem { Text = Loc.T("drawer.tab.subtitles") };
        subsItem.Click += OnContextSubtitles;
        VideoContextFlyout.Items.Add(subsItem);
    }

    private async Task PickCustomLutAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            picker.FileTypeFilter.Add(".cube");
            picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;

            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            var lut = await Task.Run(() => LutEngine.LoadCube(file.Path));
            if (_closing) return;
            SetActiveLut(lut, isAuto: false, notify: true);
        }
        catch (Exception ex)
        {
            ShowError(Loc.T("context.lut_error", ex.Message));
        }
    }

    private void ToggleProjector(DisplayArea display, string displayKey)
    {
        var existing = _projectors.FirstOrDefault(p => p.DisplayKey == displayKey);
        if (existing is not null)
            existing.Close();
        else
            OpenProjector(display, displayKey);
    }

    private void OpenProjector(DisplayArea display, string displayKey)
    {
        EnsureRenderer();
        var win = new ProjectorWindow(display, displayKey, alwaysOnTop: true);
        _projectors.Add(win);
        win.ProjectorResized += (w, h) =>
        {
            if (win.ProjectorId > 0)
                _renderer?.ResizeProjector(win.ProjectorId, w, h);
        };
        win.Closed += (_, _) =>
        {
            if (win.ProjectorId > 0)
                _renderer?.RemoveProjector(win.ProjectorId);
            win.ProjectorId = -1;
            _projectors.Remove(win);
            DiagnosticsLog.Info("Projector", $"Closed {displayKey}");
        };

        win.Activate();
        DiagnosticsLog.Info("Projector", $"Opened {displayKey} ({display.OuterBounds.Width}x{display.OuterBounds.Height})");
        if (_renderer is not null)
        {
            win.ProjectorId = _renderer.AddProjector(win.Panel);
            int pw = Math.Max(1, (int)Math.Round(win.Panel.ActualWidth * win.Panel.CompositionScaleX));
            int ph = Math.Max(1, (int)Math.Round(win.Panel.ActualHeight * win.Panel.CompositionScaleY));
            if (pw > 1 && ph > 1 && win.ProjectorId > 0)
                _renderer.ResizeProjector(win.ProjectorId, pw, ph);
        }
    }

    private void CloseAllProjectors()
    {
        foreach (var p in _projectors.ToList())
            p.Close();
    }

    private void RestoreSavedProjectorsIfNeeded()
    {
        if (_projectorsRestored || !_settings.SaveProjectorsOnExit || _settings.SavedProjectorDisplays.Count == 0)
            return;
        _projectorsRestored = true;

        var displays = DisplayArea.FindAll();
        foreach (string savedKey in _settings.SavedProjectorDisplays.Distinct())
        {
            if (_projectors.Any(p => p.DisplayKey == savedKey)) continue;
            for (int i = 0; i < displays.Count; i++)
            {
                var d = displays[i];
                if (ProjectorWindow.GetDisplayKey(d) == savedKey)
                {
                    OpenProjector(d, savedKey);
                    break;
                }
            }
        }
    }

    // ====================== side drawer ======================

    private void OnContextFileInfo(object sender, RoutedEventArgs e) => OpenDrawer(DrawerTab.Info);
    private void OnContextMarkers(object sender, RoutedEventArgs e) => OpenDrawer(DrawerTab.Markers);
    private void OnContextSubtitles(object sender, RoutedEventArgs e) => OpenDrawer(DrawerTab.Subtitles);
    private void OnDrawerTabInfoClick(object sender, RoutedEventArgs e) => SwitchDrawerTab(DrawerTab.Info);
    private void OnDrawerTabMarkersClick(object sender, RoutedEventArgs e) => SwitchDrawerTab(DrawerTab.Markers);
    private void OnDrawerTabSubtitlesClick(object sender, RoutedEventArgs e) => SwitchDrawerTab(DrawerTab.Subtitles);
    private void OnDrawerCloseClick(object sender, RoutedEventArgs e)
    {
        CloseDrawer();
        Root.Focus(FocusState.Programmatic);
    }

    private void ToggleDrawer(DrawerTab? tab = null)
    {
        if (!_mediaOpen || _currentPath is null) return;
        if (_drawerOpen && (!tab.HasValue || tab.Value == _drawerTab))
            CloseDrawer();
        else
            OpenDrawer(tab ?? _drawerTab);
    }

    private void UpdateDrawerEdgeHandleVisibility()
    {
        bool show = _mediaOpen && !_drawerOpen;
        DrawerEdgeHandle.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        DrawerEdgeDragZone.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        DrawerEdgeHandle.IsHitTestVisible = show && _chromeVisible;
        if (show && _drawerEdgeHandleVisual is not null)
        {
            _drawerEdgeHandleVisual.Opacity = _chromeVisible ? 1f : 0f;
            _drawerEdgeHandleVisual.Properties.InsertVector3("Translation", new Vector3(_chromeVisible ? 0f : 8f, 0f, 0f));
        }
    }

    private void OnDrawerEdgeHandlePointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _pointerOverChrome = true;
        DrawerEdgeChevron.Opacity = 1.0;
        ShowChrome();
    }

    private void OnDrawerEdgeHandlePointerExited(object sender, PointerRoutedEventArgs e)
    {
        _pointerOverChrome = false;
        DrawerEdgeChevron.Opacity = 0.82;
        ScheduleHide();
    }

    private void OnDrawerEdgePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_mediaOpen || _drawerOpen) return;
        var pt = e.GetCurrentPoint(Root);
        if (!pt.Properties.IsLeftButtonPressed) return;
        if (sender is UIElement el)
            el.CapturePointer(e.Pointer);
        _drawerEdgePointerDown = true;
        _drawerEdgeDragging = false;
        _drawerEdgePointerId = e.Pointer.PointerId;
        _drawerEdgeStartX = pt.Position.X;
        _drawerEdgeDragProgress = 0;
        e.Handled = true;
    }

    private void OnDrawerEdgePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_drawerEdgePointerDown || e.Pointer.PointerId != _drawerEdgePointerId) return;
        double x = e.GetCurrentPoint(Root).Position.X;
        double dx = _drawerEdgeStartX - x;
        if (!_drawerEdgeDragging && dx > 6.0)
        {
            _drawerEdgeDragging = true;
            _drawerCollapseTimer.Stop();
            _drawerGen++;
            UpdateDrawerTabStyles();
            RefreshDrawerContent();
            SideDrawer.Visibility = Visibility.Visible;
            SideDrawer.IsHitTestVisible = false;
        }
        if (_drawerEdgeDragging)
        {
            double width = SideDrawer.Width > 0 ? SideDrawer.Width : 332.0;
            double progress = Math.Clamp(dx / width, 0.0, 1.0);
            _drawerEdgeDragProgress = progress;
            float tx = (float)((1.0 - progress) * (width + 16.0));
            float op = (float)Math.Clamp(progress * 1.35, 0.12, 1.0);
            if (_drawerVisual is not null)
            {
                _drawerVisual.StopAnimation("Translation.X");
                _drawerVisual.StopAnimation("Opacity");
                _drawerVisual.Properties.InsertVector3("Translation", new Vector3(tx, 0f, 0f));
                _drawerVisual.Opacity = op;
            }
            _drawerOpacity = (float)progress;
            _drawerAnimStart = _drawerOpacity;
            _drawerAnimTarget = _drawerOpacity;
            e.Handled = true;
        }
    }

    private void OnDrawerEdgePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_drawerEdgePointerDown || e.Pointer.PointerId != _drawerEdgePointerId) return;
        FinishDrawerEdgeDrag(sender as UIElement, e.Pointer, cancelled: false);
        e.Handled = true;
    }

    private void OnDrawerEdgePointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_drawerEdgePointerDown) return;
        FinishDrawerEdgeDrag(sender as UIElement, e.Pointer, cancelled: true);
    }

    private void FinishDrawerEdgeDrag(UIElement? source, Pointer pointer, bool cancelled)
    {
        bool wasDragging = _drawerEdgeDragging;
        double progress = _drawerEdgeDragProgress;
        _drawerEdgePointerDown = false;
        _drawerEdgeDragging = false;
        try { source?.ReleasePointerCapture(pointer); } catch { }

        if (!wasDragging)
        {
            if (!cancelled && ReferenceEquals(source, DrawerEdgeHandle))
                OpenDrawer(_drawerTab);
            return;
        }

        if (!cancelled && progress >= 0.20)
        {
            OpenDrawer(_drawerTab, fromCurrentDrag: true);
        }
        else
        {
            _drawerAnimStart = _drawerOpacity;
            _drawerAnimTarget = 0f;
            _drawerAnimStartTime = _animClock.Elapsed.TotalSeconds;
            if (_drawerVisual is not null)
            {
                AnimateScalar(_drawerVisual, "Translation.X", DrawerSlideOffset, 180);
                AnimateScalar(_drawerVisual, "Opacity", 0f, 160);
                _drawerCollapseTimer.Stop();
                _drawerCollapseTimer.Start();
            }
            else
            {
                SideDrawer.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void OpenDrawer(DrawerTab tab, bool fromCurrentDrag = false)
    {
        if (_currentPath is null) return;
        _drawerTab = tab;
        UpdateDrawerTabStyles();
        RefreshDrawerContent();

        _drawerCollapseTimer.Stop();
        _drawerGen++;

        bool wasOpen = _drawerOpen;
        _drawerOpen = true;
        UpdateDrawerEdgeHandleVisibility();
        SideDrawer.Visibility = Visibility.Visible;
        SideDrawer.IsHitTestVisible = true;

        _drawerAnimStart = _drawerOpacity;
        _drawerAnimTarget = 1f;
        _drawerAnimStartTime = _animClock.Elapsed.TotalSeconds;

        if (_drawerVisual is not null)
        {
            float? fromX = (wasOpen || fromCurrentDrag) ? null : DrawerSlideOffset;
            AnimateScalar(_drawerVisual, "Translation.X", 0f, fromCurrentDrag ? 180 : 220, fromX);
            AnimateScalar(_drawerVisual, "Opacity", 1f, fromCurrentDrag ? 160 : 200);
        }

        // Do not force hidden chrome back open; if chrome is visible, allow it to auto-hide normally.
        if (_chromeVisible)
            ScheduleHide();
    }

    private void CloseDrawer()
    {
        if (!_drawerOpen) return;
        _drawerOpen = false;
        _pointerOverDrawer = false;
        _editingMarkerId = null;
        _editingSubtitleIndex = -1;
        SideDrawer.IsHitTestVisible = false;
        UpdateDrawerEdgeHandleVisibility();

        int gen = ++_drawerGen;
        _drawerAnimStart = _drawerOpacity;
        _drawerAnimTarget = 0f;
        _drawerAnimStartTime = _animClock.Elapsed.TotalSeconds;

        if (_drawerVisual is not null)
        {
            AnimateScalar(_drawerVisual, "Translation.X", DrawerSlideOffset, 200);
            AnimateScalar(_drawerVisual, "Opacity", 0f, 180);
            _drawerCollapseTimer.Stop();
            _drawerCollapseTimer.Start();
        }
        else if (gen == _drawerGen)
        {
            SideDrawer.Visibility = Visibility.Collapsed;
        }

        ScheduleHide();
    }

    private void SwitchDrawerTab(DrawerTab tab)
    {
        if (_drawerTab == tab) return;
        _drawerTab = tab;
        _editingMarkerId = null;
        _editingSubtitleIndex = -1;
        UpdateDrawerTabStyles();
        RefreshDrawerContent();
    }

    private void UpdateDrawerTabStyles()
    {
        var activeBg = GetBrush("BadgeSurfaceBrush", Color.FromArgb(26, 255, 255, 255));
        var activeFg = GetBrush("PlayerText", Color.FromArgb(255, 244, 246, 250));
        var idleFg = GetBrush("PlayerTextSecondary", Color.FromArgb(255, 184, 192, 204));

        DrawerTabInfo.Background = _drawerTab == DrawerTab.Info ? activeBg : TransparentBrush;
        DrawerTabInfo.Foreground = _drawerTab == DrawerTab.Info ? activeFg : idleFg;
        DrawerTabMarkers.Background = _drawerTab == DrawerTab.Markers ? activeBg : TransparentBrush;
        DrawerTabMarkers.Foreground = _drawerTab == DrawerTab.Markers ? activeFg : idleFg;
        DrawerTabSubtitles.Background = _drawerTab == DrawerTab.Subtitles ? activeBg : TransparentBrush;
        DrawerTabSubtitles.Foreground = _drawerTab == DrawerTab.Subtitles ? activeFg : idleFg;

        DrawerInfoScroll.Visibility = _drawerTab == DrawerTab.Info ? Visibility.Visible : Visibility.Collapsed;
        DrawerMarkersView.Visibility = _drawerTab == DrawerTab.Markers ? Visibility.Visible : Visibility.Collapsed;
        DrawerSubtitlesView.Visibility = _drawerTab == DrawerTab.Subtitles ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshDrawerIfOpen()
    {
        if (_drawerOpen) RefreshDrawerContent();
    }

    private void RefreshDrawerSubtitlesIfOpen()
    {
        UpdateWhisperButtonLabel();
        if (_drawerOpen && _drawerTab == DrawerTab.Subtitles)
            PopulateDrawerSubtitles();
    }

    private void RefreshDrawerContent()
    {
        switch (_drawerTab)
        {
            case DrawerTab.Info:
                PopulateDrawerInfo();
                break;
            case DrawerTab.Markers:
                PopulateDrawerMarkers();
                break;
            case DrawerTab.Subtitles:
                PopulateDrawerSubtitles();
                break;
        }
    }

    private void PopulateDrawerInfo()
    {
        DrawerInfoGrid.Children.Clear();
        DrawerInfoGrid.RowDefinitions.Clear();
        DrawerInfoGrid.ColumnDefinitions.Clear();

        if (_currentPath is null) return;

        DrawerInfoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
        DrawerInfoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var labelBrush = GetBrush("PlayerTextDim", Color.FromArgb(255, 126, 135, 150));
        var valueBrush = GetBrush("PlayerText", Color.FromArgb(255, 244, 246, 250));

        int row = 0;
        void Add(string label, string value, bool mono = false)
        {
            DrawerInfoGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = label, Foreground = labelBrush, FontSize = 11.5 };
            var v = new TextBlock
            {
                Text = value,
                Foreground = valueBrush,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
            };
            if (mono)
            {
                v.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
                Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
            }
            Grid.SetRow(l, row); Grid.SetColumn(l, 0);
            Grid.SetRow(v, row); Grid.SetColumn(v, 1);
            DrawerInfoGrid.Children.Add(l);
            DrawerInfoGrid.Children.Add(v);
            row++;
        }

        Add(Loc.T("info.file"), System.IO.Path.GetFileName(_currentPath));
        Add(Loc.T("info.size"), _currentSize > 0 ? FormatSize(_currentSize) : "—");

        if (_isPhoto)
        {
            Add(Loc.T("info.type"), Loc.T("info.image"));
            Add(Loc.T("info.frame"), $"{_photoW} × {_photoH}", mono: true);
            if (_photoList.Count > 1) Add(Loc.T("info.in_folder"), Loc.T("info.in_folder_value", _photoIndex + 1, _photoList.Count));
        }
        else if (ActiveMediaInfo is { } info)
        {
            Add(Loc.T("info.container"), FriendlyFormat(info.Format));
            Add(Loc.T("info.codec"), info.HasVideo ? FriendlyCodec(info.Codec) : FormatAudioCodecBadge(info.AudioCodec));
            if (info.HasVideo)
            {
                Add(Loc.T("info.frame"), $"{info.Width} × {info.Height}" + (info.Rotation is 90 or 270 ? $" ({info.Rotation}°)" : ""), mono: true);
                Add(Loc.T("info.fps"), info.Fps > 0 ? $"{info.Fps:0.###} fps" : "—", mono: true);
                Add(Loc.T("info.bit_depth"), Loc.T("info.bit_depth_value", info.BitDepth) + (info.Interlaced ? Loc.T("info.interlaced") : ""));
                Add(Loc.T("info.alpha"), info.HasAlpha ? Loc.T("info.alpha_yes") : Loc.T("info.alpha_no"));
                Add(Loc.T("info.decoder"), info.HardwareDecode ? Loc.T("info.decoder_hw") : Loc.T("info.decoder_sw"));
                Add(Loc.T("info.color"), $"{ColorSpaceName(info.ColorSpace)}, {RangeName(info.ColorRange)}{TrcSuffix(info.ColorTrc)}");
                if (!string.IsNullOrWhiteSpace(info.CameraType))
                    Add(Loc.CurrentLanguage == "ru" ? "Камера" : "Camera", info.CameraType);
            }
            else
            {
                if (info.AudioSampleRate > 0) Add(Loc.T("info.sample_rate"), $"{info.AudioSampleRate / 1000.0:0.###} kHz", mono: true);
                if (info.AudioChannels > 0) Add(Loc.T("info.channels"), Loc.T("tracks.channels_short", info.AudioChannels));
            }
            Add(Loc.T("info.audio"), info.AudioStreams > 0 ? Loc.T("info.audio_tracks_count", info.AudioStreams) : Loc.T("info.audio_none"));
            Add(Loc.T("info.duration"), FormatClock(info.DurationUs), mono: true);
            if (_currentSize > 0 && info.DurationUs > 0)
            {
                double kbps = (_currentSize * 8.0) / (info.DurationUs / 1_000_000.0) / 1000.0;
                string bitrateText = kbps >= 1000.0 ? $"{kbps / 1000.0:0.##} Mbps" : $"{kbps:0} kbps";
                Add(Loc.T("info.bitrate"), bitrateText, mono: true);
            }
        }

        if (_activeLut is not null)
        {
            string autoTag = Loc.CurrentLanguage == "ru" ? "авто" : "auto";
            Add(Loc.T("info.lut"), _activeLutIsAuto ? $"{_activeLut.Name} ({autoTag})" : _activeLut.Name);
        }

        // Path row with copy button
        DrawerInfoGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var pathLabel = new TextBlock { Text = Loc.T("info.path"), Foreground = labelBrush, FontSize = 11.5 };
        var pathRow = new Grid { ColumnSpacing = 4 };
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var pathValue = new TextBlock
        {
            Text = _currentPath,
            Foreground = GetBrush("PlayerTextSecondary", Color.FromArgb(255, 184, 192, 204)),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var copyBtn = new Button
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(13),
            Style = (Style)Application.Current.Resources["GlassIconButtonStyle"],
            VerticalAlignment = VerticalAlignment.Top,
            Content = new FontIcon { Glyph = CopyGlyph, FontSize = 11, Foreground = valueBrush },
        };
        ToolTipService.SetToolTip(copyBtn, Loc.T("app.copy_path"));
        string fullPath = _currentPath;
        copyBtn.Click += (_, _) =>
        {
            var pkg = new DataPackage();
            pkg.SetText(fullPath);
            Clipboard.SetContent(pkg);
            ShowToast(Loc.T("toast.path_copied"));
        };

        Grid.SetColumn(pathValue, 0);
        Grid.SetColumn(copyBtn, 1);
        pathRow.Children.Add(pathValue);
        pathRow.Children.Add(copyBtn);

        Grid.SetRow(pathLabel, row); Grid.SetColumn(pathLabel, 0);
        Grid.SetRow(pathRow, row); Grid.SetColumn(pathRow, 1);
        DrawerInfoGrid.Children.Add(pathLabel);
        DrawerInfoGrid.Children.Add(pathRow);
        row++;

        var metaHost = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        DrawerInfoGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(metaHost, row);
        Grid.SetColumn(metaHost, 0);
        Grid.SetColumnSpan(metaHost, 2);
        DrawerInfoGrid.Children.Add(metaHost);

        MediaMetadataKind metaKind = _isPhoto
            ? MediaMetadataKind.Image
            : (ActiveHasVideo ? MediaMetadataKind.Video : MediaMetadataKind.Audio);
        _ = PopulateDrawerMetadataAsync(fullPath, metaKind, metaHost);
    }

    private async Task PopulateDrawerMetadataAsync(string path, MediaMetadataKind kind, StackPanel host)
    {
        var meta = await MediaMetadataService.LoadAsync(path, kind);
        if (_closing || !string.Equals(_currentPath, path, StringComparison.OrdinalIgnoreCase))
            return;

        host.Children.Clear();

        var dimBrush = GetBrush("PlayerTextDim", Color.FromArgb(255, 126, 135, 150));
        var valueBrush = GetBrush("PlayerText", Color.FromArgb(255, 244, 246, 250));
        var starActiveBrush = new SolidColorBrush(Color.FromArgb(255, 0xF5, 0xC5, 0x42));
        var starIdleBrush = new SolidColorBrush(Color.FromArgb(120, 0x8E, 0x97, 0xA6));

        host.Children.Add(new Border
        {
            Height = 1,
            Background = new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)),
            Margin = new Thickness(0, 0, 0, 2),
        });

        host.Children.Add(new TextBlock
        {
            Text = Loc.T("info.metadata_section"),
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            CharacterSpacing = 60,
            Foreground = dimBrush,
        });

        // Rating row (1..5 interactive stars)
        int currentStars = meta.RatingStars;
        var starRow = new Grid { ColumnSpacing = 6 };
        starRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        starRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        starRow.Children.Add(new TextBlock
        {
            Text = Loc.T("info.rating"),
            Foreground = dimBrush,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var starsPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var starIcons = new FontIcon[5];
        void RefreshStars()
        {
            for (int i = 0; i < 5; i++)
            {
                bool filled = i < currentStars;
                starIcons[i].Glyph = filled ? "\uE735" : "\uE734";
                starIcons[i].Foreground = filled ? starActiveBrush : starIdleBrush;
            }
        }

        var titleBox = new TextBox
        {
            Text = meta.Title,
            PlaceholderText = Loc.T("info.title_placeholder"),
            FontSize = 12,
            MinHeight = 30,
            Padding = new Thickness(8, 5, 8, 5),
            CornerRadius = new CornerRadius(8),
            IsEnabled = meta.CanEdit,
        };
        ApplyMonochromeResources(titleBox.Resources);

        var artistBox = new TextBox
        {
            Text = meta.Artist,
            PlaceholderText = Loc.T("info.artist_placeholder"),
            FontSize = 12,
            MinHeight = 30,
            Padding = new Thickness(8, 5, 8, 5),
            CornerRadius = new CornerRadius(8),
            IsEnabled = meta.CanEdit,
        };
        ApplyMonochromeResources(artistBox.Resources);

        async Task SaveMetaAsync()
        {
            if (!meta.CanEdit) return;
            var (ok, err) = await MediaMetadataService.SaveAsync(path, kind, currentStars, titleBox.Text, artistBox.Text);
            if (_closing) return;
            if (ok)
                ShowToast(Loc.T("info.meta_saved"));
            else
                ShowToast(Loc.T("info.meta_save_failed"));
        }

        for (int i = 0; i < 5; i++)
        {
            int starVal = i + 1;
            var icon = new FontIcon { FontSize = 15 };
            starIcons[i] = icon;
            var btn = new Button
            {
                Width = 26,
                Height = 26,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                Background = TransparentBrush,
                BorderThickness = new Thickness(0),
                Content = icon,
                IsEnabled = meta.CanEdit,
            };
            btn.Click += (_, _) =>
            {
                currentStars = currentStars == starVal ? 0 : starVal;
                RefreshStars();
                _ = SaveMetaAsync();
            };
            starsPanel.Children.Add(btn);
        }
        RefreshStars();
        Grid.SetColumn(starsPanel, 1);
        starRow.Children.Add(starsPanel);
        host.Children.Add(starRow);

        // Editable Title
        var titleRow = new Grid { ColumnSpacing = 6 };
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.Children.Add(new TextBlock
        {
            Text = Loc.T("info.title"),
            Foreground = dimBrush,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetColumn(titleBox, 1);
        titleRow.Children.Add(titleBox);
        host.Children.Add(titleRow);

        // Editable Artist / Author
        var artistRow = new Grid { ColumnSpacing = 6 };
        artistRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        artistRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        artistRow.Children.Add(new TextBlock
        {
            Text = Loc.T("info.artist"),
            Foreground = dimBrush,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetColumn(artistBox, 1);
        artistRow.Children.Add(artistBox);
        host.Children.Add(artistRow);

        if (meta.CanEdit)
        {
            var saveBtn = new Button
            {
                Content = Loc.T("info.save_meta"),
                HorizontalAlignment = HorizontalAlignment.Right,
                Padding = new Thickness(12, 5, 12, 5),
                CornerRadius = new CornerRadius(12),
                FontSize = 11.5,
                Style = (Style)Application.Current.Resources["GlassPillButtonStyle"],
            };
            saveBtn.Click += (_, _) => _ = SaveMetaAsync();
            host.Children.Add(saveBtn);
        }

        // Additional read-only tags
        void AddExtra(string label, string val)
        {
            if (string.IsNullOrWhiteSpace(val)) return;
            var g = new Grid { ColumnSpacing = 6 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(new TextBlock { Text = label, Foreground = dimBrush, FontSize = 11.5 });
            var tb = new TextBlock { Text = val, Foreground = valueBrush, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(tb, 1);
            g.Children.Add(tb);
            host.Children.Add(g);
        }

        AddExtra(Loc.T("info.album"), meta.Album);
        if (meta.Year > 0) AddExtra(Loc.T("info.year"), meta.Year.ToString());
        AddExtra(Loc.T("info.genre"), meta.Genre);
        AddExtra(Loc.T("info.camera"), meta.CameraModel);
        if (meta.DateTaken.HasValue) AddExtra(Loc.T("info.date_taken"), meta.DateTaken.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));
        if (meta.CreatedTime.HasValue) AddExtra(Loc.T("info.created"), meta.CreatedTime.Value.ToString("yyyy-MM-dd HH:mm"));
        if (meta.ModifiedTime.HasValue) AddExtra(Loc.T("info.modified"), meta.ModifiedTime.Value.ToString("yyyy-MM-dd HH:mm"));
    }

    private void PopulateDrawerMarkers()
    {
        DrawerMarkersList.Children.Clear();

        bool canAdd = HasActiveMedia && !_isPhoto && _markersPath is not null;
        MarkerInputRow.Visibility = canAdd ? Visibility.Visible : Visibility.Collapsed;
        DrawerMarkerAddBar.Visibility = canAdd ? Visibility.Visible : Visibility.Collapsed;
        DrawerMarkerAddHint.Visibility = canAdd ? Visibility.Collapsed : Visibility.Visible;
        if (!canAdd)
        {
            DrawerMarkerAddHint.Text = Loc.T("drawer.marker_video_only");
            return;
        }

        if (_editingMarkerId is not null && !_markers.Markers.Any(m => m.Id == _editingMarkerId))
            _editingMarkerId = null;

        if (_markers.Markers.Count == 0)
        {
            DrawerMarkersList.Children.Add(new TextBlock
            {
                Text = Loc.T("drawer.marker_empty"),
                FontSize = 12,
                Foreground = GetBrush("PlayerTextDim", Color.FromArgb(255, 126, 135, 150)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 8, 4, 0),
            });
            return;
        }

        var rowStyle = (Style)Application.Current.Resources["RecentRowButtonStyle"];
        var iconBtnStyle = (Style)Application.Current.Resources["GlassIconButtonStyle"];
        var tabBtnStyle = (Style)Application.Current.Resources["DrawerTabButtonStyle"];
        var dimBrush = GetBrush("PlayerTextDim", Color.FromArgb(255, 126, 135, 150));
        var playerTextBrush = GetBrush("PlayerText", Color.FromArgb(255, 244, 246, 250));

        foreach (var marker in _markers.Markers.OrderBy(m => m.TimeUs).ToList())
        {
            var m = marker;
            bool isEditing = _editingMarkerId == m.Id;

            var card = new Border
            {
                Background = MarkerCardBgBrush,
                BorderBrush = MarkerCardBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(6, 5, 5, 6),
            };

            var cardStack = new StackPanel { Spacing = 4 };

            var header = new Grid { ColumnSpacing = 2 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var jumpBtn = new Button
            {
                Style = rowStyle,
                Padding = new Thickness(6, 4, 6, 4),
                CornerRadius = new CornerRadius(7),
            };
            var inner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            inner.Children.Add(new Ellipse
            {
                Width = 9,
                Height = 9,
                Fill = new SolidColorBrush(ColorOf(m.Color)),
                VerticalAlignment = VerticalAlignment.Center,
            });
            var markerTime = new TextBlock
            {
                Text = m.DurationUs > 0
                    ? $"{FormatClock(m.TimeUs)} → {FormatClock(m.TimeUs + m.DurationUs)}"
                    : FormatClock(m.TimeUs),
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = playerTextBrush,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Typography.SetNumeralAlignment(markerTime, FontNumeralAlignment.Tabular);
            inner.Children.Add(markerTime);

            if (m.Annotations is { Count: > 0 })
            {
                inner.Children.Add(new FontIcon
                {
                    Glyph = "\uE70F",
                    FontSize = 10,
                    Foreground = new SolidColorBrush(ColorOf(m.Color)),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }

            if (string.IsNullOrWhiteSpace(m.Note) && !isEditing)
            {
                inner.Children.Add(new TextBlock
                {
                    Text = Capitalize(ColorName(m.Color)),
                    FontSize = 11.5,
                    Foreground = dimBrush,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }

            jumpBtn.Content = inner;
            jumpBtn.Click += (_, _) => DoSeek(m.TimeUs);

            var editBtn = new Button
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Style = iconBtnStyle,
                VerticalAlignment = VerticalAlignment.Center,
                Content = new FontIcon { Glyph = EditGlyph, FontSize = 11, Foreground = dimBrush },
            };
            ToolTipService.SetToolTip(editBtn, Loc.T("app.edit"));
            editBtn.Click += (_, _) =>
            {
                _editingMarkerId = isEditing ? null : m.Id;
                PopulateDrawerMarkers();
                if (isEditing) Root.Focus(FocusState.Programmatic);
            };

            var delBtn = new Button
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Style = iconBtnStyle,
                VerticalAlignment = VerticalAlignment.Center,
                Content = new FontIcon { Glyph = CloseGlyph, FontSize = 10, Foreground = dimBrush },
            };
            ToolTipService.SetToolTip(delBtn, Loc.T("app.delete"));
            delBtn.Click += (_, _) => DeleteMarker(m);

            Grid.SetColumn(jumpBtn, 0);
            Grid.SetColumn(editBtn, 1);
            Grid.SetColumn(delBtn, 2);
            header.Children.Add(jumpBtn);
            header.Children.Add(editBtn);
            header.Children.Add(delBtn);
            cardStack.Children.Add(header);

            if (isEditing)
            {
                var selBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x47, 0x55, 0x69));
                var timeRow = new Grid { ColumnSpacing = 6, Margin = new Thickness(4, 2, 2, 0) };
                timeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                timeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                timeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var startBox = new TextBox
                {
                    Text = FormatMarkerEditTime(m.TimeUs),
                    PlaceholderText = Loc.CurrentLanguage == "ru" ? "Начало" : "Start",
                    FontSize = 11.5,
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(7, 4, 7, 4),
                    MinHeight = 28,
                    Background = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
                    Foreground = playerTextBrush,
                    SelectionHighlightColor = selBrush,
                };
                ApplyMonochromeResources(startBox.Resources);

                var arrowSep = new TextBlock
                {
                    Text = "→",
                    FontSize = 12,
                    Foreground = dimBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                };

                var endBox = new TextBox
                {
                    Text = m.DurationUs > 0 ? FormatMarkerEditTime(m.TimeUs + m.DurationUs) : "",
                    PlaceholderText = Loc.CurrentLanguage == "ru" ? "Конец (опц.)" : "End (opt.)",
                    FontSize = 11.5,
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(7, 4, 7, 4),
                    MinHeight = 28,
                    Background = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
                    Foreground = playerTextBrush,
                    SelectionHighlightColor = selBrush,
                };
                ApplyMonochromeResources(endBox.Resources);

                Grid.SetColumn(startBox, 0);
                Grid.SetColumn(arrowSep, 1);
                Grid.SetColumn(endBox, 2);
                timeRow.Children.Add(startBox);
                timeRow.Children.Add(arrowSep);
                timeRow.Children.Add(endBox);
                cardStack.Children.Add(timeRow);

                var editBox = new TextBox
                {
                    Text = m.Note ?? "",
                    PlaceholderText = Loc.T("drawer.marker_edit_placeholder"),
                    FontSize = 12,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(8, 5, 8, 5),
                    MinHeight = 30,
                    MaxHeight = 136,
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap,
                    IsSpellCheckEnabled = false,
                    Background = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
                    Foreground = playerTextBrush,
                    SelectionHighlightColor = selBrush,
                    Margin = new Thickness(4, 0, 2, 0),
                };
                ScrollViewer.SetVerticalScrollBarVisibility(editBox, ScrollBarVisibility.Auto);
                ConfigureMultilineTextBox(editBox);
                ApplyMonochromeResources(editBox.Resources);
                editBox.PreviewKeyDown += (_, ke) =>
                {
                    if (ke.Key == VirtualKey.Enter)
                    {
                        bool shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
                            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                        if (shift) return;
                        ke.Handled = true;
                        SaveMarkerEdits(m, editBox.Text, startBox.Text, endBox.Text);
                    }
                };
                editBox.Loaded += (_, _) =>
                {
                    editBox.Focus(FocusState.Programmatic);
                    editBox.SelectionStart = editBox.Text.Length;
                };

                var btnRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 2, 2, 0),
                };
                if (ActiveHasVideo)
                {
                    var drawEditBtn = new Button
                    {
                        Content = new FontIcon { Glyph = "\uE70F", FontSize = 11.5, Foreground = playerTextBrush },
                        Style = tabBtnStyle,
                        Background = SpeedPresetIdleBg,
                        Padding = new Thickness(8, 4, 8, 4),
                        CornerRadius = new CornerRadius(7),
                    };
                    ToolTipService.SetToolTip(drawEditBtn, Loc.CurrentLanguage == "ru" ? "Изменить выделение на экране" : "Edit on-screen shapes");
                    drawEditBtn.Click += (_, _) => EnterAnnotationModeForMarker(m);
                    btnRow.Children.Add(drawEditBtn);
                }
                var saveBtn = new Button
                {
                    Content = Loc.T("app.save"),
                    Style = tabBtnStyle,
                    Background = SpeedPresetActiveBg,
                    Foreground = SpeedPresetActiveFg,
                    Padding = new Thickness(10, 4, 10, 4),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    CornerRadius = new CornerRadius(7),
                };
                saveBtn.Click += (_, _) => SaveMarkerEdits(m, editBox.Text, startBox.Text, endBox.Text);

                var cancelBtn = new Button
                {
                    Content = Loc.T("app.cancel"),
                    Style = tabBtnStyle,
                    Background = SpeedPresetIdleBg,
                    Foreground = SpeedPresetIdleFg,
                    Padding = new Thickness(10, 4, 10, 4),
                    FontSize = 11.5,
                    CornerRadius = new CornerRadius(7),
                };
                cancelBtn.Click += (_, _) =>
                {
                    _editingMarkerId = null;
                    PopulateDrawerMarkers();
                    Root.Focus(FocusState.Programmatic);
                };

                btnRow.Children.Add(cancelBtn);
                btnRow.Children.Add(saveBtn);

                cardStack.Children.Add(editBox);
                cardStack.Children.Add(btnRow);
            }
            else if (!string.IsNullOrWhiteSpace(m.Note))
            {
                var rtb = BuildNoteRichTextBlock(m.Note);
                rtb.Margin = new Thickness(6, 0, 4, 2);
                cardStack.Children.Add(rtb);
            }

            card.Child = cardStack;
            DrawerMarkersList.Children.Add(card);
        }
    }

    private RichTextBlock BuildNoteRichTextBlock(string note)
    {
        var rtb = new RichTextBlock
        {
            FontSize = 12,
            Foreground = MarkerNoteTextBrush,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = false,
            LineHeight = 17,
        };

        var para = new Paragraph();
        int cursor = 0;

        foreach (Match match in UrlRegex.Matches(note))
        {
            if (match.Index > cursor)
                para.Inlines.Add(new Run { Text = note.Substring(cursor, match.Index - cursor) });

            string raw = match.Value;
            string trailing = "";
            while (raw.Length > 0 && raw[^1] is '.' or ',' or ')' or ';')
            {
                trailing = raw[^1] + trailing;
                raw = raw[..^1];
            }

            if (raw.Length > 0)
            {
                string target = raw.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                    ? "https://" + raw
                    : raw;

                var link = new Hyperlink
                {
                    Foreground = MarkerLinkBrush,
                    UnderlineStyle = UnderlineStyle.Single,
                };
                link.Inlines.Add(new Run { Text = raw });
                link.Click += (_, _) => OpenExternalUrl(target);
                para.Inlines.Add(link);
            }

            if (trailing.Length > 0)
                para.Inlines.Add(new Run { Text = trailing });

            cursor = match.Index + match.Length;
        }

        if (cursor < note.Length)
            para.Inlines.Add(new Run { Text = note[cursor..] });

        rtb.Blocks.Add(para);
        return rtb;
    }

    private void OpenExternalUrl(string url)
    {
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast(Loc.T("toast.link_open_error", ex.Message));
        }
    }

    private static string Capitalize(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s[1..];

    // ====================== subtitles tab & whisper ======================

    private void InitWhisperControls()
    {
        WhisperModelCombo.Items.Clear();
        WhisperModelCombo.Items.Add(Loc.T("subs.model.light"));
        WhisperModelCombo.Items.Add(Loc.T("subs.model.medium"));
        WhisperModelCombo.Items.Add(Loc.T("subs.model.large"));
        WhisperModelCombo.SelectedIndex = 0;

        WhisperLangCombo.Items.Clear();
        for (int i = 0; i < WhisperService.Languages.Count; i++)
        {
            var (code, name) = WhisperService.Languages[i];
            WhisperLangCombo.Items.Add(i == 0 && code == "auto" ? Loc.T("subs.lang.auto") : name);
        }
        WhisperLangCombo.SelectedIndex = 0;
        UpdateWhisperButtonLabel();
    }

    private void UpdateWhisperLocalizedLabels()
    {
        if (WhisperModelCombo.Items.Count == 3)
        {
            int selModel = WhisperModelCombo.SelectedIndex;
            WhisperModelCombo.Items[0] = Loc.T("subs.model.light");
            WhisperModelCombo.Items[1] = Loc.T("subs.model.medium");
            WhisperModelCombo.Items[2] = Loc.T("subs.model.large");
            WhisperModelCombo.SelectedIndex = selModel >= 0 ? selModel : 0;
        }

        if (WhisperLangCombo.Items.Count > 0)
        {
            int selLang = WhisperLangCombo.SelectedIndex;
            WhisperLangCombo.Items[0] = Loc.T("subs.lang.auto");
            WhisperLangCombo.SelectedIndex = selLang >= 0 ? selLang : 0;
        }
    }

    private void UpdateWhisperButtonLabel()
    {
        LoadSubtitleFileButton.IsEnabled = !_isPhoto && _player is not null;
        if (_whisperCts is not null)
        {
            WhisperActionButton.Content = Loc.T("subs.cancel");
            return;
        }

        bool hasAnySubs = _editableSubtitles.Count > 0 || _sidecarSubtitles.Count > 0;
        WhisperActionButton.Content = hasAnySubs ? Loc.T("subs.retranscribe") : Loc.T("subs.transcribe");
        WhisperActionButton.IsEnabled = !_isPhoto && _currentPath is not null && (_player?.Info.AudioStreams ?? 0) > 0;
    }

    private void OnSubtitleSearchChanged(object sender, TextChangedEventArgs e)
    {
        _subtitleSearchQuery = SubtitleSearchInput.Text.Trim();
        _editingSubtitleIndex = -1;
        if (_drawerOpen && _drawerTab == DrawerTab.Subtitles)
            PopulateDrawerSubtitles();
    }

    private void PopulateDrawerSubtitles()
    {
        DrawerSubtitlesList.Children.Clear();
        _renderedSubtitleCards.Clear();

        WhisperBox.Visibility = _isPhoto ? Visibility.Collapsed : Visibility.Visible;
        UpdateWhisperButtonLabel();

        if (_editingSubtitleIndex >= _editableSubtitles.Count)
            _editingSubtitleIndex = -1;

        var dimBrush = GetBrush("PlayerTextDim", Color.FromArgb(255, 126, 135, 150));
        var playerTextBrush = GetBrush("PlayerText", Color.FromArgb(255, 244, 246, 250));
        var tabBtnStyle = (Style)Application.Current.Resources["DrawerTabButtonStyle"];

        if (_editableSubtitles.Count == 0)
        {
            DrawerSubtitlesList.Children.Add(new TextBlock
            {
                Text = Loc.T("subs.empty"),
                FontSize = 12,
                Foreground = dimBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 8, 4, 0),
            });
            return;
        }

        string query = _subtitleSearchQuery;
        bool hasQuery = query.Length > 0;
        int matched = 0;

        for (int i = 0; i < _editableSubtitles.Count; i++)
        {
            var ev = _editableSubtitles[i];
            if (hasQuery && !ev.Text.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;

            matched++;
            int idx = i;
            bool isEditing = _editingSubtitleIndex == idx;
            bool isActive = _activeSubtitleIndex == idx;

            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 7, 9, 7),
                Background = isActive ? SubtitleCardActiveBgBrush : SubtitleCardBgBrush,
                BorderBrush = isActive ? SubtitleCardActiveBorderBrush : SubtitleCardBorderBrush,
                BorderThickness = new Thickness(1),
            };

            var stack = new StackPanel { Spacing = 3 };

            var timeText = new TextBlock
            {
                Text = FormatClock(ev.StartUs),
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = dimBrush,
            };
            Typography.SetNumeralAlignment(timeText, FontNumeralAlignment.Tabular);
            stack.Children.Add(timeText);

            if (isEditing)
            {
                var editBox = new TextBox
                {
                    Text = ev.Text,
                    FontSize = 12,
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(8, 5, 8, 5),
                    MinHeight = 32,
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap,
                    Background = SubtitleEditBgBrush,
                    BorderBrush = SubtitleEditBorderBrush,
                    Foreground = playerTextBrush,
                };
                ConfigureMultilineTextBox(editBox);
                ApplyMonochromeResources(editBox.Resources);
                editBox.Tapped += (_, te) => te.Handled = true;
                editBox.DoubleTapped += (_, dte) => dte.Handled = true;
                editBox.KeyDown += (_, ke) =>
                {
                    if (ke.Key == VirtualKey.Enter)
                    {
                        bool shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
                            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                        if (!shift)
                        {
                            ke.Handled = true;
                            SaveSubtitleEdit(idx, editBox.Text);
                        }
                    }
                };
                editBox.Loaded += (_, _) =>
                {
                    editBox.Focus(FocusState.Programmatic);
                    editBox.SelectionStart = editBox.Text.Length;
                };

                var btnRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 3, 0, 0),
                };
                var cancelBtn = new Button
                {
                    Content = Loc.T("app.cancel"),
                    Style = tabBtnStyle,
                    Background = SpeedPresetIdleBg,
                    Foreground = SpeedPresetIdleFg,
                    Padding = new Thickness(10, 4, 10, 4),
                    FontSize = 11.5,
                    CornerRadius = new CornerRadius(7),
                };
                cancelBtn.Tapped += (_, te) => te.Handled = true;
                cancelBtn.Click += (_, _) =>
                {
                    _editingSubtitleIndex = -1;
                    PopulateDrawerSubtitles();
                    Root.Focus(FocusState.Programmatic);
                };

                var saveBtn = new Button
                {
                    Content = Loc.T("app.save"),
                    Style = tabBtnStyle,
                    Background = SpeedPresetActiveBg,
                    Foreground = SpeedPresetActiveFg,
                    Padding = new Thickness(10, 4, 10, 4),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    CornerRadius = new CornerRadius(7),
                };
                saveBtn.Tapped += (_, te) => te.Handled = true;
                saveBtn.Click += (_, _) => SaveSubtitleEdit(idx, editBox.Text);

                btnRow.Children.Add(cancelBtn);
                btnRow.Children.Add(saveBtn);

                stack.Children.Add(editBox);
                stack.Children.Add(btnRow);
            }
            else
            {
                var body = new TextBlock
                {
                    Text = ev.Text,
                    FontSize = 12.5,
                    Foreground = SubtitleBodyTextBrush,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 17.5,
                };
                stack.Children.Add(body);

                card.Tapped += (_, _) =>
                {
                    if (_editingSubtitleIndex == idx) return;
                    DoSeek(ev.StartUs);
                };
                card.DoubleTapped += (_, de) =>
                {
                    de.Handled = true;
                    _editingSubtitleIndex = idx;
                    PopulateDrawerSubtitles();
                };

                var menu = new MenuFlyout();
                var copyText = new MenuFlyoutItem { Text = Loc.T("subs.copyText") };
                copyText.Click += (_, _) => CopyTextWithToast(ev.Text, Loc.T("subs.copied"));
                var copyWithTime = new MenuFlyoutItem { Text = Loc.T("subs.copyWithTime") };
                copyWithTime.Click += (_, _) => CopyTextWithToast($"{FormatClock(ev.StartUs)} {ev.Text}", Loc.T("subs.copied"));
                var editItem = new MenuFlyoutItem { Text = Loc.T("subs.edit") };
                editItem.Click += (_, _) =>
                {
                    _editingSubtitleIndex = idx;
                    PopulateDrawerSubtitles();
                };
                var jumpItem = new MenuFlyoutItem { Text = Loc.T("subs.jump") };
                jumpItem.Click += (_, _) => DoSeek(ev.StartUs);

                menu.Items.Add(copyText);
                menu.Items.Add(copyWithTime);
                menu.Items.Add(new MenuFlyoutSeparator());
                menu.Items.Add(editItem);
                menu.Items.Add(jumpItem);
                card.ContextFlyout = menu;
            }

            card.Child = stack;
            _renderedSubtitleCards.Add((idx, card));
            DrawerSubtitlesList.Children.Add(card);
        }

        if (matched == 0)
        {
            DrawerSubtitlesList.Children.Add(new TextBlock
            {
                Text = Loc.T("subs.noMatches"),
                FontSize = 12,
                Foreground = dimBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 8, 4, 0),
            });
        }
    }

    private void SaveSubtitleEdit(int index, string newText)
    {
        if (index < 0 || index >= _editableSubtitles.Count)
        {
            _editingSubtitleIndex = -1;
            PopulateDrawerSubtitles();
            return;
        }

        string cleaned = (newText ?? "").Replace("\r\n", "\n", StringComparison.Ordinal)
                                        .Replace('\r', '\n')
                                        .Trim();
        _editingSubtitleIndex = -1;

        if (cleaned.Length > 0)
        {
            _editableSubtitles[index] = _editableSubtitles[index] with { Text = cleaned };
            _sidecarSubtitles = new List<SubtitleEvent>(_editableSubtitles);
            _useSidecarSubtitles = true;
            _subtitleOverlayVisible = true;

            if (_currentPath is not null)
            {
                try
                {
                    SubtitleStore.SaveSrt(SubtitleStore.GetSidecarPath(_currentPath), _editableSubtitles);
                    ShowToast(Loc.T("subs.saved"));
                }
                catch (Exception ex)
                {
                    ShowError(ex.Message);
                }
            }
            UpdateTrackIndicators();
        }

        _activeSubtitleIndex = -1;
        PopulateDrawerSubtitles();
        UpdateSubtitle(_player?.PositionUs ?? 0);
        Root.Focus(FocusState.Programmatic);
    }

    private void CopyTextWithToast(string text, string toastMessage)
    {
        try
        {
            var pkg = new DataPackage();
            pkg.SetText(text);
            Clipboard.SetContent(pkg);
            ShowToast(toastMessage);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void OnWhisperActionClick(object sender, RoutedEventArgs e)
    {
        if (_whisperCts is not null)
        {
            _whisperCts.Cancel();
            WhisperActionButton.IsEnabled = false;
            return;
        }

        _ = RunWhisperTranscriptionAsync();
    }

    private void CancelWhisperTranscription()
    {
        var cts = _whisperCts;
        _whisperCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }

        WhisperProgressPanel.Visibility = Visibility.Collapsed;
        WhisperModelCombo.IsEnabled = true;
        WhisperLangCombo.IsEnabled = true;
        WhisperActionButton.IsEnabled = true;
        UpdateWhisperButtonLabel();
    }

    private async Task RunWhisperTranscriptionAsync()
    {
        if (_currentPath is null || _isPhoto) return;
        if ((_player?.Info.AudioStreams ?? 0) <= 0)
        {
            ShowToast(Loc.T("tracks.no_audio"));
            return;
        }

        string mediaPath = _currentPath;
        var model = WhisperModelCombo.SelectedIndex switch
        {
            1 => WhisperModelKind.Medium,
            2 => WhisperModelKind.Large,
            _ => WhisperModelKind.Light,
        };
        int langIdx = WhisperLangCombo.SelectedIndex;
        string langCode = langIdx >= 0 && langIdx < WhisperService.Languages.Count
            ? WhisperService.Languages[langIdx].Code
            : "auto";

        var cts = new CancellationTokenSource();
        _whisperCts = cts;

        WhisperModelCombo.IsEnabled = false;
        WhisperLangCombo.IsEnabled = false;
        WhisperActionButton.IsEnabled = true;
        WhisperActionButton.Content = Loc.T("subs.cancel");
        WhisperProgressBar.Value = 0;
        WhisperStatusText.Text = Loc.T("subs.extracting");
        WhisperProgressPanel.Visibility = Visibility.Visible;

        var progress = new Progress<WhisperProgress>(p =>
        {
            if (_closing || !ReferenceEquals(_whisperCts, cts)) return;
            WhisperProgressBar.Value = Math.Clamp(p.Percent, 0, 100);
            WhisperStatusText.Text = FormatWhisperStatus(p);
        });

        try
        {
            var events = await WhisperService.TranscribeAsync(mediaPath, model, langCode, progress, cts.Token);
            if (_closing || !ReferenceEquals(_whisperCts, cts) || !string.Equals(_currentPath, mediaPath, StringComparison.OrdinalIgnoreCase))
                return;

            try
            {
                SubtitleStore.SaveSrt(SubtitleStore.GetSidecarPath(mediaPath), events);
            }
            catch (Exception saveEx)
            {
                ShowError(saveEx.Message);
            }

            _sidecarSubtitles = new List<SubtitleEvent>(events);
            _sidecarLabel = "SRT";
            _editableSubtitles = new List<SubtitleEvent>(events);
            _useSidecarSubtitles = true;
            _subtitleOverlayVisible = true;
            _editingSubtitleIndex = -1;
            _activeSubtitleIndex = -1;

            UpdateTrackIndicators();
            if (_drawerOpen && _drawerTab == DrawerTab.Subtitles)
                PopulateDrawerSubtitles();
            UpdateSubtitle(_player?.PositionUs ?? 0);
            ShowToast(Loc.T("subs.done", events.Count));
        }
        catch (OperationCanceledException)
        {
            if (!_closing && ReferenceEquals(_whisperCts, cts))
                ShowToast(Loc.T("subs.cancelled"));
        }
        catch (Exception ex)
        {
            if (!_closing && ReferenceEquals(_whisperCts, cts))
                ShowError(Loc.T("subs.failed", ex.Message));
        }
        finally
        {
            if (ReferenceEquals(_whisperCts, cts))
            {
                _whisperCts = null;
                cts.Dispose();
                WhisperProgressPanel.Visibility = Visibility.Collapsed;
                WhisperModelCombo.IsEnabled = true;
                WhisperLangCombo.IsEnabled = true;
                WhisperActionButton.IsEnabled = true;
                UpdateWhisperButtonLabel();
            }
        }
    }

    private static string FormatWhisperStatus(WhisperProgress p)
    {
        if (string.Equals(Loc.CurrentLanguage, "ru", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(p.Message))
            return p.Message;

        int pct = (int)Math.Clamp(Math.Round(p.Percent), 0, 100);
        return p.Stage switch
        {
            "downloading" => Loc.T("subs.downloading", pct),
            "extracting" => Loc.T("subs.extracting"),
            _ => Loc.T("subs.transcribing", pct),
        };
    }

    // ====================== screenshot ======================

    private async void OnScreenshotClick(object sender, RoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        await TakeScreenshotAsync();
    }

    private async Task TakeScreenshotAsync()
    {
        if (_currentPath is null) return;
        if (!_isPhoto && !ActiveHasVideo) return;

        TriggerScreenshotFlash();

        try
        {
            string? saved = null;

            if (_isPhoto && _photoBgra is not null)
            {
                byte[] bytes = _photoBgra;
                if (_activeLut is not null)
                {
                    bytes = (byte[])_photoBgra.Clone();
                    LutEngine.ApplyToBgra(bytes, _photoW, _photoH, _activeLut);
                }
                saved = await ScreenshotService.SavePngAsync(bytes, _photoW, _photoH, _currentPath);
            }
            else if (_brawPlayer is not null)
            {
                var bp = _brawPlayer;
                double us = bp.PositionUs;
                string path = _currentPath;
                var result = await Task.Run(() =>
                {
                    bool ok = bp.TryGrabFrameBgra(us, out byte[]? bytes, out int w, out int h);
                    return (Ok: ok, Bytes: bytes, Width: w, Height: h);
                });
                if (!result.Ok || result.Bytes is null)
                {
                    ShowToast(Loc.T("toast.frame_grab_error"));
                    return;
                }
                if (_activeLut is not null)
                    LutEngine.ApplyToBgra(result.Bytes, result.Width, result.Height, _activeLut);
                saved = await ScreenshotService.SavePngAsync(result.Bytes, result.Width, result.Height, path);
            }
            else if (_player is not null && _player.Info.HasVideo)
            {
                var info = _player.Info;
                long us = (long)_player.PositionUs;
                string path = _currentPath;
                int w = info.Width, h = info.Height;

                var grabbed = await Task.Run(() => GrabFullFrame(path, us, w, h));
                if (grabbed is null)
                {
                    ShowToast(Loc.T("toast.frame_grab_error"));
                    return;
                }
                if (_activeLut is not null)
                    LutEngine.ApplyToBgra(grabbed, w, h, _activeLut);
                saved = await ScreenshotService.SavePngAsync(grabbed, w, h, path);
            }

            if (saved is not null)
                await CopyImageFileToClipboardAsync(saved);

            ShowToast(saved is null ? Loc.T("toast.screenshot_failed") : Loc.T("toast.screenshot_saved", saved));
        }
        catch (Exception ex)
        {
            ShowToast(Loc.T("toast.screenshot_error", ex.Message));
        }
    }

    private static async Task CopyImageFileToClipboardAsync(string filePath)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(filePath);
            var dp = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            dp.SetBitmap(Windows.Storage.Streams.RandomAccessStreamReference.CreateFromFile(file));
            Clipboard.SetContent(dp);
            Clipboard.Flush();
        }
        catch
        {
            // Clipboard may be locked by another process; file is already saved.
        }
    }

    private void TriggerScreenshotFlash()
    {
        if (_compositor is null || _flashVisual is null) return;
        var anim = _compositor.CreateScalarKeyFrameAnimation();
        anim.Duration = TimeSpan.FromMilliseconds(200);
        anim.InsertKeyFrame(0f, 0.28f);
        anim.InsertKeyFrame(1f, 0f, CreateEaseOut());
        _flashVisual.StartAnimation("Opacity", anim);
    }

    private static unsafe byte[]? GrabFullFrame(string path, long us, int width, int height)
    {
        var handle = FfShim.ffp_create();
        if (handle == IntPtr.Zero) return null;
        try
        {
            if (FfShim.ffp_open(handle, path, 0) < 0) return null;
            var buffer = new byte[width * height * 4];
            int ok;
            fixed (byte* p = buffer)
                ok = FfShim.ffp_grab_bgra(handle, us, width, height, p);
            return ok > 0 ? buffer : null;
        }
        finally
        {
            FfShim.ffp_destroy(handle);
        }
    }

    // ====================== recent files ======================

    private void PopulateEmptyRecentList()
    {
        EmptyRecentList.Children.Clear();
        var recents = RecentStore.Load().Take(5).ToList();
        if (recents.Count == 0)
        {
            EmptyRecentSection.Visibility = Visibility.Collapsed;
            return;
        }

        var rowStyle = (Style)Application.Current.Resources["RecentRowButtonStyle"];
        var textBrush = GetBrush("PlayerText", Color.FromArgb(255, 244, 246, 250));
        var dimBrush = GetBrush("PlayerTextDim", Color.FromArgb(255, 126, 135, 150));

        foreach (var entry in recents)
        {
            string path = entry.Path;
            string name = string.IsNullOrWhiteSpace(entry.Name) ? System.IO.Path.GetFileName(path) : entry.Name;
            string ext = System.IO.Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            string folder = ShortenFolder(System.IO.Path.GetDirectoryName(path));
            string meta = string.IsNullOrEmpty(folder) ? ext : $"{ext} · {folder}";
            string iconGlyph = ImageLoader.IsImage(path) ? "\uE91B" : (IsAudioExtension(ext) ? AudioGlyph : "\uE714");

            var grid = new Grid { ColumnSpacing = 10 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            grid.Children.Add(new FontIcon { Glyph = iconGlyph, FontSize = 14, Foreground = dimBrush, VerticalAlignment = VerticalAlignment.Center });

            var textStack = new StackPanel { Spacing = 1 };
            textStack.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 12.5,
                Foreground = textBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            textStack.Children.Add(new TextBlock
            {
                Text = meta,
                FontSize = 10.5,
                Foreground = dimBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            Grid.SetColumn(textStack, 1);
            grid.Children.Add(textStack);

            var btn = new Button
            {
                Style = rowStyle,
                Content = grid,
            };
            btn.Click += (_, _) => OpenPath(path);
            EmptyRecentList.Children.Add(btn);
        }

        EmptyRecentSection.Visibility = Visibility.Visible;
    }

    private static bool IsAudioExtension(string extUpper) =>
        extUpper is "FLAC" or "MP3" or "WAV" or "AAC" or "M4A" or "OGG" or "OPUS" or "WMA" or "AIFF" or "AIF" or "ALAC";

    private static string ShortenFolder(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return "";
        try
        {
            var leaf = System.IO.Path.GetFileName(dir.TrimEnd('\\', '/'));
            var parent = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(dir.TrimEnd('\\', '/')) ?? "");
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(leaf))
                return $"{parent}\\{leaf}";
            return !string.IsNullOrEmpty(leaf) ? leaf : dir;
        }
        catch
        {
            return dir;
        }
    }

    private void OnRecentFlyoutOpening(object sender, object e)
    {
        RecentFlyout.Items.Clear();

        if (RecentFlyout.MenuFlyoutPresenterStyle is null)
        {
            var presenterStyle = new Style(typeof(MenuFlyoutPresenter));
            presenterStyle.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 340.0));
            RecentFlyout.MenuFlyoutPresenterStyle = presenterStyle;
        }

        var recents = RecentStore.Load();
        if (recents.Count == 0)
        {
            RecentFlyout.Items.Add(new MenuFlyoutItem { Text = Loc.T("recent.empty"), IsEnabled = false });
            return;
        }

        foreach (var entry in recents.Take(5))
        {
            string fullName = string.IsNullOrWhiteSpace(entry.Name)
                ? System.IO.Path.GetFileName(entry.Path)
                : entry.Name;
            string displayName = TruncateWithEllipsis(fullName, 38);
            var item = new MenuFlyoutItem
            {
                Text = displayName,
                MaxWidth = 324,
            };
            if (displayName != fullName)
                ToolTipService.SetToolTip(item, fullName);
            string path = entry.Path;
            item.Click += (_, _) => OpenPath(path);
            RecentFlyout.Items.Add(item);
        }

        RecentFlyout.Items.Add(new MenuFlyoutSeparator());
        var clear = new MenuFlyoutItem { Text = Loc.T("recent.clear") };
        clear.Click += (_, _) =>
        {
            RecentStore.Clear();
            PopulateEmptyRecentList();
        };
        RecentFlyout.Items.Add(clear);
    }

    private static string TruncateWithEllipsis(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars) return text;
        return text[..Math.Max(1, maxChars - 1)].TrimEnd() + "…";
    }

    // ====================== volume / chrome / fullscreen ======================

    private void OnVolumeBarChanged(float volume)
    {
        _volume = Math.Clamp(volume, 0f, 3f);
        if (_muted && _volume > 0f) _muted = false;
        _settings.Volume = _volume;
        SettingsStore.Save(_settings);
        ApplyVolumeToPlayer();
        ShowInlineVolumePercent(_muted ? 0f : _volume);
    }

    private void AdjustVolume(float delta, bool withHud = true)
    {
        float raw = _volume + delta;
        // Soft magnetic detent at 100% when crossing unity via wheel/keys
        if ((_volume < 0.99f && raw > 1.01f && raw < 1.08f) || (_volume > 1.01f && raw < 0.99f && raw > 0.92f))
            raw = 1f;
        float next = Math.Clamp(raw, 0f, 3f);
        if (next > 0f && _muted) _muted = false;
        _volume = next;
        VolumeBar.Volume = _volume;
        _settings.Volume = _volume;
        SettingsStore.Save(_settings);
        ApplyVolumeToPlayer();
        ShowInlineVolumePercent(_muted ? 0f : _volume);
        if (withHud)
            ShowHud(CurrentVolumeGlyph(), $"{(int)Math.Round((_muted ? 0f : _volume) * 100f)}%");
    }

    private void ShowInlineVolumePercent(float vol)
    {
        int pct = (int)Math.Round(Math.Clamp(vol, 0f, 3f) * 100f);
        VolumePercentText.Text = $"{pct}%";
        VolumePercentText.Foreground = pct > 100
            ? new SolidColorBrush(Color.FromArgb(0xFF, 0xF5, 0xB8, 0x41))
            : new SolidColorBrush(Color.FromArgb(0xDD, 0xD8, 0xDE, 0xE8));
        VolumePercentText.Opacity = 1.0;
        _volPercentHideTimer.Stop();
        _volPercentHideTimer.Start();
    }

    private void OnVolumeOptionsFlyoutOpening(object sender, object e)
    {
        ApplyMonochromeResources(LoudnessFlyoutSlider.Resources);
        int pct = (int)Math.Round(Math.Clamp(_settings.LoudnessNormStrength, 0f, 1f) * 100f);
        _suppressLoudnessFlyoutSlider = true;
        LoudnessFlyoutSlider.Value = pct;
        _suppressLoudnessFlyoutSlider = false;
        LoudnessFlyoutHeader.Text = Loc.T("settings.loudness_norm");
        LoudnessFlyoutValue.Text = $"{pct}%";
        VolumeBoostFlyoutHint.Text = Loc.T("volume.boost_hint", (int)Math.Round((_muted ? 0f : _volume) * 100f));
    }

    private void OnLoudnessFlyoutSliderChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_suppressLoudnessFlyoutSlider) return;
        float strength = Math.Clamp((float)(e.NewValue / 100.0), 0f, 1f);
        _settings.LoudnessNormStrength = strength;
        LoudnessFlyoutValue.Text = $"{(int)Math.Round(strength * 100f)}%";
        _player?.SetLoudnessNormalization(strength);
        SettingsStore.Save(_settings);
    }

    private void OnMuteClick(object sender, RoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        ToggleMute(withHud: false);
    }

    private void ToggleMute(bool withHud)
    {
        _muted = !_muted;
        ApplyVolumeToPlayer();
        if (withHud)
            ShowHud(CurrentVolumeGlyph(), _muted ? Loc.T("toast.muted") : $"{(int)Math.Round(_volume * 100f)}%");
    }

    private void ApplyVolumeToPlayer()
    {
        VolumeBar.IsMuted = _muted;
        UpdateVolumeIcon(animate: true);
        _player?.SetVolume(_muted ? 0f : _volume);
    }

    private void UpdateVolumeIcon(bool animate = true) => VolumeIcon.SetState(_volume, _muted, animate);

    private string CurrentVolumeGlyph() =>
        _muted || _volume <= 0.001f ? MuteGlyph : (_volume < 0.5f ? LowVolumeGlyph : VolumeGlyph);

    private void OnRootPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!_mediaOpen) return;
        if (IsDescendantOf(e.OriginalSource as DependencyObject, SideDrawer)) return;

        int delta = e.GetCurrentPoint(Root).Properties.MouseWheelDelta;
        if (delta == 0) return;

        bool ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (ctrl && _mediaOpen && !_isPhoto && _player is not null && !_player.Info.HasVideo)
        {
            WaveformView.AnimateZoomBy(delta > 0 ? 0.78 : 1.28);
            ShowHud(ZoomInGlyph, Loc.T("toast.seconds_window", WaveformView.TargetWindowSeconds));
            e.Handled = true;
            return;
        }
        if (ctrl && _mediaOpen && !_isPhoto && VideoWaveformBox.Visibility == Visibility.Visible &&
            IsDescendantOf(e.OriginalSource as DependencyObject, VideoWaveformBox))
        {
            VideoWaveformView.AnimateZoomBy(delta > 0 ? 0.78 : 1.28);
            ShowHud(ZoomInGlyph, Loc.T("toast.seconds_window", VideoWaveformView.TargetWindowSeconds));
            e.Handled = true;
            return;
        }
        if (ctrl && _renderer is not null && VideoPanel.Visibility == Visibility.Visible)
        {
            float factor = delta > 0 ? 1.18f : 1f / 1.18f;
            var pt = e.GetCurrentPoint(VideoPanel).Position;
            float px = (float)(pt.X * VideoPanel.CompositionScaleX);
            float py = (float)(pt.Y * VideoPanel.CompositionScaleY);
            ZoomByFactor(factor, px, py, isZoomOut: delta < 0);
            e.Handled = true;
            return;
        }

        if (_isPhoto && _photoList.Count > 1)
        {
            StepPhoto(delta > 0 ? -1 : 1);
            e.Handled = true;
            return;
        }

        if (!HasActiveMedia) return;

        bool shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        if (shift && !_isPhoto)
            Step(delta > 0 ? 1 : -1, withHud: true);
        else
            AdjustVolume(delta > 0 ? 0.05f : -0.05f, withHud: true);

        e.Handled = true;
    }

    private static bool IsDescendantOf(DependencyObject? node, DependencyObject ancestor)
    {
        while (node is not null)
        {
            if (ReferenceEquals(node, ancestor)) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private void ShowChrome(bool keepOpen = false)
    {
        if (!_mediaOpen) return;

        if (!_chromeVisible)
        {
            _chromeVisible = true;
            RestoreCursor();
            if (_hudStickyPause)
            {
                _hudStickyPause = false;
                FadeOutHud();
            }
            _chromeAnimStart = _chromeOpacity;
            _chromeAnimTarget = 1f;
            _chromeAnimStartTime = _animClock.Elapsed.TotalSeconds;

            if (_topBarVisual is not null)
            {
                AnimateScalar(_topBarVisual, "Opacity", 1f, 200);
                AnimateScalar(_topBarVisual, "Translation.Y", 0f, 200);
            }
            if (_topScrimVisual is not null)
            {
                AnimateScalar(_topScrimVisual, "Opacity", 1f, 200);
                AnimateScalar(_topScrimVisual, "Translation.Y", 0f, 200);
            }
            if (_playerBarVisual is not null)
            {
                AnimateScalar(_playerBarVisual, "Opacity", 1f, 200);
                AnimateScalar(_playerBarVisual, "Translation.Y", 0f, 200);
            }
            if (_drawerEdgeHandleVisual is not null && !_drawerOpen)
            {
                AnimateScalar(_drawerEdgeHandleVisual, "Opacity", 1f, 200);
                AnimateScalar(_drawerEdgeHandleVisual, "Translation.X", 0f, 200);
            }
            UpdateSubtitleShift(animate: true);
            SetCaptionButtonsVisible(true);
        }

        TitleHostPanel.IsHitTestVisible = true;
        PlayerBar.IsHitTestVisible = true;
        DrawerEdgeHandle.IsHitTestVisible = _mediaOpen && !_drawerOpen;
        if (!keepOpen) ScheduleHide();
    }

    private void ScheduleHide()
    {
        if (!_mediaOpen) return;
        _hideTimer.Stop();
        if (_isPhoto || IsAnyPlaying) _hideTimer.Start();
    }

    private void TryHideChrome()
    {
        if (!_mediaOpen || _pointerOverChrome || Timeline.IsScrubbing || (!_isPhoto && !IsAnyPlaying))
            return;
        HideChrome();
    }

    private void HideChrome()
    {
        if (!_mediaOpen || !_chromeVisible) return;
        _chromeVisible = false;
        _chromeAnimStart = _chromeOpacity;
        _chromeAnimTarget = 0f;
        _chromeAnimStartTime = _animClock.Elapsed.TotalSeconds;

        if (_topBarVisual is not null)
        {
            AnimateScalar(_topBarVisual, "Opacity", 0f, 200);
            AnimateScalar(_topBarVisual, "Translation.Y", -10f, 200);
        }
        if (_topScrimVisual is not null)
        {
            AnimateScalar(_topScrimVisual, "Opacity", 0f, 200);
            AnimateScalar(_topScrimVisual, "Translation.Y", -10f, 200);
        }
        if (_playerBarVisual is not null)
        {
            AnimateScalar(_playerBarVisual, "Opacity", 0f, 200);
            AnimateScalar(_playerBarVisual, "Translation.Y", 12f, 200);
        }
        if (_drawerEdgeHandleVisual is not null && !_drawerOpen)
        {
            AnimateScalar(_drawerEdgeHandleVisual, "Opacity", 0f, 200);
            AnimateScalar(_drawerEdgeHandleVisual, "Translation.X", 8f, 200);
        }
        UpdateSubtitleShift(animate: true);
        SetCaptionButtonsVisible(false);

        TitleHostPanel.IsHitTestVisible = false;
        PlayerBar.IsHitTestVisible = false;
        DrawerEdgeHandle.IsHitTestVisible = false;
        HideThumbPreview();
        _cursorHideTimer.Stop();
        _cursorHideTimer.Start();
    }

    private void ConfigureMultilineTextBox(TextBox tb)
    {
        tb.VerticalAlignment = VerticalAlignment.Top;
        tb.VerticalContentAlignment = VerticalAlignment.Top;
        ScrollViewer.SetHorizontalScrollBarVisibility(tb, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(tb, ScrollBarVisibility.Auto);

        void FixInnerScroll()
        {
            var sv = FindDescendantByName<ScrollViewer>(tb, "ContentElement");
            if (sv is null) return;
            sv.VerticalAlignment = VerticalAlignment.Top;
            if (sv.ScrollableHeight <= 2.0 && sv.VerticalOffset > 0.0)
                sv.ChangeView(null, 0, null, disableAnimation: true);
        }

        tb.Loaded += (_, _) => FixInnerScroll();
        tb.TextChanged += (_, _) => DispatcherQueue.TryEnqueue(FixInnerScroll);
        tb.SizeChanged += (_, _) => FixInnerScroll();
    }

    private static T? FindDescendantByName<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T fe && fe.Name == name)
                return fe;
            var found = FindDescendantByName<T>(child, name);
            if (found is not null)
                return found;
        }
        return null;
    }

    private void TryHideCursor()
    {
        if (_closing || !_mediaOpen || _chromeVisible || _pointerOverDrawer || _annotationMode)
            return;

        if (!_cursorHidden)
        {
            var transparent = CursorHelper.TransparentCursor;
            if (transparent is not null)
            {
                _cursorHidden = true;
                CursorHelper.SetCursor(Root, transparent);
                CursorHelper.SetCursor(VideoPanel, transparent);
                CursorHelper.SetCursor(AudioPlaceholder, transparent);
            }
        }
    }

    private void RestoreCursor()
    {
        _cursorHideTimer.Stop();
        if (_cursorHidden)
        {
            _cursorHidden = false;
            CursorHelper.SetCursor(Root, null);
            CursorHelper.SetCursor(VideoPanel, null);
            CursorHelper.SetCursor(AudioPlaceholder, null);
        }
    }

    private void OnFullscreenClick(object sender, RoutedEventArgs e)
    {
        Root.Focus(FocusState.Programmatic);
        ToggleFullscreen();
    }

    private void ToggleFullscreen()
    {
        if (!_mediaOpen) return;
        _fullscreen = !_fullscreen;
        AppWindow.SetPresenter(_fullscreen ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped);
        FullscreenEnterIcon.Visibility = _fullscreen ? Visibility.Collapsed : Visibility.Visible;
        FullscreenExitIcon.Visibility = _fullscreen ? Visibility.Visible : Visibility.Collapsed;
        ShowChrome();
    }

    // ====================== HUD & toast ======================

    private void ShowHud(string glyph, string? label = null, bool sticky = false)
    {
        if (!sticky)
            _hudStickyPause = false;
        CenterHud.Background = _settings.SolidFillUi
            ? SolidFillBarBrush
            : new SolidColorBrush(Color.FromArgb(0xC8, 0x09, 0x0B, 0x10));

        bool isPlayGlyph = glyph == PlayGlyph;
        HudIcon.Glyph = glyph;
        HudPlayVector.Visibility = isPlayGlyph ? Visibility.Visible : Visibility.Collapsed;
        HudIcon.Visibility = isPlayGlyph ? Visibility.Collapsed : Visibility.Visible;

        if (string.IsNullOrEmpty(label))
        {
            HudText.Visibility = Visibility.Collapsed;
            HudContentPanel.Spacing = 0;
            CenterHud.Width = 96;
            CenterHud.Height = 96;
            CenterHud.MinWidth = 96;
            CenterHud.MinHeight = 96;
            CenterHud.Padding = new Thickness(0);
            CenterHud.CornerRadius = new CornerRadius(48);
            HudPlayVector.Width = 40;
            HudPlayVector.Height = 40;
            HudPlayVector.Margin = new Thickness(4, 0, 0, 0);
            HudIcon.FontSize = 34;
            HudIcon.Margin = new Thickness(0, 1, 0, 0);
        }
        else
        {
            HudText.Text = label;
            HudText.Visibility = Visibility.Visible;
            HudContentPanel.Spacing = 12;
            CenterHud.Width = double.NaN;
            CenterHud.Height = double.NaN;
            CenterHud.MinWidth = 116;
            CenterHud.MinHeight = 68;
            CenterHud.Padding = new Thickness(24, 16, 26, 16);
            CenterHud.CornerRadius = new CornerRadius(24);
            HudPlayVector.Width = 24;
            HudPlayVector.Height = 24;
            HudPlayVector.Margin = new Thickness(0, 0, 0, 0);
            HudIcon.FontSize = 24;
            HudIcon.Margin = new Thickness(0, 1, 0, 0);
        }

        _hudGen++;
        _hudCollapseTimer.Stop();
        bool alreadyVisible = CenterHud.Visibility == Visibility.Visible && _hudOpacity > 0.15f;
        CenterHud.Visibility = Visibility.Visible;
        CenterHud.UpdateLayout();

        // Drive BOTH XAML visual and GPU glass from the exact same per-frame eased values in OnRendering
        // so icon, text, tint, blur, and shadow stay 100% locked together with zero drift.
        double now = _animClock.Elapsed.TotalSeconds;
        _hudAnimStart = _hudOpacity;
        _hudAnimTarget = 1f;
        _hudAnimStartTime = now;
        _hudAnimDurationSec = alreadyVisible ? 0.09 : 0.16;

        _hudScaleStart = alreadyVisible ? 1.045f : 0.88f;
        _hudScaleTarget = 1f;
        _hudScaleStartTime = now;
        _hudScaleDurationSec = alreadyVisible ? 0.16 : 0.18;

        if (_hudVisual is not null)
        {
            _hudVisual.StopAnimation("Opacity");
            _hudVisual.StopAnimation("Scale");
            float cx = (float)(CenterHud.ActualWidth * 0.5);
            float cy = (float)(CenterHud.ActualHeight * 0.5);
            if (cx > 0 && cy > 0)
                _hudVisual.CenterPoint = new Vector3(cx, cy, 0f);
            _hudVisual.Opacity = _hudOpacity;
            _hudVisual.Scale = new Vector3(_hudScaleStart, _hudScaleStart, 1f);
        }

        _hudHoldTimer.Stop();
        if (!sticky)
            _hudHoldTimer.Start();
    }

    private void FadeOutHud()
    {
        _hudCollapseGen = _hudGen;
        double now = _animClock.Elapsed.TotalSeconds;
        _hudAnimStart = _hudOpacity;
        _hudAnimTarget = 0f;
        _hudAnimStartTime = now;
        _hudAnimDurationSec = 0.26;

        _hudScaleStart = _hudScale;
        _hudScaleTarget = 0.94f;
        _hudScaleStartTime = now;
        _hudScaleDurationSec = 0.26;

        _hudCollapseTimer.Stop();
        _hudCollapseTimer.Start();
    }

    private void ShowToast(string message)
    {
        ToastText.Text = message;
        ToastBox.Visibility = Visibility.Visible;
        _toastGen++;
        _toastCollapseTimer.Stop();

        if (_toastVisual is not null)
        {
            AnimateScalar(_toastVisual, "Opacity", 1f, 180);
            AnimateScalar(_toastVisual, "Translation.Y", 0f, 180, -8f);
        }

        _toastHideTimer.Stop();
        _toastHideTimer.Start();
    }

    private void HideToast()
    {
        _toastCollapseGen = _toastGen;
        if (_toastVisual is not null)
        {
            AnimateScalar(_toastVisual, "Opacity", 0f, 180);
            AnimateScalar(_toastVisual, "Translation.Y", -8f, 180);
            _toastCollapseTimer.Stop();
            _toastCollapseTimer.Start();
        }
        else
        {
            ToastBox.Visibility = Visibility.Collapsed;
        }
    }

    private void BeginOpeningIndicator(string label)
    {
        _openingIndicatorPending = true;
        _playbackBufferingPending = false;
        _pendingBufferingLabel = label;

        if (_bufferingOverlayVisible)
        {
            BufferingText.Text = label;
            _bufferingDelayTimer.Stop();
        }
        else
        {
            _bufferingDelayTimer.Stop();
            _bufferingDelayTimer.Interval = TimeSpan.FromMilliseconds(180);
            _bufferingDelayTimer.Start();
        }
    }

    private void EndOpeningIndicator()
    {
        _openingIndicatorPending = false;
        if (!_playbackBufferingPending)
        {
            _bufferingDelayTimer.Stop();
            HideBufferingOverlay();
        }
    }

    private void SyncPlaybackBufferingIndicator(bool isBuffering)
    {
        if (_openingIndicatorPending) return;

        if (isBuffering)
        {
            if (!_playbackBufferingPending)
            {
                _playbackBufferingPending = true;
                _pendingBufferingLabel = Loc.T("toast.buffering");
                if (_bufferingOverlayVisible)
                {
                    BufferingText.Text = _pendingBufferingLabel;
                }
                else
                {
                    _bufferingDelayTimer.Stop();
                    _bufferingDelayTimer.Interval = TimeSpan.FromMilliseconds(200);
                    _bufferingDelayTimer.Start();
                }
            }
        }
        else if (_playbackBufferingPending || _bufferingOverlayVisible)
        {
            _playbackBufferingPending = false;
            _bufferingDelayTimer.Stop();
            HideBufferingOverlay();
        }
    }

    private void OnBufferingDelayTick()
    {
        if (_closing) return;
        if (_openingIndicatorPending || _playbackBufferingPending)
            ShowBufferingOverlay(_pendingBufferingLabel);
    }

    private void ShowBufferingOverlay(string label)
    {
        BufferingText.Text = label;
        if (_bufferingOverlayVisible) return;
        _bufferingOverlayVisible = true;
        BufferingRing.IsActive = true;
        BufferingOverlay.Visibility = Visibility.Visible;
    }

    private void HideBufferingOverlay()
    {
        if (!_bufferingOverlayVisible) return;
        _bufferingOverlayVisible = false;
        BufferingRing.IsActive = false;
        BufferingOverlay.Visibility = Visibility.Collapsed;
    }

    private void ShowError(string message)
    {
        DiagnosticsLog.Error("UI", message);
        ShowToast(message);
    }

    // ====================== keyboard ======================

    private void OnRootPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Left && e.Key != VirtualKey.Right) return;
        if (FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox) return;

        bool shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        bool ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        int dir = e.Key == VirtualKey.Right ? 1 : -1;

        if (_isPhoto)
        {
            StepPhoto(dir);
            e.Handled = true;
            return;
        }

        if (!HasActiveMedia) return;

        // When paused: plain arrow = ±1 frame, Ctrl = ±1s, Shift = ±10s (no shuttle acceleration).
        if (!IsAnyPlaying)
        {
            if (shift) SeekBy(dir * 10_000_000.0, withHud: true);
            else if (ctrl) SeekBy(dir * 1_000_000.0, withHud: true);
            else Step(dir, withHud: true, pauseIfPlaying: false);
            e.Handled = true;
            return;
        }

        if (_holdDir != dir || !_holdFromKeyboard)
        {
            CancelActiveHold();
            _holdDir = dir;
            _holdFromKeyboard = true;
            _holdKeyShift = shift;
            _holdKeyCtrl = ctrl;
            _holdStartSec = _animClock.Elapsed.TotalSeconds;
            _holdShuttleActive = false;
            _holdCurrentSpeed = 0f;
            _shuttleTimer.Start();
        }
        e.Handled = true;
    }

    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox)
        {
            if (e.Key == VirtualKey.Escape)
            {
                if (_editingMarkerId is not null)
                {
                    _editingMarkerId = null;
                    PopulateDrawerMarkers();
                }
                if (_editingSubtitleIndex >= 0)
                {
                    _editingSubtitleIndex = -1;
                    PopulateDrawerSubtitles();
                }
                Root.Focus(FocusState.Programmatic);
                e.Handled = true;
            }
            return;
        }

        bool ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        bool shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        switch (e.Key)
        {
            case VirtualKey.Space:
                if (!_isPhoto && HasActiveMedia) TogglePlay(withHud: true);
                break;
            case VirtualKey.Right:
            case VirtualKey.Left:
                // Handled in OnRootPreviewKeyDown before XYFocus/child controls can intercept arrows.
                return;
            case VirtualKey.Up:
                AdjustVolume(0.05f, withHud: true);
                break;
            case VirtualKey.Down:
                AdjustVolume(-0.05f, withHud: true);
                break;
            case VirtualKey.L:
                if (!_isPhoto) SeekBy(1_000_000, withHud: true);
                break;
            case VirtualKey.J:
                if (!_isPhoto) SeekBy(-1_000_000, withHud: true);
                break;
            case VirtualKey.K:
                if (!_isPhoto && HasActiveMedia) TogglePlay(withHud: true);
                break;
            case VirtualKey.M:
                ToggleMute(withHud: true);
                break;
            case VirtualKey.I:
                if (ctrl || _isPhoto || !HasActiveMedia)
                    ToggleDrawer();
                else
                    SetInPoint();
                break;
            case VirtualKey.B:
                AddMarker(MarkerColor.Blue, withHud: true);
                break;
            case VirtualKey.F:
                ToggleFullscreen();
                break;
            case VirtualKey.S:
                _ = TakeScreenshotAsync();
                break;
            case VirtualKey.V:
            case VirtualKey.C:
                CycleSubtitle();
                break;
            case VirtualKey.A:
                CycleAudio();
                break;
            case VirtualKey.R:
                if (_isPhoto) return;
                ToggleLoop();
                break;
            case (VirtualKey)188: // ',' / '<'
                if (!_isPhoto && HasActiveMedia)
                {
                    if (shift) StepPlaybackRate(-1);
                    else Step(-1, withHud: true);
                }
                break;
            case (VirtualKey)190: // '.' / '>'
                if (!_isPhoto && HasActiveMedia)
                {
                    if (shift) StepPlaybackRate(1);
                    else Step(1, withHud: true);
                }
                break;
            case VirtualKey.Add:
            case (VirtualKey)187: // '=' / '+'
                if (!ctrl) return;
                ZoomAroundCenter(1.18f, isZoomOut: false);
                break;
            case VirtualKey.Subtract:
            case (VirtualKey)189: // '-'
                if (!ctrl) return;
                ZoomAroundCenter(1f / 1.18f, isZoomOut: true);
                break;
            case VirtualKey.Number0:
            case VirtualKey.NumberPad0:
                if (ctrl || _isPhoto)
                {
                    ResetZoom(withHud: true);
                }
                else if (HasActiveMedia && ActiveDurationUs > 0)
                {
                    DoSeek(0);
                    ShowHud(StepBackGlyph, "0%");
                }
                break;
            case VirtualKey.Number1:
            case VirtualKey.Number2:
            case VirtualKey.Number3:
            case VirtualKey.Number4:
            case VirtualKey.Number5:
            case VirtualKey.Number6:
            case VirtualKey.Number7:
            case VirtualKey.Number8:
            case VirtualKey.Number9:
            case VirtualKey.NumberPad1:
            case VirtualKey.NumberPad2:
            case VirtualKey.NumberPad3:
            case VirtualKey.NumberPad4:
            case VirtualKey.NumberPad5:
            case VirtualKey.NumberPad6:
            case VirtualKey.NumberPad7:
            case VirtualKey.NumberPad8:
            case VirtualKey.NumberPad9:
                if (ctrl || _isPhoto || !HasActiveMedia || ActiveDurationUs <= 0) return;
                int digit = e.Key >= VirtualKey.NumberPad1
                    ? (int)(e.Key - VirtualKey.NumberPad0)
                    : (int)(e.Key - VirtualKey.Number0);
                DoSeek(ActiveDurationUs * (digit * 0.1));
                ShowHud(PlayGlyph, $"{digit * 10}%");
                break;
            case VirtualKey.Q:
                if (ctrl)
                {
                    ForceExitApplication();
                    break;
                }
                return;
            case VirtualKey.Escape:
                if (_annotationMode)
                    ExitAnnotationMode(clearPending: false);
                else if (_inPointUs.HasValue)
                    ClearInOutRange(withHud: true);
                else if (_drawerOpen) CloseDrawer();
                else if (_fullscreen) ToggleFullscreen();
                else HideThumbPreview();
                break;
            case VirtualKey.Home:
                if (!_isPhoto) DoSeek(0);
                break;
            case VirtualKey.End:
                if (!_isPhoto) DoSeek(ActiveDurationUs);
                break;
            case VirtualKey.O:
                if (ctrl)
                    OpenFileDialog();
                else if (!_isPhoto && HasActiveMedia)
                    SetOutPoint();
                else
                    return;
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnRootPreviewKeyUp(object sender, KeyRoutedEventArgs e) => HandleArrowKeyUp(e);

    private void OnRootKeyUp(object sender, KeyRoutedEventArgs e) => HandleArrowKeyUp(e);

    private void HandleArrowKeyUp(KeyRoutedEventArgs e)
    {
        if (!_holdFromKeyboard || _holdDir == 0) return;
        if ((e.Key == VirtualKey.Right && _holdDir == 1) || (e.Key == VirtualKey.Left && _holdDir == -1))
        {
            int dir = _holdDir;
            bool shift = _holdKeyShift;
            bool ctrl = _holdKeyCtrl;
            bool wasShuttle = _holdShuttleActive;
            EndShuttleIfActive();
            _holdDir = 0;
            _holdFromKeyboard = false;
            _shuttleTimer.Stop();

            // Short tap while playing: plain = ±5s, Ctrl = ±1s, Shift = ±10s.
            if (!wasShuttle && HasActiveMedia && !_isPhoto)
            {
                double deltaUs = shift ? 10_000_000.0 : (ctrl ? 1_000_000.0 : 5_000_000.0);
                SeekBy(dir * deltaUs, withHud: true);
            }
            e.Handled = true;
        }
    }

    // ====================== menus & dialogs ======================

    private async void OnMenuOpen(object sender, RoutedEventArgs e) => await PickFileAsync();

    private async void OnMenuSettings(object sender, RoutedEventArgs e)
    {
        static Border MakeDivider() => new()
        {
            Height = 1,
            Background = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),
            Margin = new Thickness(0, 2, 0, 2),
        };

        static ToggleSwitch MakeToggle(bool isOn)
        {
            var sw = new ToggleSwitch
            {
                IsOn = isOn,
                OnContent = "",
                OffContent = "",
                MinWidth = 0,
                MinHeight = 0,
                Margin = new Thickness(0, -4, 0, -4),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };
            ApplyMonochromeResources(sw.Resources);
            return sw;
        }

        static UIElement MakeToggleRow(string label, ToggleSwitch sw)
        {
            var row = new Grid { ColumnSpacing = 14, MinHeight = 30 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tb = new TextBlock
            {
                Text = label,
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xEC, 0xEF, 0xF5)),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            };
            Grid.SetColumn(tb, 0);
            Grid.SetColumn(sw, 1);
            row.Children.Add(tb);
            row.Children.Add(sw);
            return row;
        }

        static Button MakeCompactActionButton(string label, string? automationId = null)
        {
            var btn = new Button
            {
                Content = label,
                Height = 30,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(12, 0, 12, 0),
                CornerRadius = new CornerRadius(8),
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Background = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xF0, 0xF3, 0xF8)),
                UseSystemFocusVisuals = false,
            };
            btn.Resources["ButtonBackgroundPointerOver"] = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
            btn.Resources["ButtonBackgroundPressed"] = new SolidColorBrush(Color.FromArgb(0x34, 0xFF, 0xFF, 0xFF));
            btn.Resources["ButtonForegroundPointerOver"] = new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
            btn.Resources["ButtonForegroundPressed"] = new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
            btn.Resources["ButtonBorderBrushPointerOver"] = new SolidColorBrush(Color.FromArgb(0x3A, 0xFF, 0xFF, 0xFF));
            btn.Resources["ButtonBorderBrushPressed"] = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF));
            if (automationId is not null)
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(btn, automationId);
            return btn;
        }

        // ---- Segmented tab bar ----
        // Keep active pill background on a Border and label color on a TextBlock so WinUI Button
        // visual states (PointerOver/Pressed) never hide or dim the active white pill after a click.
        var tabActiveBg = new SolidColorBrush(Color.FromArgb(0xFF, 0xF0, 0xF3, 0xF8));
        var tabActiveFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x0D, 0x0F, 0x14));
        var tabIdleBg = TransparentBrush;
        var tabIdleHoverBg = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        var tabIdlePressedBg = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
        var tabIdleFg = new SolidColorBrush(Color.FromArgb(0xFF, 0xB8, 0xC0, 0xCC));

        (Border Pill, Button Btn, TextBlock Text) MakeTabButton(string label, string automationId)
        {
            var text = new TextBlock
            {
                Text = label,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = tabIdleFg,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var btn = new Button
            {
                Content = text,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Height = 32,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(6, 0, 6, 0),
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(0),
                Background = TransparentBrush,
                UseSystemFocusVisuals = false,
            };
            btn.Resources["ButtonBackgroundPointerOver"] = tabIdleHoverBg;
            btn.Resources["ButtonBackgroundPressed"] = tabIdlePressedBg;
            btn.Resources["ButtonBackgroundDisabled"] = TransparentBrush;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(btn, automationId);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, label);

            var pill = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = tabIdleBg,
                Child = btn,
            };
            return (pill, btn, text);
        }

        var tabGeneral = MakeTabButton(Loc.T("settings.tab.general"), "SettingsTabGeneral");
        var tabInterface = MakeTabButton(Loc.T("settings.tab.interface"), "SettingsTabInterface");
        var tabAbout = MakeTabButton(Loc.T("settings.tab.about"), "SettingsTabAbout");

        var tabGrid = new Grid { ColumnSpacing = 3 };
        tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(tabGeneral.Pill, 0);
        Grid.SetColumn(tabInterface.Pill, 1);
        Grid.SetColumn(tabAbout.Pill, 2);
        tabGrid.Children.Add(tabGeneral.Pill);
        tabGrid.Children.Add(tabInterface.Pill);
        tabGrid.Children.Add(tabAbout.Pill);

        var tabBar = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(3),
            Child = tabGrid,
        };

        // ---- Tab 0: General ----
        var hw = MakeToggle(_hardwareDecode);
        var checker = MakeToggle(_checkerboard);
        var autoLut = MakeToggle(_settings.AutoApplyLut);
        var saveProjectors = MakeToggle(_settings.SaveProjectorsOnExit);
        var checkUpdates = MakeToggle(_settings.CheckUpdatesOnStart);

        var langCombo = new ComboBox
        {
            Header = Loc.T("settings.language"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 2, 0, 0),
        };
        int selectedLangIdx = 0;
        for (int i = 0; i < Loc.SupportedLanguages.Count; i++)
        {
            var (code, nativeName) = Loc.SupportedLanguages[i];
            langCombo.Items.Add(nativeName);
            if (string.Equals(code, _settings.Language, StringComparison.OrdinalIgnoreCase))
                selectedLangIdx = i;
        }
        langCombo.SelectedIndex = selectedLangIdx;
        ApplyMonochromeResources(langCombo.Resources);

        var note = new TextBlock
        {
            Text = Loc.T("settings.decode_note"),
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromArgb(0xAA, 0xC8, 0xD0, 0xDC)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
        };

        var defaultAppsBtn = MakeCompactActionButton(Loc.T("settings.default_apps"), "SettingsDefaultAppsBtn");
        defaultAppsBtn.HorizontalAlignment = HorizontalAlignment.Left;
        defaultAppsBtn.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                ShowError(ex.Message);
            }
        };

        static string FormatDeviceChannelLabel(int channels) => channels switch
        {
            1 => "Mono (1 ch)",
            2 => "Stereo (2 ch)",
            6 => "5.1 (6 ch)",
            8 => "7.1 (8 ch)",
            > 0 => $"{channels} ch",
            _ => "",
        };

        var audioDeviceIds = new List<string> { "" };
        var audioDeviceCombo = new ComboBox
        {
            Header = Loc.T("settings.audio_device"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 2, 0, 0),
        };
        IReadOnlyList<AudioOutputDeviceInfo> audioDevices = Array.Empty<AudioOutputDeviceInfo>();
        try { audioDevices = AudioEngine.ListOutputDevices(); } catch { }
        var defaultDev = audioDevices.FirstOrDefault(d => d.IsDefault);
        string defaultDevLabel = Loc.T("settings.audio_device_default");
        if (defaultDev is not null && defaultDev.Channels > 0)
            defaultDevLabel = $"{defaultDevLabel} — {FormatDeviceChannelLabel(defaultDev.Channels)}";
        audioDeviceCombo.Items.Add(defaultDevLabel);

        int selectedAudioDevIdx = 0;
        foreach (var dev in audioDevices)
        {
            audioDeviceIds.Add(dev.Id);
            string chLabel = FormatDeviceChannelLabel(dev.Channels);
            audioDeviceCombo.Items.Add(chLabel.Length > 0 ? $"{dev.Name} — {chLabel}" : dev.Name);
            if (!string.IsNullOrEmpty(_settings.AudioOutputDeviceId) &&
                string.Equals(dev.Id, _settings.AudioOutputDeviceId, StringComparison.OrdinalIgnoreCase))
            {
                selectedAudioDevIdx = audioDeviceIds.Count - 1;
            }
        }
        audioDeviceCombo.SelectedIndex = selectedAudioDevIdx;
        ApplyMonochromeResources(audioDeviceCombo.Resources);

        float prevLoudness = Math.Clamp(_settings.LoudnessNormStrength, 0f, 1f);
        string prevAudioDeviceId = _settings.AudioOutputDeviceId ?? "";
        int initLoudPct = (int)Math.Round(prevLoudness * 100f);

        var loudnessValueText = new TextBlock
        {
            Text = $"{initLoudPct}%",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xF0, 0xF3, 0xF8)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Typography.SetNumeralAlignment(loudnessValueText, FontNumeralAlignment.Tabular);

        var loudnessHeaderRow = new Grid { ColumnSpacing = 12 };
        loudnessHeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        loudnessHeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var loudnessLabel = new TextBlock
        {
            Text = Loc.T("settings.loudness_norm"),
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xEC, 0xEF, 0xF5)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(loudnessLabel, 0);
        Grid.SetColumn(loudnessValueText, 1);
        loudnessHeaderRow.Children.Add(loudnessLabel);
        loudnessHeaderRow.Children.Add(loudnessValueText);

        var loudnessSlider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            StepFrequency = 1,
            Value = initLoudPct,
            IsThumbToolTipEnabled = false,
            Margin = new Thickness(0, -2, 0, -2),
        };
        ApplyMonochromeResources(loudnessSlider.Resources);
        loudnessSlider.ValueChanged += (_, args) =>
        {
            float strength = Math.Clamp((float)(args.NewValue / 100.0), 0f, 1f);
            loudnessValueText.Text = $"{(int)Math.Round(strength * 100f)}%";
            _player?.SetLoudnessNormalization(strength);
        };

        var loudnessPanel = new StackPanel { Spacing = 2 };
        loudnessPanel.Children.Add(loudnessHeaderRow);
        loudnessPanel.Children.Add(loudnessSlider);

        var generalTab = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Top };
        generalTab.Children.Add(MakeToggleRow(Loc.T("settings.hw_decode"), hw));
        generalTab.Children.Add(MakeToggleRow(Loc.T("settings.checkerboard"), checker));
        generalTab.Children.Add(MakeToggleRow(Loc.T("settings.auto_apply_lut"), autoLut));
        generalTab.Children.Add(MakeToggleRow(Loc.T("settings.save_projectors"), saveProjectors));
        generalTab.Children.Add(MakeToggleRow(Loc.T("settings.check_updates"), checkUpdates));
        generalTab.Children.Add(MakeDivider());
        generalTab.Children.Add(audioDeviceCombo);
        generalTab.Children.Add(loudnessPanel);
        generalTab.Children.Add(MakeDivider());
        generalTab.Children.Add(langCombo);
        generalTab.Children.Add(defaultAppsBtn);
        generalTab.Children.Add(note);

        var generalTabScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 6, 0),
            Content = generalTab,
        };

        // ---- Tab 1: Interface ----
        var barStyleRadios = new RadioButtons
        {
            Header = Loc.T("settings.bar_style"),
            Items =
            {
                Loc.T("settings.bar_floating"),
                Loc.T("settings.bar_fullwidth"),
            },
            SelectedIndex = _barStyle == PlayerBarStyle.Floating ? 0 : 1,
        };
        ApplyMonochromeResources(barStyleRadios.Resources);

        var btnStep = MakeToggle(_settings.ShowStepButtons);
        var btnLoop = MakeToggle(_settings.ShowLoopButton);
        var btnSpeed = MakeToggle(_settings.ShowSpeedButton);
        var btnMarker = MakeToggle(_settings.ShowMarkerButton);
        var btnScreenshot = MakeToggle(_settings.ShowScreenshotButton);
        var btnFullscreen = MakeToggle(_settings.ShowFullscreenButton);
        var btnWaveform = MakeToggle(_settings.ShowAudioWaveform);
        var solidFillToggle = MakeToggle(_settings.SolidFillUi);

        var buttonsHeader = new TextBlock
        {
            Text = Loc.T("settings.buttonsHeader"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0xD0, 0xDC, 0xE2, 0xEC)),
            Margin = new Thickness(0, 2, 0, 0),
        };

        var buttonsList = new StackPanel { Spacing = 8 };
        buttonsList.Children.Add(MakeToggleRow(Loc.T("settings.btn.step"), btnStep));
        buttonsList.Children.Add(MakeToggleRow(Loc.T("settings.btn.loop"), btnLoop));
        buttonsList.Children.Add(MakeToggleRow(Loc.T("settings.btn.speed"), btnSpeed));
        buttonsList.Children.Add(MakeToggleRow(Loc.T("settings.btn.marker"), btnMarker));
        buttonsList.Children.Add(MakeToggleRow(Loc.T("settings.btn.screenshot"), btnScreenshot));
        buttonsList.Children.Add(MakeToggleRow(Loc.T("settings.btn.fullscreen"), btnFullscreen));
        buttonsList.Children.Add(MakeToggleRow(Loc.T("settings.show_waveform"), btnWaveform));

        var interfaceTab = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
        interfaceTab.Children.Add(barStyleRadios);
        interfaceTab.Children.Add(MakeToggleRow(Loc.T("settings.solid_fill"), solidFillToggle));
        interfaceTab.Children.Add(MakeDivider());
        interfaceTab.Children.Add(buttonsHeader);
        interfaceTab.Children.Add(buttonsList);

        // ---- Tab 2: About & Diagnostics ----
        var checkUpdatesBtn = MakeCompactActionButton(Loc.T("about.check_updates"), "SettingsCheckUpdatesBtn");
        var versionText = new TextBlock
        {
            Text = $"ProPlayer {UpdateService.CurrentVersion}",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xF4, 0xF6, 0xFA)),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var aboutHeaderRow = new Grid { ColumnSpacing = 12 };
        aboutHeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        aboutHeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(versionText, 0);
        Grid.SetColumn(checkUpdatesBtn, 1);
        aboutHeaderRow.Children.Add(versionText);
        aboutHeaderRow.Children.Add(checkUpdatesBtn);

        var updateStatusText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xB8, 0xC0, 0xCC)),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        var updateReleaseLink = new HyperlinkButton
        {
            Padding = new Thickness(0),
            MinWidth = 0,
            MinHeight = 0,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xF0, 0xF3, 0xF8)),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        ApplyMonochromeResources(updateReleaseLink.Resources);

        string? latestReleaseUrl = null;
        updateReleaseLink.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(latestReleaseUrl))
                OpenExternalUrl(latestReleaseUrl);
        };

        var updateStatusRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Visibility = Visibility.Collapsed,
        };
        updateStatusRow.Children.Add(updateStatusText);
        updateStatusRow.Children.Add(updateReleaseLink);

        var aboutDesc = new TextBlock
        {
            Text = Loc.T("about.description"),
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xDC, 0xE2, 0xEC)),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18,
        };

        var diagHeader = new TextBlock
        {
            Text = Loc.T("settings.diagnosticsHeader"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0xD0, 0xDC, 0xE2, 0xEC)),
            Margin = new Thickness(0, 2, 0, 0),
        };

        var logBgBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x0D, 0x0F, 0x14));
        var logBorderBrush = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
        var logFgBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xC8, 0xD0, 0xDC));

        string FormatLogTail()
        {
            string tail = DiagnosticsLog.ReadTail(80);
            return string.IsNullOrEmpty(tail) ? Loc.T("settings.logEmpty") : tail;
        }

        var logBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            Height = 160,
            Background = logBgBrush,
            BorderBrush = logBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 8),
            Foreground = logFgBrush,
            Text = FormatLogTail(),
        };
        ScrollViewer.SetVerticalScrollBarVisibility(logBox, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(logBox, ScrollBarVisibility.Auto);
        ApplyMonochromeResources(logBox.Resources);
        logBox.Resources["TextControlBackground"] = logBgBrush;
        logBox.Resources["TextControlBackgroundPointerOver"] = logBgBrush;
        logBox.Resources["TextControlBackgroundFocused"] = logBgBrush;
        logBox.Resources["TextControlBorderBrush"] = logBorderBrush;
        logBox.Resources["TextControlBorderBrushPointerOver"] = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        logBox.Resources["TextControlBorderBrushFocused"] = new SolidColorBrush(Color.FromArgb(0x4D, 0xF0, 0xF3, 0xF8));
        logBox.Resources["TextControlForeground"] = logFgBrush;
        logBox.Resources["TextControlForegroundPointerOver"] = logFgBrush;
        logBox.Resources["TextControlForegroundFocused"] = logFgBrush;

        var copyLogBtn = MakeCompactActionButton(Loc.T("settings.copyLog"), "SettingsCopyLogBtn");
        var openFolderBtn = MakeCompactActionButton(Loc.T("settings.openLogFolder"), "SettingsOpenLogFolderBtn");
        var clearLogBtn = MakeCompactActionButton(Loc.T("settings.clearLog"), "SettingsClearLogBtn");

        var logActionsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
        };
        logActionsRow.Children.Add(copyLogBtn);
        logActionsRow.Children.Add(openFolderBtn);
        logActionsRow.Children.Add(clearLogBtn);

        var logStatusText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xB8, 0xC0, 0xCC)),
            MinHeight = 16,
        };

        var aboutTab = new StackPanel { Spacing = 9, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
        aboutTab.Children.Add(aboutHeaderRow);
        aboutTab.Children.Add(updateStatusRow);
        aboutTab.Children.Add(aboutDesc);
        aboutTab.Children.Add(MakeDivider());
        aboutTab.Children.Add(diagHeader);
        aboutTab.Children.Add(logBox);
        aboutTab.Children.Add(logActionsRow);
        aboutTab.Children.Add(logStatusText);

        var tabHost = new Grid { Height = 446 };
        tabHost.Children.Add(generalTabScroll);
        tabHost.Children.Add(interfaceTab);
        tabHost.Children.Add(aboutTab);

        void ApplyTabButtonVisual((Border Pill, Button Btn, TextBlock Text) tab, bool active)
        {
            tab.Pill.Background = active ? tabActiveBg : tabIdleBg;
            tab.Text.Foreground = active ? tabActiveFg : tabIdleFg;
        }

        void SelectTab(int index)
        {
            generalTabScroll.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            interfaceTab.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            aboutTab.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
            ApplyTabButtonVisual(tabGeneral, index == 0);
            ApplyTabButtonVisual(tabInterface, index == 1);
            ApplyTabButtonVisual(tabAbout, index == 2);
            if (index == 2)
                logBox.Text = FormatLogTail();
        }

        tabGeneral.Btn.Click += (_, _) => SelectTab(0);
        tabInterface.Btn.Click += (_, _) => SelectTab(1);
        tabAbout.Btn.Click += (_, _) => SelectTab(2);
        SelectTab(0);

        bool dialogOpen = true;
        checkUpdatesBtn.Click += async (_, _) =>
        {
            checkUpdatesBtn.IsEnabled = false;
            latestReleaseUrl = null;
            updateReleaseLink.Visibility = Visibility.Collapsed;
            updateStatusText.Text = Loc.T("update.checking");
            updateStatusText.Visibility = Visibility.Visible;
            updateStatusRow.Visibility = Visibility.Visible;

            var info = await UpdateService.CheckForUpdateAsync();
            if (!dialogOpen || _closing) return;

            checkUpdatesBtn.IsEnabled = true;
            if (info is not null)
            {
                latestReleaseUrl = info.HtmlUrl;
                updateStatusText.Text = Loc.T("update.available_body", info.LatestVersion, UpdateService.CurrentVersion);
                updateReleaseLink.Content = $"{Loc.T("update.download")} v{info.LatestVersion}";
                updateReleaseLink.Visibility = Visibility.Visible;
            }
            else
            {
                updateStatusText.Text = Loc.T("update.up_to_date", UpdateService.CurrentVersion);
                updateReleaseLink.Visibility = Visibility.Collapsed;
            }
        };

        copyLogBtn.Click += (_, _) =>
        {
            try
            {
                var dp = new DataPackage();
                dp.SetText(DiagnosticsLog.BuildBugReportText());
                Clipboard.SetContent(dp);
                logStatusText.Text = Loc.T("settings.logCopied");
            }
            catch (Exception ex)
            {
                logStatusText.Text = ex.Message;
            }
        };

        openFolderBtn.Click += (_, _) =>
        {
            try
            {
                string logPath = DiagnosticsLog.LogPath;
                if (System.IO.File.Exists(logPath))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{logPath}\"") { UseShellExecute = true });
                }
                else
                {
                    string dir = System.IO.Path.GetDirectoryName(logPath)!;
                    System.IO.Directory.CreateDirectory(dir);
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                logStatusText.Text = ex.Message;
            }
        };

        clearLogBtn.Click += (_, _) =>
        {
            DiagnosticsLog.Clear();
            logBox.Text = FormatLogTail();
            logStatusText.Text = Loc.T("settings.logCleared");
        };

        var rootPanel = new StackPanel { Spacing = 14, Width = 430 };
        rootPanel.Children.Add(tabBar);
        rootPanel.Children.Add(tabHost);

        var dialog = new ContentDialog
        {
            Title = Loc.T("settings.title"),
            Content = rootPanel,
            PrimaryButtonText = Loc.T("app.apply"),
            CloseButtonText = Loc.T("app.cancel"),
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = Root.XamlRoot,
        };
        ApplyMonochromeResources(dialog.Resources);

        var result = await dialog.ShowAsync();
        dialogOpen = false;

        if (result == ContentDialogResult.Primary)
        {
            var nextStyle = barStyleRadios.SelectedIndex == 1 ? PlayerBarStyle.FullWidth : PlayerBarStyle.Floating;
            string prevLang = _settings.Language;
            string nextLang = langCombo.SelectedIndex >= 0 && langCombo.SelectedIndex < Loc.SupportedLanguages.Count
                ? Loc.SupportedLanguages[langCombo.SelectedIndex].Code
                : "auto";
            bool prevAutoLut = _settings.AutoApplyLut;

            _hardwareDecode = hw.IsOn;
            _checkerboard = checker.IsOn;

            _settings.BarStyle = nextStyle;
            _settings.HardwareDecode = _hardwareDecode;
            _settings.Checkerboard = _checkerboard;
            _settings.SaveProjectorsOnExit = saveProjectors.IsOn;
            _settings.AutoApplyLut = autoLut.IsOn;
            _settings.CheckUpdatesOnStart = checkUpdates.IsOn;
            _settings.Language = nextLang;
            float nextLoudness = Math.Clamp((float)(loudnessSlider.Value / 100.0), 0f, 1f);
            string nextAudioDeviceId = audioDeviceCombo.SelectedIndex >= 0 && audioDeviceCombo.SelectedIndex < audioDeviceIds.Count
                ? audioDeviceIds[audioDeviceCombo.SelectedIndex]
                : "";
            _settings.LoudnessNormStrength = nextLoudness;
            _settings.AudioOutputDeviceId = nextAudioDeviceId;
            _settings.ShowStepButtons = btnStep.IsOn;
            _settings.ShowLoopButton = btnLoop.IsOn;
            _settings.ShowSpeedButton = btnSpeed.IsOn;
            _settings.ShowMarkerButton = btnMarker.IsOn;
            _settings.ShowScreenshotButton = btnScreenshot.IsOn;
            bool prevSolid = _settings.SolidFillUi;
            _settings.ShowFullscreenButton = btnFullscreen.IsOn;
            _settings.ShowAudioWaveform = btnWaveform.IsOn;
            _settings.SolidFillUi = solidFillToggle.IsOn;
            if (prevSolid != _settings.SolidFillUi)
            {
                _hasAcrylicBackdrop = !_settings.SolidFillUi;
                if (_hasAcrylicBackdrop)
                {
                    Root.Background = TransparentBrush;
                    SystemBackdrop = new FrostedAcrylicBackdrop(WinRT.Interop.WindowNative.GetWindowHandle(this));
                }
                else
                {
                    SystemBackdrop = null;
                    Root.Background = DarkWindowBrush;
                }
            }
            if (!saveProjectors.IsOn)
                _settings.SavedProjectorDisplays.Clear();
            SettingsStore.Save(_settings);

            _player?.SetLoudnessNormalization(nextLoudness);
            if (!string.Equals(prevAudioDeviceId, nextAudioDeviceId, StringComparison.OrdinalIgnoreCase))
            {
                _player?.SetAudioOutputDevice(string.IsNullOrEmpty(nextAudioDeviceId) ? null : nextAudioDeviceId);
            }

            DiagnosticsLog.Info(
                "Settings",
                $"Saved bar={nextStyle} hw={_hardwareDecode} checker={_checkerboard} autoLut={_settings.AutoApplyLut} saveProj={_settings.SaveProjectorsOnExit} upd={_settings.CheckUpdatesOnStart} lang={nextLang} loud={nextLoudness:0.00} audioDev={(string.IsNullOrEmpty(nextAudioDeviceId) ? "default" : nextAudioDeviceId)} btns={(_settings.ShowStepButtons ? 1 : 0)}{(_settings.ShowLoopButton ? 1 : 0)}{(_settings.ShowSpeedButton ? 1 : 0)}{(_settings.ShowMarkerButton ? 1 : 0)}{(_settings.ShowScreenshotButton ? 1 : 0)}{(_settings.ShowFullscreenButton ? 1 : 0)}");

            ApplyBarStyle(nextStyle);
            ApplyBottomBarButtonVisibility();
            _renderer?.SetCheckerboard(_checkerboard);
            UpdateAlphaGlassBackdrop();
            if (_isPhoto) UploadPhoto();
            else if (_shown is not null) _renderer?.Upload(_shown);

            if (!string.Equals(prevLang, nextLang, StringComparison.OrdinalIgnoreCase))
            {
                Loc.Load(nextLang);
                ApplyLocalization();
            }
            if (prevAutoLut != _settings.AutoApplyLut && !_settings.AutoApplyLut && _activeLutIsAuto)
            {
                SetActiveLut(null, isAuto: false, notify: true);
            }
        }
        else
        {
            _player?.SetLoudnessNormalization(prevLoudness);
        }
    }

    private static void ApplyMonochromeResources(ResourceDictionary res)
    {
        var accent = Color.FromArgb(0xFF, 0xF0, 0xF3, 0xF8);
        var light1 = Color.FromArgb(0xFF, 0xF4, 0xF6, 0xFA);
        var white = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
        var light3 = Color.FromArgb(0xFF, 0xDC, 0xE2, 0xEC);
        var dark1 = Color.FromArgb(0xFF, 0xD4, 0xDA, 0xE4);
        var dark2 = Color.FromArgb(0xFF, 0xB8, 0xC0, 0xCC);
        var dark3 = Color.FromArgb(0xFF, 0x98, 0xA2, 0xB3);
        var onAccent = Color.FromArgb(0xFF, 0x0D, 0x0F, 0x14);
        var transparent = Color.FromArgb(0, 0, 0, 0);

        res["SystemAccentColor"] = accent;
        res["SystemAccentColorLight1"] = light1;
        res["SystemAccentColorLight2"] = white;
        res["SystemAccentColorLight3"] = light3;
        res["SystemAccentColorDark1"] = dark1;
        res["SystemAccentColorDark2"] = dark2;
        res["SystemAccentColorDark3"] = dark3;

        var accentBrush = new SolidColorBrush(accent);
        var hoverBrush = new SolidColorBrush(white);
        var pressedBrush = new SolidColorBrush(dark1);
        var onAccentBrush = new SolidColorBrush(onAccent);
        var transparentBrush = new SolidColorBrush(transparent);

        res["AccentFillColorDefaultBrush"] = accentBrush;
        res["AccentFillColorSecondaryBrush"] = hoverBrush;
        res["AccentFillColorTertiaryBrush"] = pressedBrush;
        res["AccentFillColorSelectedTextBackgroundBrush"] = new SolidColorBrush(Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF));
        res["AccentTextFillColorPrimaryBrush"] = new SolidColorBrush(light1);
        res["AccentTextFillColorSecondaryBrush"] = hoverBrush;
        res["AccentTextFillColorTertiaryBrush"] = new SolidColorBrush(light3);
        res["TextOnAccentFillColorPrimaryBrush"] = onAccentBrush;
        res["TextOnAccentFillColorSecondaryBrush"] = onAccentBrush;
        res["TextOnAccentFillColorSelectedTextBrush"] = onAccentBrush;
        res["HyperlinkForeground"] = new SolidColorBrush(light1);

        res["AccentButtonBackground"] = accentBrush;
        res["AccentButtonBackgroundPointerOver"] = hoverBrush;
        res["AccentButtonBackgroundPressed"] = pressedBrush;
        res["AccentButtonForeground"] = onAccentBrush;
        res["AccentButtonForegroundPointerOver"] = onAccentBrush;
        res["AccentButtonForegroundPressed"] = onAccentBrush;
        res["AccentButtonBorderBrush"] = accentBrush;
        res["AccentButtonBorderBrushPointerOver"] = hoverBrush;
        res["AccentButtonBorderBrushPressed"] = pressedBrush;

        res["ToggleSwitchFillOn"] = accentBrush;
        res["ToggleSwitchFillOnPointerOver"] = hoverBrush;
        res["ToggleSwitchFillOnPressed"] = pressedBrush;
        res["ToggleSwitchStrokeOn"] = accentBrush;
        res["ToggleSwitchStrokeOnPointerOver"] = hoverBrush;
        res["ToggleSwitchStrokeOnPressed"] = pressedBrush;
        res["ToggleSwitchKnobFillOn"] = onAccentBrush;
        res["ToggleSwitchKnobFillOnPointerOver"] = onAccentBrush;
        res["ToggleSwitchKnobFillOnPressed"] = onAccentBrush;
        res["ToggleSwitchKnobStrokeOn"] = transparentBrush;

        res["RadioButtonOuterEllipseCheckedFill"] = accentBrush;
        res["RadioButtonOuterEllipseCheckedFillPointerOver"] = hoverBrush;
        res["RadioButtonOuterEllipseCheckedFillPressed"] = pressedBrush;
        res["RadioButtonOuterEllipseCheckedStroke"] = accentBrush;
        res["RadioButtonOuterEllipseCheckedStrokePointerOver"] = hoverBrush;
        res["RadioButtonOuterEllipseCheckedStrokePressed"] = pressedBrush;
        res["RadioButtonCheckGlyphFill"] = onAccentBrush;
        res["RadioButtonCheckGlyphFillPointerOver"] = onAccentBrush;
        res["RadioButtonCheckGlyphFillPressed"] = onAccentBrush;
        res["RadioButtonCheckGlyphStroke"] = transparentBrush;
        res["RadioButtonCheckGlyphStrokePointerOver"] = transparentBrush;
        res["RadioButtonCheckGlyphStrokePressed"] = transparentBrush;
        res["RadioButtonCheckGlyphStrokeChecked"] = transparentBrush;
        res["RadioButtonCheckGlyphStrokeCheckedPointerOver"] = transparentBrush;
        res["RadioButtonCheckGlyphStrokeCheckedPressed"] = transparentBrush;

        res["SliderTrackValueFill"] = accentBrush;
        res["SliderTrackValueFillPointerOver"] = hoverBrush;
        res["SliderTrackValueFillPressed"] = pressedBrush;
        res["SliderTrackFill"] = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
        res["SliderTrackFillPointerOver"] = new SolidColorBrush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));
        res["SliderTrackFillPressed"] = new SolidColorBrush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));
        res["SliderThumbBackground"] = hoverBrush;
        res["SliderThumbBackgroundPointerOver"] = hoverBrush;
        res["SliderThumbBackgroundPressed"] = new SolidColorBrush(light3);
        res["SliderOuterThumbBackground"] = new SolidColorBrush(Color.FromArgb(0xFF, 0x26, 0x2B, 0x36));

        res["TextControlBorderBrushFocused"] = new SolidColorBrush(Color.FromArgb(0x88, 0xF0, 0xF3, 0xF8));
        res["TextControlSelectionHighlightColor"] = new SolidColorBrush(Color.FromArgb(0xFF, 0x47, 0x55, 0x69));
        res["TextControlSelectionHighlightColorWhenNotFocused"] = new SolidColorBrush(Color.FromArgb(0xFF, 0x33, 0x41, 0x55));

        res["ContentDialogBackground"] = new SolidColorBrush(Color.FromArgb(0xFF, 0x16, 0x18, 0x1F));
        res["ContentDialogTopOverlay"] = new SolidColorBrush(Color.FromArgb(0xFF, 0x16, 0x18, 0x1F));
        res["ContentDialogBorderBrush"] = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
        res["ContentDialogSeparatorBorderBrush"] = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
    }

    private void OnMenuExit(object sender, RoutedEventArgs e) => ForceExitApplication();

    private void ForceExitApplication()
    {
        if (App.Instance is not null)
            App.Instance.ExitApplication();
        else
            Close();
    }

    // ====================== I/O range & on-screen annotations ======================

    private void SetInPoint()
    {
        if (!HasActiveMedia || _isPhoto) return;
        long posUs = (long)Math.Max(0, ActivePositionUs);
        _inPointUs = posUs;
        if (_outPointUs.HasValue && _outPointUs.Value < posUs)
            _outPointUs = null;
        Timeline.SetInOutRange(posUs / 1_000_000.0, _outPointUs.HasValue ? _outPointUs.Value / 1_000_000.0 : null);
        ShowHud(MarkerGlyph, $"In  {FormatClock(posUs)}");
    }

    private void SetOutPoint()
    {
        if (!HasActiveMedia || _isPhoto) return;
        long posUs = (long)Math.Max(0, ActivePositionUs);
        if (!_inPointUs.HasValue)
            _inPointUs = 0;
        if (posUs < _inPointUs.Value)
        {
            _outPointUs = _inPointUs.Value;
            _inPointUs = posUs;
        }
        else
        {
            _outPointUs = posUs;
        }
        Timeline.SetInOutRange(_inPointUs.Value / 1_000_000.0, _outPointUs.Value / 1_000_000.0);
        ShowHud(MarkerGlyph, $"Out  {FormatClock(posUs)}");
    }

    private void ClearInOutRange(bool withHud = false)
    {
        if (!_inPointUs.HasValue && !_outPointUs.HasValue) return;
        _inPointUs = null;
        _outPointUs = null;
        Timeline.SetInOutRange(null, null);
        if (withHud) ShowHud(MarkerGlyph, Loc.CurrentLanguage == "ru" ? "I/O сброшено" : "I/O cleared");
    }

    private void OnAnnotationPencilClick(object sender, RoutedEventArgs e)
    {
        if (!HasActiveMedia || _isPhoto || !ActiveHasVideo) return;
        if (_annotationMode)
        {
            ExitAnnotationMode(clearPending: false);
            return;
        }
        PauseForMarkerEditing();
        _annotatingExistingMarker = null;
        _annotationMode = true;
        AnnotationToolbar.Visibility = Visibility.Visible;
        AnnotationCanvas.IsHitTestVisible = true;
        UpdateAnnotationToolbarState();
        _lastAnnotationRenderKey = "";
        UpdateVisibleAnnotations(ActivePositionUs);
    }

    private void EnterAnnotationModeForMarker(Marker marker)
    {
        if (!HasActiveMedia || _isPhoto || !ActiveHasVideo) return;
        PauseForMarkerEditing();
        DoSeek(marker.TimeUs);
        _annotatingExistingMarker = marker;
        _pendingAnnotations.Clear();
        if (marker.Annotations is not null)
        {
            foreach (var a in marker.Annotations)
            {
                _pendingAnnotations.Add(new MarkerAnnotation
                {
                    Shape = a.Shape,
                    X = a.X,
                    Y = a.Y,
                    W = a.W,
                    H = a.H,
                    Thickness = a.Thickness,
                    Color = a.Color,
                });
            }
        }
        _selectedMarkerColor = marker.Color;
        UpdateSelectedMarkerColorUi();
        _annotationMode = true;
        AnnotationToolbar.Visibility = Visibility.Visible;
        AnnotationCanvas.IsHitTestVisible = true;
        UpdateAnnotationToolbarState();
        _lastAnnotationRenderKey = "";
        UpdateVisibleAnnotations(marker.TimeUs);
    }

    private void ExitAnnotationMode(bool clearPending)
    {
        if (_annotatingExistingMarker is not null && !clearPending && _markersPath is not null)
        {
            _annotatingExistingMarker.Annotations = _pendingAnnotations.Select(a => new MarkerAnnotation
            {
                Shape = a.Shape,
                X = a.X,
                Y = a.Y,
                W = a.W,
                H = a.H,
                Thickness = a.Thickness,
                Color = a.Color,
            }).ToList();
            MarkerStore.Save(_markersPath, _markers);
            _markersDirtyForEmbed = true;
            _annotatingExistingMarker = null;
            _pendingAnnotations.Clear();
            PopulateDrawerMarkers();
        }
        else
        {
            _annotatingExistingMarker = null;
            if (clearPending) _pendingAnnotations.Clear();
        }

        _annotationMode = false;
        _isDrawingAnnotation = false;
        _liveDraftAnnotation = null;
        AnnotationToolbar.Visibility = Visibility.Collapsed;
        AnnotationCanvas.IsHitTestVisible = false;
        UpdateAnnotationToolbarState();
        _lastAnnotationRenderKey = "";
        UpdateVisibleAnnotations(ActivePositionUs);
    }

    private void UpdateAnnotationToolbarState()
    {
        var activeBg = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
        var activeBorder = new SolidColorBrush(Color.FromArgb(0x88, 0xF0, 0xF3, 0xF8));
        var idleBg = TransparentBrush;
        var idleBorder = TransparentBrush;

        AnnotationRectBtn.Background = _annotationShape == AnnotationShape.Rect ? activeBg : idleBg;
        AnnotationRectBtn.BorderBrush = _annotationShape == AnnotationShape.Rect ? activeBorder : idleBorder;
        AnnotationEllipseBtn.Background = _annotationShape == AnnotationShape.Ellipse ? activeBg : idleBg;
        AnnotationEllipseBtn.BorderBrush = _annotationShape == AnnotationShape.Ellipse ? activeBorder : idleBorder;

        AnnotationThinBtn.Background = _annotationThickness == 1 ? activeBg : idleBg;
        AnnotationThinBtn.BorderBrush = _annotationThickness == 1 ? activeBorder : idleBorder;
        AnnotationMedBtn.Background = _annotationThickness == 2 ? activeBg : idleBg;
        AnnotationMedBtn.BorderBrush = _annotationThickness == 2 ? activeBorder : idleBorder;
        AnnotationThickBtn.Background = _annotationThickness == 3 ? activeBg : idleBg;
        AnnotationThickBtn.BorderBrush = _annotationThickness == 3 ? activeBorder : idleBorder;

        bool hasOrActive = _annotationMode || _pendingAnnotations.Count > 0;
        AnnotationPencilButton.Background = hasOrActive
            ? new SolidColorBrush(Color.FromArgb(0xFF, 0xF0, 0xF3, 0xF8))
            : new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
        AnnotationPencilIcon.Foreground = hasOrActive
            ? new SolidColorBrush(Color.FromArgb(0xFF, 0x0B, 0x0D, 0x12))
            : GetBrush("PlayerText", Color.FromArgb(0xFF, 0xF4, 0xF6, 0xFA));
    }

    private void OnAnnotationRectClick(object sender, RoutedEventArgs e)
    {
        _annotationShape = AnnotationShape.Rect;
        UpdateAnnotationToolbarState();
    }

    private void OnAnnotationEllipseClick(object sender, RoutedEventArgs e)
    {
        _annotationShape = AnnotationShape.Ellipse;
        UpdateAnnotationToolbarState();
    }

    private void OnAnnotationThinClick(object sender, RoutedEventArgs e)
    {
        _annotationThickness = 1;
        UpdateAnnotationToolbarState();
    }

    private void OnAnnotationMedClick(object sender, RoutedEventArgs e)
    {
        _annotationThickness = 2;
        UpdateAnnotationToolbarState();
    }

    private void OnAnnotationThickClick(object sender, RoutedEventArgs e)
    {
        _annotationThickness = 3;
        UpdateAnnotationToolbarState();
    }

    private void OnAnnotationUndoClick(object sender, RoutedEventArgs e)
    {
        if (_pendingAnnotations.Count > 0)
        {
            _pendingAnnotations.RemoveAt(_pendingAnnotations.Count - 1);
            _lastAnnotationRenderKey = "";
            UpdateVisibleAnnotations(ActivePositionUs);
        }
    }

    private void OnAnnotationClearClick(object sender, RoutedEventArgs e)
    {
        _pendingAnnotations.Clear();
        _liveDraftAnnotation = null;
        _lastAnnotationRenderKey = "";
        UpdateVisibleAnnotations(ActivePositionUs);
    }

    private void OnAnnotationDoneClick(object sender, RoutedEventArgs e)
    {
        if (_annotatingExistingMarker is null && _pendingAnnotations.Count > 0)
        {
            // Commit drawn annotations immediately into a new marker so pressing "Done" never loses work.
            string note = MarkerNoteInput.Text.Trim();
            MarkerNoteInput.Text = "";
            AddMarker(_selectedMarkerColor, note, withHud: true);
            return;
        }
        ExitAnnotationMode(clearPending: false);
    }

    private Rect GetVideoFrameDisplayRect()
    {
        double vw = VideoPanel.ActualWidth;
        double vh = VideoPanel.ActualHeight;
        if (vw <= 0 || vh <= 0 || ActiveMediaInfo is not { Width: > 0, Height: > 0 } info)
            return new Rect(0, 0, Math.Max(1, vw), Math.Max(1, vh));

        double vidW = info.DisplayWidth;
        double vidH = info.DisplayHeight;
        double scale = Math.Min(vw / vidW, vh / vidH);
        double zoom = _renderer?.Zoom ?? 1f;
        double sx = Math.Max(1.0, VideoPanel.CompositionScaleX);
        double sy = Math.Max(1.0, VideoPanel.CompositionScaleY);
        double panX = (_renderer?.PanX ?? 0f) / sx;
        double panY = (_renderer?.PanY ?? 0f) / sy;

        double dw = Math.Max(1.0, vidW * scale * zoom);
        double dh = Math.Max(1.0, vidH * scale * zoom);
        double dx = (vw - dw) * 0.5 + panX;
        double dy = (vh - dh) * 0.5 + panY;
        return new Rect(dx, dy, dw, dh);
    }

    private void OnAnnotationPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_annotationMode) return;
        var pt = e.GetCurrentPoint(AnnotationCanvas);
        if (!pt.Properties.IsLeftButtonPressed) return;

        var rect = GetVideoFrameDisplayRect();
        double nx = Math.Clamp((pt.Position.X - rect.X) / rect.Width, 0.0, 1.0);
        double ny = Math.Clamp((pt.Position.Y - rect.Y) / rect.Height, 0.0, 1.0);

        _isDrawingAnnotation = true;
        _drawStartNorm = new Point(nx, ny);
        _liveDraftAnnotation = new MarkerAnnotation
        {
            Shape = _annotationShape,
            X = (float)nx,
            Y = (float)ny,
            W = 0.002f,
            H = 0.002f,
            Thickness = _annotationThickness,
            Color = _selectedMarkerColor,
        };
        AnnotationCanvas.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnAnnotationPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_annotationMode || !_isDrawingAnnotation || _liveDraftAnnotation is null) return;
        var pt = e.GetCurrentPoint(AnnotationCanvas);
        var rect = GetVideoFrameDisplayRect();
        double nx = Math.Clamp((pt.Position.X - rect.X) / rect.Width, 0.0, 1.0);
        double ny = Math.Clamp((pt.Position.Y - rect.Y) / rect.Height, 0.0, 1.0);

        double x0 = Math.Min(_drawStartNorm.X, nx);
        double y0 = Math.Min(_drawStartNorm.Y, ny);
        double w = Math.Max(0.004, Math.Abs(nx - _drawStartNorm.X));
        double h = Math.Max(0.004, Math.Abs(ny - _drawStartNorm.Y));

        _liveDraftAnnotation.X = (float)x0;
        _liveDraftAnnotation.Y = (float)y0;
        _liveDraftAnnotation.W = (float)w;
        _liveDraftAnnotation.H = (float)h;

        _lastAnnotationRenderKey = "";
        UpdateVisibleAnnotations(ActivePositionUs);
        e.Handled = true;
    }

    private void OnAnnotationPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDrawingAnnotation) return;
        _isDrawingAnnotation = false;
        AnnotationCanvas.ReleasePointerCapture(e.Pointer);

        if (_liveDraftAnnotation is not null && (_liveDraftAnnotation.W >= 0.01f || _liveDraftAnnotation.H >= 0.01f))
            _pendingAnnotations.Add(_liveDraftAnnotation);
        _liveDraftAnnotation = null;
        _lastAnnotationRenderKey = "";
        UpdateVisibleAnnotations(ActivePositionUs);
        e.Handled = true;
    }

    private void UpdateVisibleAnnotations(double posUs)
    {
        if (!_mediaOpen || _isPhoto || !ActiveHasVideo)
        {
            if (AnnotationCanvas.Children.Count > 0)
            {
                AnnotationCanvas.Children.Clear();
                _lastAnnotationRenderKey = "";
            }
            return;
        }

        var rect = GetVideoFrameDisplayRect();
        if (rect.Width <= 1 || rect.Height <= 1) return;

        var activeList = new List<MarkerAnnotation>();
        var keySb = new System.Text.StringBuilder(64);
        keySb.Append((int)Math.Round(rect.X)).Append(',').Append((int)Math.Round(rect.Y)).Append(',')
             .Append((int)Math.Round(rect.Width)).Append(',').Append((int)Math.Round(rect.Height)).Append('|');

        if (_annotationMode || _pendingAnnotations.Count > 0)
        {
            keySb.Append("P").Append(_pendingAnnotations.Count);
            activeList.AddRange(_pendingAnnotations);
            if (_liveDraftAnnotation is not null)
            {
                keySb.Append('D').Append((int)(_liveDraftAnnotation.X * 1000)).Append(',')
                     .Append((int)(_liveDraftAnnotation.Y * 1000)).Append(',')
                     .Append((int)(_liveDraftAnnotation.W * 1000)).Append(',')
                     .Append((int)(_liveDraftAnnotation.H * 1000));
                activeList.Add(_liveDraftAnnotation);
            }
        }
        else if (_markers.Markers.Count > 0)
        {
            for (int i = 0; i < _markers.Markers.Count; i++)
            {
                var m = _markers.Markers[i];
                if (m.Annotations is null || m.Annotations.Count == 0) continue;
                bool visible = m.DurationUs > 0
                    ? (posUs >= m.TimeUs - 50_000 && posUs <= m.TimeUs + m.DurationUs + 50_000)
                    : Math.Abs(posUs - m.TimeUs) <= 450_000;
                if (visible)
                {
                    keySb.Append(m.Id).Append(';');
                    activeList.AddRange(m.Annotations);
                }
            }
        }

        if (activeList.Count == 0)
        {
            if (AnnotationCanvas.Children.Count > 0)
            {
                AnnotationCanvas.Children.Clear();
                _lastAnnotationRenderKey = "";
            }
            return;
        }

        string key = keySb.ToString();
        if (key == _lastAnnotationRenderKey) return;
        _lastAnnotationRenderKey = key;

        AnnotationCanvas.Children.Clear();
        var shadowBrush = new SolidColorBrush(Color.FromArgb(0x88, 0x00, 0x00, 0x00));
        foreach (var a in activeList)
        {
            double x = rect.X + a.X * rect.Width;
            double y = rect.Y + a.Y * rect.Height;
            double w = Math.Max(4.0, a.W * rect.Width);
            double h = Math.Max(4.0, a.H * rect.Height);
            double stroke = a.Thickness switch { 1 => 2.2, 3 => 7.0, _ => 4.2 };
            var brush = new SolidColorBrush(ColorOf(a.Color));

            if (a.Shape == AnnotationShape.Ellipse)
            {
                var shadow = new Ellipse
                {
                    Width = w,
                    Height = h,
                    Stroke = shadowBrush,
                    StrokeThickness = stroke + 2.5,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(shadow, x);
                Canvas.SetTop(shadow, y);
                AnnotationCanvas.Children.Add(shadow);

                var el = new Ellipse
                {
                    Width = w,
                    Height = h,
                    Stroke = brush,
                    StrokeThickness = stroke,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(el, x);
                Canvas.SetTop(el, y);
                AnnotationCanvas.Children.Add(el);
            }
            else
            {
                var shadow = new Border
                {
                    Width = w,
                    Height = h,
                    CornerRadius = new CornerRadius(6),
                    BorderBrush = shadowBrush,
                    BorderThickness = new Thickness(stroke + 2.0),
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(shadow, x - 1);
                Canvas.SetTop(shadow, y - 1);
                AnnotationCanvas.Children.Add(shadow);

                var box = new Border
                {
                    Width = w,
                    Height = h,
                    CornerRadius = new CornerRadius(5),
                    BorderBrush = brush,
                    BorderThickness = new Thickness(stroke),
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(box, x);
                Canvas.SetTop(box, y);
                AnnotationCanvas.Children.Add(box);
            }
        }
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_embeddingInProgress && _markersDirtyForEmbed && _markersPath is not null && MarkerStore.CanEmbed(_markersPath))
        {
            args.Cancel = true;
            _ = EmbedPendingMarkersAndCloseAsync();
        }
    }

    private async Task EmbedPendingMarkersAsync()
    {
        if (_embeddingInProgress || !_markersDirtyForEmbed || _markersPath is null || !MarkerStore.CanEmbed(_markersPath))
            return;

        _embeddingInProgress = true;
        _markersDirtyForEmbed = false;
        ClearInOutRange();
        ExitAnnotationMode(clearPending: true);
        string targetPath = _markersPath;
        long durUs = (long)Math.Max(0, ActiveDurationUs);
        var snapshot = new MarkerFile
        {
            Version = _markers.Version,
            MediaFile = _markers.MediaFile,
            MediaSize = _markers.MediaSize,
            MediaMtimeTicks = _markers.MediaMtimeTicks,
            Markers = _markers.Markers.Select(m => new Marker
            {
                Id = m.Id,
                TimeUs = m.TimeUs,
                DurationUs = m.DurationUs,
                Color = m.Color,
                Note = m.Note,
                Annotations = m.Annotations?.Select(a => new MarkerAnnotation
                {
                    Shape = a.Shape,
                    X = a.X,
                    Y = a.Y,
                    W = a.W,
                    H = a.H,
                    Thickness = a.Thickness,
                    Color = a.Color,
                }).ToList() ?? new List<MarkerAnnotation>(),
                CreatedAt = m.CreatedAt,
            }).ToList(),
        };

        // Release all open FFmpeg handles on the target file so atomic replacement succeeds.
        var oldPlayer = _player; _player = null;
        var oldBraw = _brawPlayer; _brawPlayer = null;
        DisposeWaveformBuilder();
        DisposeThumbnailer();

        bool hudShown = false;
        var hudDelayTimer = CreateTimer(TimeSpan.FromMilliseconds(250), () =>
        {
            if (_embeddingInProgress && !_closing)
            {
                hudShown = true;
                ShowHud(MarkerGlyph, Loc.T("markers.embedding"), sticky: true);
            }
        });
        hudDelayTimer.Start();

        try
        {
            await Task.Run(() =>
            {
                try { oldPlayer?.Dispose(); } catch { }
                try { oldBraw?.Dispose(); } catch { }
                MarkerStore.EmbedIntoMedia(targetPath, snapshot, durUs);
            });
        }
        finally
        {
            hudDelayTimer.Stop();
            _embeddingInProgress = false;
            if (hudShown && !_closing)
                FadeOutHud();
        }
    }

    private async Task EmbedPendingMarkersAndCloseAsync()
    {
        await EmbedPendingMarkersAsync();
        if (!_closing) Close();
    }

    private async Task EmbedPendingMarkersThenOpenAsync(string nextPath)
    {
        await EmbedPendingMarkersAsync();
        if (!_closing) OpenPath(nextPath);
    }

    public void WakeFromWarmStart(string? path)
    {
        if (_closing) return;
        bool hasFile = !string.IsNullOrWhiteSpace(path) && File.Exists(path);

        BringToForeground();

        if (hasFile)
            OpenFile(path!);
    }

    public void BringToForeground()
    {
        if (_closing) return;
        try
        {
            if (AppWindow.Presenter is OverlappedPresenter op && op.State == OverlappedPresenterState.Minimized)
                op.Restore();

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            ShowWindow(hwnd, 9); // SW_RESTORE

            IntPtr fg = GetForegroundWindow();
            uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
            uint myThread = GetCurrentThreadId();
            bool attached = false;
            if (fgThread != 0 && fgThread != myThread)
                attached = AttachThreadInput(myThread, fgThread, true);

            try
            {
                // Brief topmost toggle guarantees Z-order promotion even when another app had focus.
                SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0002 | 0x0001 | 0x0040); // HWND_TOPMOST
                SetWindowPos(hwnd, new IntPtr(-2), 0, 0, 0, 0, 0x0002 | 0x0001 | 0x0040); // HWND_NOTOPMOST
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
            }
            finally
            {
                if (attached)
                    AttachThreadInput(myThread, fgThread, false);
            }

            Activate();
        }
        catch { }
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    // Give the photo window its own AppUserModelID so Windows Taskbar displays it as a separate icon
    // (icons\file_photo.ico) instead of merging it with the video/audio player taskbar button.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr p;
        public IntPtr p2;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        int GetCount(out uint cProps);
        int GetAt(uint iProp, out PropertyKey pkey);
        int GetValue(ref PropertyKey key, out PropVariant pv);
        int SetValue(ref PropertyKey key, ref PropVariant pv);
        int Commit();
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, out IPropertyStore propertyStore);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    private static void TryConfigurePhotoTaskbarIdentity(IntPtr hwnd)
    {
        try
        {
            var iid = new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store is null)
                return;
            try
            {
                var pkey = new PropertyKey { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
                var pv = new PropVariant { vt = 31 /* VT_LPWSTR */, p = Marshal.StringToCoTaskMemUni("ProPlayer.PhotoViewer") };
                try
                {
                    store.SetValue(ref pkey, ref pv);
                    store.Commit();
                }
                finally
                {
                    PropVariantClear(ref pv);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
        }
        catch { }
    }

    // ====================== window ======================

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (_closing || (!args.DidPositionChange && !args.DidSizeChange)) return;
        if (!_mediaOpen || _fullscreen) return;
        if (Environment.TickCount64 - _lastProgrammaticMoveTick < 350) return;
        if (AppWindow.Presenter is not OverlappedPresenter op || op.State != OverlappedPresenterState.Restored) return;

        bool isAudio = !_isPhoto && !ActiveHasVideo;
        bool isPhoto = _isPhoto;
        if (!isAudio && !isPhoto) return;

        var pos = AppWindow.Position;
        var sz = AppWindow.Size;
        if (sz.Width < 360 || sz.Height < 220) return;

        _pendingSavedBounds = new SavedWindowBounds { X = pos.X, Y = pos.Y, Width = sz.Width, Height = sz.Height };
        _pendingSavedIsPhoto = isPhoto;
        _boundsSaveTimer?.Stop();
        _boundsSaveTimer?.Start();
    }

    private void FlushPendingWindowBounds()
    {
        _boundsSaveTimer?.Stop();
        if (_pendingSavedBounds is null) return;
        if (_pendingSavedIsPhoto)
            _settings.PhotoWindowBounds = _pendingSavedBounds;
        else
            _settings.AudioWindowBounds = _pendingSavedBounds;
        _pendingSavedBounds = null;
        SettingsStore.Save(_settings);
    }

    private void MoveAndResizeProgrammatic(RectInt32 rect)
    {
        _lastProgrammaticMoveTick = Environment.TickCount64;
        AppWindow.MoveAndResize(rect);
    }

    private void MoveAndResizeProgrammatic(SavedWindowBounds b) =>
        MoveAndResizeProgrammatic(new RectInt32(b.X, b.Y, b.Width, b.Height));

    private static bool IsValidSavedBounds(SavedWindowBounds? b)
    {
        if (b is null || b.Width < 360 || b.Height < 220) return false;
        try
        {
            var displays = DisplayArea.FindAll();
            int cx = b.X + b.Width / 2;
            int cy = b.Y + b.Height / 2;
            for (int i = 0; i < displays.Count; i++)
            {
                var wa = displays[i].WorkArea;
                if (cx >= wa.X && cx <= wa.X + wa.Width && cy >= wa.Y && cy <= wa.Y + wa.Height)
                    return true;
            }
        }
        catch { }
        return false;
    }

    private void ApplyAudioWindowBounds(int defaultClientW, int defaultClientH)
    {
        if (IsValidSavedBounds(_settings.AudioWindowBounds))
        {
            MoveAndResizeProgrammatic(_settings.AudioWindowBounds!);
            return;
        }
        ApplyFixedWindowSize(defaultClientW, defaultClientH);
    }

    private void ApplyPhotoWindowBounds(double photoAspect)
    {
        if (photoAspect <= 0 || double.IsNaN(photoAspect) || double.IsInfinity(photoAspect))
            photoAspect = 16.0 / 9.0;

        if (IsValidSavedBounds(_settings.PhotoWindowBounds))
        {
            var b = _settings.PhotoWindowBounds!;
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            int borderW = 0, borderH = 0;
            if (GetClientRect(hwnd, out var client) && client.Right > client.Left && GetWindowRect(hwnd, out var window))
            {
                borderW = Math.Max(0, (window.Right - window.Left) - (client.Right - client.Left));
                borderH = Math.Max(0, (window.Bottom - window.Top) - (client.Bottom - client.Top));
            }
            double cw = Math.Max(1, b.Width - borderW);
            double ch = Math.Max(1, b.Height - borderH);
            double winAspect = cw / ch;
            double fillRatio = photoAspect > winAspect ? (winAspect / photoAspect) : (photoAspect / winAspect);

            // If user's saved window leaves too much empty letterbox/pillarbox space (>40%),
            // reset to tight borderless aspect sizing for this photo.
            if (fillRatio >= 0.60)
            {
                MoveAndResizeProgrammatic(b);
                return;
            }
        }

        ApplyWindowSize(photoAspect);
    }

    private void ApplyWindowSize(double aspect)
    {
        if (aspect <= 0 || double.IsNaN(aspect) || double.IsInfinity(aspect)) aspect = 16.0 / 9.0;

        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;

        double targetArea = area.Width * (double)area.Height * 0.5;
        double h = Math.Sqrt(targetArea / aspect);
        double w = h * aspect;

        double maxW = area.Width * 0.96;
        double maxH = area.Height * 0.96;
        if (w > maxW) { w = maxW; h = w / aspect; }
        if (h > maxH) { h = maxH; w = h * aspect; }

        int iw = Math.Max(480, (int)Math.Round(w));
        int ih = Math.Max(320, (int)Math.Round(h));

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        int borderW = 0, borderH = 0;
        if (GetClientRect(hwnd, out var client) && client.Right > client.Left && GetWindowRect(hwnd, out var window))
        {
            borderW = Math.Max(0, (window.Right - window.Left) - (client.Right - client.Left));
            borderH = Math.Max(0, (window.Bottom - window.Top) - (client.Bottom - client.Top));
        }

        int x = area.X + (area.Width - iw - borderW) / 2;
        int y = area.Y + (area.Height - ih - borderH) / 2;
        MoveAndResizeProgrammatic(new RectInt32(x, y, iw + borderW, ih + borderH));
    }

    private void ApplyFixedWindowSize(int clientWidth, int clientHeight)
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;

        int maxW = Math.Max(320, (int)Math.Round(area.Width * 0.96));
        int maxH = Math.Max(200, (int)Math.Round(area.Height * 0.96));
        int iw = Math.Clamp(clientWidth, 320, maxW);
        int ih = Math.Clamp(clientHeight, 200, maxH);

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        int borderW = 0, borderH = 0;
        if (GetClientRect(hwnd, out var client) && client.Right > client.Left && GetWindowRect(hwnd, out var window))
        {
            borderW = Math.Max(0, (window.Right - window.Left) - (client.Right - client.Left));
            borderH = Math.Max(0, (window.Bottom - window.Top) - (client.Bottom - client.Top));
        }

        int x = area.X + (area.Width - iw - borderW) / 2;
        int y = area.Y + (area.Height - ih - borderH) / 2;
        MoveAndResizeProgrammatic(new RectInt32(x, y, iw + borderW, ih + borderH));
    }

    private void SetCaptionButtonsVisible(bool visible)
    {
        if (_captionButtonsVisible == visible) return;
        _captionButtonsVisible = visible;
        try
        {
            var tb = AppWindow.TitleBar;
            tb.PreferredHeightOption = visible ? TitleBarHeightOption.Standard : TitleBarHeightOption.Collapsed;
            if (visible)
            {
                tb.ButtonForegroundColor = Color.FromArgb(235, 255, 255, 255);
                tb.ButtonInactiveForegroundColor = Color.FromArgb(110, 255, 255, 255);
                tb.ButtonHoverForegroundColor = Color.FromArgb(255, 255, 255, 255);
                tb.ButtonPressedForegroundColor = Color.FromArgb(255, 255, 255, 255);
                tb.ButtonHoverBackgroundColor = Color.FromArgb(28, 255, 255, 255);
                tb.ButtonPressedBackgroundColor = Color.FromArgb(48, 255, 255, 255);
            }
            else
            {
                var tr = Microsoft.UI.Colors.Transparent;
                tb.ButtonForegroundColor = tr;
                tb.ButtonInactiveForegroundColor = tr;
                tb.ButtonHoverForegroundColor = tr;
                tb.ButtonPressedForegroundColor = tr;
                tb.ButtonHoverBackgroundColor = tr;
                tb.ButtonPressedBackgroundColor = tr;
            }
        }
        catch { }
    }

    private void ToggleVideoWaveform()
    {
        if (!_mediaOpen || _isPhoto || !ActiveHasVideo || ActiveMediaInfo is not { AudioStreams: > 0 })
            return;

        _videoWaveformEnabled = !_videoWaveformEnabled;
        if (_videoWaveformEnabled)
        {
            VideoWaveformBox.Background = _settings.SolidFillUi ? SolidFillBarBrush : FloatingBarBrush;
            VideoWaveformBox.Visibility = Visibility.Visible;
            VideoWaveformView.SetMarkers(_markers.Markers);
            VideoWaveformView.SetPosition(ActivePositionUs / 1_000_000.0);
            if (_waveformBuilder is null && _currentPath is not null)
                StartWaveformBuilder(_currentPath, ActiveDurationUs / 1_000_000.0, _currentSourceProfile.IsSlow);
        }
        else
        {
            VideoWaveformBox.Visibility = Visibility.Collapsed;
        }
        UpdateSubtitleShift(animate: true);
    }

    private void StartWaveformBuilderDeferred(string path, double fallbackDurSec, bool isSlow, CancellationToken ct)
    {
        DisposeWaveformBuilder();
        _ = StartWaveformBuilderAfterDelayAsync(path, fallbackDurSec, isSlow, ct);
    }

    private async Task StartWaveformBuilderAfterDelayAsync(string path, double fallbackDurSec, bool isSlow, CancellationToken ct)
    {
        try
        {
            await Task.Delay(220, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (_closing || ct.IsCancellationRequested || !string.Equals(_currentPath, path, StringComparison.OrdinalIgnoreCase))
            return;
        StartWaveformBuilder(path, fallbackDurSec, isSlow);
    }

    private void StartWaveformBuilder(string path, double fallbackDurSec, bool isSlow)
    {
        DisposeWaveformBuilder();
        var wb = new WaveformBuilder();
        wb.Updated += (peaks, count, dur) =>
        {
            if (!ReferenceEquals(_waveformBuilder, wb)) return;
            double d = dur > 0 ? dur : fallbackDurSec;
            WaveformView.SetPeaks(peaks, count, WaveformBuilder.PeaksPerSecond, d);
            VideoWaveformView.SetPeaks(peaks, count, WaveformBuilder.PeaksPerSecond, d);
        };
        _waveformBuilder = wb;
        wb.Start(path, fallbackDurSec, DispatcherQueue, isSlow);
    }

    private void InitDeferredShellServices(IntPtr hwnd)
    {
        if (_closing) return;
        try
        {
            _taskbar ??= new TaskbarStatusService(hwnd);
            if (_smtc is null && !_isPhotoWindow)
            {
                var smtc = new SmtcService(hwnd, DispatcherQueue);
                smtc.PlayRequested += (_, _) => { if (HasActiveMedia && !IsAnyPlaying) TogglePlay(); };
                smtc.PauseRequested += (_, _) => { if (IsAnyPlaying) TogglePlay(); };
                smtc.StopRequested += (_, _) =>
                {
                    if (_brawPlayer is not null)
                    {
                        _brawPlayer.Pause();
                        _brawPlayer.Seek(0);
                        SetPlayButtonState(false);
                        _smtc?.SetPlaybackState(false, true);
                        _taskbar?.SetPlaybackState(hasMedia: true, isPlaying: false);
                    }
                    else if (_player is not null)
                    {
                        _player.Pause();
                        _player.Seek(0);
                        SetPlayButtonState(false);
                        _smtc?.SetPlaybackState(false, true);
                        _taskbar?.SetPlaybackState(hasMedia: true, isPlaying: false);
                    }
                };
                smtc.NextRequested += (_, _) => { if (_isPhoto) StepPhoto(1); else SeekBy(5_000_000); };
                smtc.PreviousRequested += (_, _) => { if (_isPhoto) StepPhoto(-1); else SeekBy(-5_000_000); };
                _smtc = smtc;
            }
            if (_mediaOpen && !_isPhoto && _currentPath is not null && ActiveMediaInfo is { } info)
            {
                string name = System.IO.Path.GetFileNameWithoutExtension(_currentPath);
                _smtc?.SetMedia(name, info.ShortLabel, isAudioOnly: !info.HasVideo);
                _smtc?.SetPlaybackState(IsAnyPlaying, hasMedia: true);
                _taskbar?.SetPlaybackState(hasMedia: true, isPlaying: IsAnyPlaying);
            }
        }
        catch { }
    }

    private static void DisposePlayerAsync(IDisposable? player)
    {
        if (player is null) return;
        try
        {
            if (player is VideoPlayer vp) vp.Pause();
            else if (player is BrawPlayer bp) bp.Pause();
        }
        catch { }
        _ = Task.Run(() =>
        {
            try { player.Dispose(); } catch { }
        });
    }

    private void DisposeWaveformBuilder()
    {
        var wb = _waveformBuilder;
        _waveformBuilder = null;
        wb?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out Rect32 rect);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect32 rect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _closing = true;
        RestoreCursor();
        _shuttleTimer.Stop();
        if (_settings.SaveProjectorsOnExit)
        {
            _settings.SavedProjectorDisplays = _projectors.Select(p => p.DisplayKey).Distinct().ToList();
            SettingsStore.Save(_settings);
        }
        else if (_settings.SavedProjectorDisplays.Count > 0)
        {
            _settings.SavedProjectorDisplays.Clear();
            SettingsStore.Save(_settings);
        }

        CloseAllProjectors();

        CompositionTarget.Rendering -= OnRendering;
        CancelMediaOpen();
        CancelPhotoLoad();
        CancelFilmstripLoad();
        CancelWhisperTranscription();
        ImageLoader.ClearCache();
        DisposeWaveformBuilder();
        _brawPlayer?.Dispose();
        _brawPlayer = null;
        _player?.Dispose();
        _player = null;
        _taskbar?.Dispose();
        _taskbar = null;
        _smtc?.Dispose();
        _renderer?.Dispose();
        _renderer = null;
        DisposeThumbnailer();
        _hideTimer.Stop();
        _toastHideTimer.Stop();
        _toastCollapseTimer.Stop();
        _hudHoldTimer.Stop();
        _hudCollapseTimer.Stop();
        _drawerCollapseTimer.Stop();
        _thumbCollapseTimer.Stop();
        _dropHideTimer.Stop();
        _tapTimer.Stop();
        _bufferingDelayTimer.Stop();
        _thumbDebounceTimer.Stop();
        _initialActivateTimer.Stop();
        HideBufferingOverlay();
    }

    // ====================== helpers ======================

    private static Brush CreateFloatingBarBrush()
    {
        // Deep Smoked Glass: slightly lighter at top, denser dark graphite toward bottom
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x9E, 0x0B, 0x0D, 0x13), Offset = 0.00 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0xB4, 0x08, 0x0A, 0x0F), Offset = 1.00 });
        return brush;
    }

    private static Brush CreateFullWidthBarBrush()
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x00, 0x08, 0x0A, 0x0E), Offset = 0.00 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x0A, 0x08, 0x0A, 0x0E), Offset = 0.18 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x22, 0x08, 0x0A, 0x0E), Offset = 0.38 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x4A, 0x08, 0x0A, 0x0E), Offset = 0.60 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x78, 0x08, 0x0A, 0x0E), Offset = 0.82 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0xA6, 0x08, 0x0A, 0x0E), Offset = 1.00 });
        return brush;
    }

    private void ResetAudioCoverArt()
    {
        AudioCoverImage.Source = null;
        AudioCoverBlurBg.Source = null;
        AudioCoverFrame.Visibility = Visibility.Collapsed;
        AudioCoverBlurBg.Visibility = Visibility.Collapsed;
        AudioCoverBackdropScrim.Visibility = Visibility.Collapsed;
        WaveformView.HighContrast = false;
    }

    private async Task LoadAudioCoverArtAsync(string path, byte[]? preloadedBytes, CancellationToken ct)
    {
        try
        {
            byte[]? coverBytes = preloadedBytes ?? await Task.Run(() => FfShim.ReadAttachedPic(path), ct);
            if (ct.IsCancellationRequested || coverBytes is null || coverBytes.Length < 16)
                return;
            if (!string.Equals(_currentPath, path, StringComparison.OrdinalIgnoreCase) || AudioPlaceholder.Visibility != Visibility.Visible)
                return;

            // Decode original cover image for the centered square card
            using var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            using (var writer = new Windows.Storage.Streams.DataWriter(ras.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(coverBytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }

            ras.Seek(0);
            var coverBmp = new BitmapImage { DecodePixelWidth = 432 };
            await coverBmp.SetSourceAsync(ras);

            // Generate a heavily blurred low-res ambient backdrop on a background thread
            ras.Seek(0);
            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ras);
            const int blurW = 64, blurH = 64;
            var transform = new Windows.Graphics.Imaging.BitmapTransform
            {
                ScaledWidth = blurW,
                ScaledHeight = blurH,
                InterpolationMode = Windows.Graphics.Imaging.BitmapInterpolationMode.Fant,
            };
            var pixelData = await decoder.GetPixelDataAsync(
                Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                transform,
                Windows.Graphics.Imaging.ExifOrientationMode.RespectExifOrientation,
                Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
            byte[] rawPixels = pixelData.DetachPixelData();

            byte[] blurred = await Task.Run(() => BoxBlurBgra(rawPixels, blurW, blurH, radius: 5, passes: 3), ct);
            if (ct.IsCancellationRequested || !string.Equals(_currentPath, path, StringComparison.OrdinalIgnoreCase))
                return;

            var blurWb = new WriteableBitmap(blurW, blurH);
            using (var s = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsStream(blurWb.PixelBuffer))
                s.Write(blurred, 0, blurred.Length);
            blurWb.Invalidate();

            AudioCoverImage.Source = coverBmp;
            AudioCoverBlurBg.Source = blurWb;
            AudioCoverFrame.Visibility = Visibility.Visible;
            AudioCoverBlurBg.Visibility = Visibility.Visible;
            AudioCoverBackdropScrim.Visibility = Visibility.Visible;
            WaveformView.HighContrast = true;
        }
        catch
        {
            // Cover art is optional; keep standard audio view on failure.
        }
    }

    private static byte[] BoxBlurBgra(byte[] src, int w, int h, int radius, int passes)
    {
        byte[] a = new byte[src.Length];
        byte[] b = new byte[src.Length];
        Buffer.BlockCopy(src, 0, a, 0, src.Length);

        for (int p = 0; p < passes; p++)
        {
            // Horizontal pass
            for (int y = 0; y < h; y++)
            {
                int row = y * w * 4;
                for (int x = 0; x < w; x++)
                {
                    int sumB = 0, sumG = 0, sumR = 0, count = 0;
                    int x0 = Math.Max(0, x - radius);
                    int x1 = Math.Min(w - 1, x + radius);
                    for (int kx = x0; kx <= x1; kx++)
                    {
                        int idx = row + kx * 4;
                        sumB += a[idx];
                        sumG += a[idx + 1];
                        sumR += a[idx + 2];
                        count++;
                    }
                    int dst = row + x * 4;
                    b[dst] = (byte)(sumB / count);
                    b[dst + 1] = (byte)(sumG / count);
                    b[dst + 2] = (byte)(sumR / count);
                    b[dst + 3] = 255;
                }
            }

            // Vertical pass
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    int sumB = 0, sumG = 0, sumR = 0, count = 0;
                    int y0 = Math.Max(0, y - radius);
                    int y1 = Math.Min(h - 1, y + radius);
                    for (int ky = y0; ky <= y1; ky++)
                    {
                        int idx = (ky * w + x) * 4;
                        sumB += b[idx];
                        sumG += b[idx + 1];
                        sumR += b[idx + 2];
                        count++;
                    }
                    int dst = (y * w + x) * 4;
                    a[dst] = (byte)(sumB / count);
                    a[dst + 1] = (byte)(sumG / count);
                    a[dst + 2] = (byte)(sumR / count);
                    a[dst + 3] = 255;
                }
            }
        }

        return a;
    }

    private static Brush GetBrush(string key, Color fallback)
    {
        if (Application.Current.Resources.TryGetValue(key, out var val) && val is Brush brush)
            return brush;
        return new SolidColorBrush(fallback);
    }

    private static string FormatSize(long bytes) =>
        bytes >= (1L << 30)
            ? Loc.T("info.unit_gb", bytes / (double)(1L << 30))
            : Loc.T("info.unit_mb", bytes / (double)(1L << 20));

    private static string FriendlyCodec(string codec) => codec.ToLowerInvariant() switch
    {
        "braw" => "Blackmagic RAW",
        "prores" => "ProRes",
        "h264" => "H.264 / AVC",
        "hevc" => "HEVC / H.265",
        "av1" => "AV1",
        "dnxhd" => "DNxHR / DNxHD",
        "mpeg2video" => "MPEG-2",
        "vp9" => "VP9",
        "qtrle" => "QuickTime Animation",
        "mjpeg" => "Motion JPEG",
        _ => codec,
    };

    private static string FriendlyFormat(string format)
    {
        var f = format.ToLowerInvariant();
        if (f == "braw") return "Blackmagic RAW";
        if (f.Contains("mp4") || f.Contains("mov")) return "MOV / MP4";
        if (f.Contains("matroska")) return "MKV / WebM";
        if (f.Contains("mxf")) return "MXF";
        if (f.Contains("avi")) return "AVI";
        return format;
    }

    private static string ColorSpaceName(int cs) => cs switch
    {
        1 => "BT.709",
        4 => "FCC",
        5 => "BT.601 (PAL)",
        6 => "BT.601 (NTSC)",
        9 => "BT.2020",
        10 => "BT.2020 CL",
        _ => Loc.T("info.color_default"),
    };

    private static string RangeName(int range) => range switch
    {
        1 => "limited",
        2 => "full",
        _ => "auto",
    };

    private static string TrcSuffix(int trc) => trc switch
    {
        16 => ", PQ (HDR)",
        18 => ", HLG (HDR)",
        13 => ", sRGB",
        _ => "",
    };
}
