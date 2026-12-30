using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using ProPlayer.Media;
using Windows.Graphics;

namespace ProPlayer;

public partial class App : Application
{
    private MainWindow? _window;
    private Window? _keepAliveWindow;
    private DispatcherQueue? _dispatcher;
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
            // Lightweight hidden keep-alive window keeps the WinUI message pump warm after MainWindow closes,
            // so every warm-start reopen creates a fresh MainWindow with an intact DWM FrostedAcrylicBackdrop.
            _keepAliveWindow = new Window { Title = "ProPlayer WarmHost" };
            _keepAliveWindow.AppWindow.IsShownInSwitchers = false;
            _keepAliveWindow.AppWindow.MoveAndResize(new RectInt32(-32000, -32000, 1, 1));
            _keepAliveWindow.AppWindow.Hide();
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

    private void OpenOrCreateWindow(string? filePath)
    {
        if (_exiting) return;
        bool hasFile = !string.IsNullOrWhiteSpace(filePath) && System.IO.File.Exists(filePath);

        if (_window is not null)
        {
            _window.WakeFromWarmStart(hasFile ? filePath : null);
            return;
        }

        var win = new MainWindow(hasFile ? filePath : null, enableWarmStart: _warmStartEnabled);
        win.Closed += (_, _) =>
        {
            if (ReferenceEquals(_window, win))
                _window = null;
            if (!_warmStartEnabled || _exiting)
                ExitApplication();
        };
        _window = win;
        win.Activate();
        if (hasFile)
            win.OpenFile(filePath!);
    }

    public void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        WarmStartHost.StopServer();
        try { _window?.Close(); } catch { }
        _window = null;
        try { _keepAliveWindow?.Close(); } catch { }
        _keepAliveWindow = null;
    }
}
