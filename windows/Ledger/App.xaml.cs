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
        // Errors in ordinary event handlers. The ones in async handlers come through UiContext.
        UnhandledException += (_, e) => e.Handled = Survive(e.Exception);
        // Another thread's error can't be stopped from closing the app, but it can be logged.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) ErrorLog.Write(ex, MainWindow.AppVersion ?? ""); };
    }

    readonly ErrorGate _gate = new();

    /// Logs an unexpected error and tells the user. False before there is a window to show it in: the app then closes, because
    /// staying would leave it running unseen, and it could not be started again.
    internal bool Survive(Exception error)
    {
        ErrorLog.Write(error, MainWindow.AppVersion ?? "");
        if (_window?.Content?.XamlRoot is null) return false;
        Tell();
        return true;
    }

    /// One message at a time, after any dialog that is already open. Nothing here may throw, or it would come back here.
    async void Tell()
    {
        if (!_gate.TryEnter(DateTime.Now)) return;
        try
        {
            while (Dialog.IsOpen) await Task.Delay(200);
            await Dialogs.Message(_window!.Content.XamlRoot, "Something went wrong",
                "Ledger ran into an unexpected problem and may not have finished what you just did. Your file is safe, and everything you saved is still there. If this keeps happening, close Ledger and open it again.");
        }
        catch (Exception e) { ErrorLog.Write(e, MainWindow.AppVersion ?? ""); }
        finally { _gate.Leave(DateTime.Now); }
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
