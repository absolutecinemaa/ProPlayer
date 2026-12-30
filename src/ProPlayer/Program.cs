using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using ProPlayer.Media;
using WinRT;

namespace ProPlayer;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        bool exitHost = args.Any(a => string.Equals(a, "--exit-warm-host", StringComparison.OrdinalIgnoreCase));
        if (exitHost)
        {
            WarmStartHost.TryForwardToExistingInstance("__EXIT__");
            return;
        }

        bool noWarm = args.Any(a =>
            string.Equals(a, "--no-warm", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--new-instance", StringComparison.OrdinalIgnoreCase));

        string? file = args.FirstOrDefault(a => !a.StartsWith("-", StringComparison.Ordinal));
        if (!noWarm && WarmStartHost.TryForwardToExistingInstance(file))
            return;

        ComWrappersSupport.InitializeComWrappers();
        Application.Start(_p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
    }
}
