using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Velopack;

namespace Ledger;

/// Single instance: a second launch hands its activation to the running app and exits.
public static partial class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // First: the installer and uninstaller start the app with arguments that this handles. Never applies an update by
        // itself, because a second launch would then close the running app and its half-typed entry.
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        var main = AppInstance.FindOrRegisterForKey("Ledger");
        if (!main.IsCurrent)
        {
            AllowSetForegroundWindow(main.ProcessId);
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            // Off the STA thread, as Microsoft's single-instance sample does.
            Task.Run(() => main.RedirectActivationToAsync(activation).AsTask()).Wait();
            return 0;
        }
        main.Activated += (_, _) => App.Current?.BringToFront();
        Application.Start(p =>
        {
            SynchronizationContext.SetSynchronizationContext(new UiContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        return 0;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}

/// Where async code on the UI thread continues, and where .NET throws what an async void method didn't catch. The stock
/// DispatcherQueueSynchronizationContext lets that error close the app without raising Application.UnhandledException.
sealed partial class UiContext(DispatcherQueue queue) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => queue.TryEnqueue(() =>
    {
        try { d(state); }
        catch (Exception e) when (App.Current?.Survive(e) == true) { }
    });

    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

    public override SynchronizationContext CreateCopy() => new UiContext(queue);
}
