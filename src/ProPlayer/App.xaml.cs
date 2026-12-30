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
        var file = Environment.GetCommandLineArgs()
            .Skip(1)
            .FirstOrDefault(a => !a.StartsWith("-", StringComparison.Ordinal));
        bool hasInitialFile = file is not null && System.IO.File.Exists(file);

        var window = new MainWindow(hasInitialFile ? file : null);
        _window = window;
        if (hasInitialFile)
            window.OpenInitialFileAndActivate(file!);
        else
            window.Activate();
    }
}
