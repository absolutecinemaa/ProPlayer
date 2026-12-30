using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using ProPlayer.Media;
using Windows.Graphics;

namespace ProPlayer;

public partial class App : Application
{
    private MainWindow? _mediaWindow;
    private MainWindow? _standbyMediaWindow;
    private MainWindow? _photoWindow;
    private Window? _keepAliveWindow;
    private DispatcherQueue? _dispatcher;
    private DispatcherQueueTimer? _prewarmTimer;
    private bool _warmStartEnabled;
    private bool _exiting;

    public static App? Instance { get; private set; }

    public App()
    {
        Instance = this;
        InitializeComponent();
        RequestedTheme = ApplicationTheme.Dark;
        UnhandledException += (_, e) =>
        {
            try
            {
                var dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProPlayer");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "crash.log"),
                    $"[{DateTime.Now:HH:mm:ss.fff}] Unhandled: {e.Exception}\r\n");
            }
            catch { }
            DiagnosticsLog.Error("App", "Unhandled exception", e.Exception);
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        DiagnosticsLog.Info("App", $"Launched ProPlayer {UpdateService.CurrentVersion} (OS {Environment.OSVersion.Version})");
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        var argsList = Environment.GetCommandLineArgs().Skip(1).ToArray();
        bool noWarm = argsList.Any(a =>
            string.Equals(a, "--no-warm", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--new-instance", StringComparison.OrdinalIgnoreCase));
        var file = argsList.FirstOrDefault(a => !a.StartsWith("-", StringComparison.Ordinal));
        bool hasInitialFile = file is not null && System.IO.File.Exists(file);

        _warmStartEnabled = !noWarm;

        if (_warmStartEnabled)
        {
            _keepAliveWindow = new Window { Title = "ProPlayer WarmHost" };
            _keepAliveWindow.AppWindow.IsShownInSwitchers = false;
            _keepAliveWindow.AppWindow.MoveAndResize(new RectInt32(-32000, -32000, 1, 1));
            _keepAliveWindow.AppWindow.Hide();

            _prewarmTimer = _dispatcher.CreateTimer();
            _prewarmTimer.Interval = TimeSpan.FromMilliseconds(250);
            _prewarmTimer.IsRepeating = false;
            _prewarmTimer.Tick += (_, _) => PrewarmStandbyMediaWindow();
        }

        OpenOrCreateWindow(hasInitialFile ? file : null);

        if (_warmStartEnabled)
        {
            WarmStartHost.StartServer(path =>
            {
                if (string.Equals(path, "__EXIT__", StringComparison.Ordinal))
                {
                    _dispatcher?.TryEnqueue(ExitApplication);
                    return;
                }
                _dispatcher?.TryEnqueue(() => OpenOrCreateWindow(path));
            });
        }
    }

    private void PrewarmStandbyMediaWindow()
    {
        if (_exiting || !_warmStartEnabled || _mediaWindow is not null || _standbyMediaWindow is not null)
            return;

        try
        {
            var standby = new MainWindow(initialFile: null, enableWarmStart: true, isPhotoWindow: false);
            standby.AppWindow.IsShownInSwitchers = false;
            standby.AppWindow.Hide();
            standby.Closed += (_, _) =>
            {
                if (ReferenceEquals(_standbyMediaWindow, standby))
                    _standbyMediaWindow = null;
            };
            _standbyMediaWindow = standby;
        }
        catch
        {
            _standbyMediaWindow = null;
        }
    }

    /// <summary>
    /// Routes a file to the dedicated photo window (if image) or the media window (video/audio),
    /// ensuring opening photos never interrupts active video/audio playback.
    /// </summary>
    public void OpenFileRouted(string filePath)
    {
        if (_exiting) return;
        OpenOrCreateWindow(filePath);
    }

    private void OpenOrCreateWindow(string? filePath)
    {
        if (_exiting) return;
        bool hasFile = !string.IsNullOrWhiteSpace(filePath) && System.IO.File.Exists(filePath);
        bool isPhoto = hasFile && ImageLoader.IsImage(filePath!);

        if (isPhoto)
        {
            if (_photoWindow is not null)
            {
                _photoWindow.WakeFromWarmStart(filePath);
                return;
            }

            var photoWin = new MainWindow(filePath, enableWarmStart: _warmStartEnabled, isPhotoWindow: true);
            photoWin.Closed += (_, _) =>
            {
                if (ReferenceEquals(_photoWindow, photoWin))
                    _photoWindow = null;
                if ((!_warmStartEnabled && _mediaWindow is null && _photoWindow is null) || _exiting)
                    ExitApplication();
            };
            _photoWindow = photoWin;
            photoWin.Activate();
            photoWin.BringToForeground();
            photoWin.OpenFile(filePath!);
            return;
        }

        if (_mediaWindow is not null)
        {
            _mediaWindow.WakeFromWarmStart(hasFile ? filePath : null);
            return;
        }

        MainWindow win;
        if (_standbyMediaWindow is not null)
        {
            win = _standbyMediaWindow;
            _standbyMediaWindow = null;
            win.AppWindow.IsShownInSwitchers = true;
            win.AppWindow.Show();
        }
        else
        {
            win = new MainWindow(hasFile ? filePath : null, enableWarmStart: _warmStartEnabled, isPhotoWindow: false);
        }

        win.Closed += (_, _) =>
        {
            if (ReferenceEquals(_mediaWindow, win))
                _mediaWindow = null;
            if ((!_warmStartEnabled && _mediaWindow is null && _photoWindow is null) || _exiting)
                ExitApplication();
            else if (_warmStartEnabled && !_exiting)
            {
                _prewarmTimer?.Stop();
                _prewarmTimer?.Start();
            }
        };
        _mediaWindow = win;
        win.Activate();
        win.BringToForeground();
        if (hasFile)
            win.OpenFile(filePath!);
    }

    public void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        _prewarmTimer?.Stop();
        WarmStartHost.StopServer();
        try { _mediaWindow?.Close(); } catch { }
        _mediaWindow = null;
        try { _standbyMediaWindow?.Close(); } catch { }
        _standbyMediaWindow = null;
        try { _photoWindow?.Close(); } catch { }
        _photoWindow = null;
        try { _keepAliveWindow?.Close(); } catch { }
        _keepAliveWindow = null;
    }
}
