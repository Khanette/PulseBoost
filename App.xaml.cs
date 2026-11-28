using System.Threading;
using System.Windows;
using PulseBoost.Services;

namespace PulseBoost;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private AppController? _controller;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var preSettings = new SettingsService();
        Loc.SetLanguage(preSettings.Settings.Language, notify: false);

        _singleInstanceMutex = new Mutex(true, @"Global\PulseBoost_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                Loc.Get("AlreadyRunning"),
                "PulseBoost",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        bool startGadgetArg = e.Args.Any(a => a.Equals("--gadget", StringComparison.OrdinalIgnoreCase));
        _controller = new AppController();
        _controller.Start(startGadgetArg);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
