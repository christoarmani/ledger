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
