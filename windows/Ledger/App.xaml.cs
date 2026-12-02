using LedgerKit;
using Microsoft.UI.Xaml;

namespace Ledger;

public partial class App : Application
{
    public static new App? Current { get; private set; }
    public Prefs Prefs { get; } = Prefs.Load();
    MainWindow? _window;

    public App()
    {
        Current = this;
        InitializeComponent();
#if DEBUG
        UnhandledException += (_, e) => File.AppendAllText(Path.Combine(Path.GetTempPath(), "ledger-debug.log"), $"{DateTime.Now:HH:mm:ss.fff} unhandled: {e.Exception}\n");
#endif
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
        _window.Start();
    }

    /// Called from another thread when a second copy of the app is launched.
    public void BringToFront() => _window?.DispatcherQueue.TryEnqueue(() => _window.BringToFront());
}
