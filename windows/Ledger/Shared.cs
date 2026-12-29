using LedgerKit;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Velopack;
using Windows.System;
using Velopack.Sources;

namespace Ledger;

/// What every list's row menu does the same way (R2-W10).
static class RowMenus
{
    /// The row something happened on: the row itself (the menu key) or what the clicked part of it shows.
    internal static T? RowOf<T>(object source) where T : class =>
        source is ListViewItem { Content: T i } ? i : (source as FrameworkElement)?.DataContext as T;

    /// At the pointer for a right-click; by the row for the menu key or Shift+F10.
    internal static void ShowFor(this MenuFlyout menu, UIElement list, ContextRequestedEventArgs e)
    {
        if (e.TryGetPosition(list, out var at)) menu.ShowAt(list, at);
        else menu.ShowAt((FrameworkElement)e.OriginalSource);
    }
}

/// Keyboard shortcuts that run code rather than click a button (N18).
static class Keys
{
    /// `scope`: only while the cursor is inside it; otherwise the key is left for others.
    internal static void Add(UIElement on, VirtualKey key, Action run, VirtualKeyModifiers modifiers = VirtualKeyModifiers.Control, UIElement? scope = null)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, e) =>
        {
            if (scope is not null && !Within(scope)) return;
            e.Handled = true;
            run();
        };
        on.KeyboardAccelerators.Add(accelerator);
        on.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden; // tooltips name the keys themselves
    }

    static bool Within(UIElement scope)
    {
        var e = scope.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
        for (; e is not null; e = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(e)) if (e == scope) return true;
        return false;
    }
}

/// Closed and Activated for a window that can be opened again and again. WinUI never frees a window while either event has a
/// handler that leads back to it, and the closed window kept its whole page (3 to 9 MB each time), so these take their
/// handler off as the window closes. Use them instead of `Closed +=` and `Activated +=`.
static class WindowEvents
{
    internal static void WhenClosed(this Window window, Action run)
    {
        void Once(object sender, WindowEventArgs e)
        {
            window.Closed -= Once;
            run();
        }
        window.Closed += Once;
    }

    /// `run` is told whether the window is now the one in front.
    internal static void WhenActivated(this Window window, Action<bool> run)
    {
        void Changed(object sender, WindowActivatedEventArgs e) => run(e.WindowActivationState != WindowActivationState.Deactivated);
        window.Activated += Changed;
        window.WhenClosed(() => window.Activated -= Changed);
    }
}

/// Puts a window where it was last closed and remembers its normal size and place, also while it is maximized or minimized.
/// A place on a screen that is no longer there keeps only the size, and Windows chooses where (review step 38).
sealed class WindowPlacer
{
    readonly AppWindow _window;
    Windows.Graphics.RectInt32 _normal;

    /// `first` is the size the first time, in physical pixels.
    internal WindowPlacer(AppWindow window, WindowPlace? saved, Windows.Graphics.SizeInt32 first)
    {
        _window = window;
        if (saved is { Width: > 0, Height: > 0 } w)
        {
            var rect = new Windows.Graphics.RectInt32(w.X, w.Y, w.Width, w.Height);
            if (DisplayArea.GetFromRect(rect, DisplayAreaFallback.None) is not null) window.MoveAndResize(rect);
            else window.Resize(new Windows.Graphics.SizeInt32(w.Width, w.Height));
            if (w.Maximized && window.Presenter is OverlappedPresenter p) p.Maximize();
        }
        else window.Resize(first);
        Keep();
        window.Changed += (_, e) =>
        {
            if ((e.DidPositionChange || e.DidSizeChange) && window.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored }) Keep();
        };
    }

    void Keep() => _normal = new(_window.Position.X, _window.Position.Y, _window.Size.Width, _window.Size.Height);

    /// What to save when the window closes.
    internal WindowPlace Place => new(_normal.X, _normal.Y, _normal.Width, _normal.Height,
        _window.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized });
}

/// Velopack: finding, downloading and installing an update (R2-W10, out of MainWindow).
sealed class Updater
{
    UpdateManager? _manager;
    Task<UpdateInfo?>? _check;

    /// Downloaded and ready to install; kept when a later check fails.
    internal UpdateInfo? Ready { get; private set; }

    /// Null when the check worked, else what to say.
    internal async Task<string?> Check()
    {
        try
        {
            // Asked while the check at launch is still running: wait for that one.
            if (_check is null or { IsCompleted: true }) _check = Find();
            var found = await _check;
            if (found is not null) Ready = found;
            return null;
        }
        catch (Exception)
        {
            return _manager is { IsInstalled: false } ? "This copy wasn't put here by the installer, so it can't update itself."
                : "Couldn't check for updates. Check your internet connection, then try again.";
        }
    }

    /// A copy that Velopack didn't install (a development build) never checks. The feed is in the fixed win-feed release:
    /// Velopack's GithubSource reads only the 10 newest releases, and Mac releases share the repository (R2-W8).
    async Task<UpdateInfo?> Find()
    {
        _manager ??= new UpdateManager(new SimpleWebSource("https://github.com/christoarmani/ledger/releases/download/win-feed/"));
        if (!_manager.IsInstalled) throw new InvalidOperationException("not installed");
        var update = await _manager.CheckForUpdatesAsync();
        if (update is not null) await _manager.DownloadUpdatesAsync(update);
        return update;
    }

    /// The updater waits for the app to close normally, which closes the file, then installs and starts the new version.
    internal void InstallAfterClose() => _manager!.WaitExitThenApplyUpdates(Ready!, silent: false, restart: true);
}
