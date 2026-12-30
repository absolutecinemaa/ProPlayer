using Microsoft.UI.Xaml;
using ProPlayer.Media;

namespace ProPlayer;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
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
        var argsList = Environment.GetCommandLineArgs().Skip(1).ToArray();
        bool noWarm = argsList.Any(a =>
            string.Equals(a, "--no-warm", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--new-instance", StringComparison.OrdinalIgnoreCase));
        var file = argsList.FirstOrDefault(a => !a.StartsWith("-", StringComparison.Ordinal));
        bool hasInitialFile = file is not null && System.IO.File.Exists(file);

        var window = new MainWindow(hasInitialFile ? file : null, enableWarmStart: !noWarm);
        _window = window;
        window.Activate();
        if (hasInitialFile)
            window.OpenFile(file!);

        if (!noWarm)
        {
            WarmStartHost.StartServer(path =>
                window.DispatcherQueue.TryEnqueue(() => window.WakeFromWarmStart(path)));
        }
    }
}
