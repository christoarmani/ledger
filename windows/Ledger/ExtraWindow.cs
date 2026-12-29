using LedgerKit;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Ledger;

/// What Reconcile, Import Statement and Manage share: Mica, Ledger's icon in a title bar of their own, Ctrl+Z for Edit > Undo,
/// digits of one width, the place the last one was closed, and no closing while one of their dialogs is open.
abstract class ExtraWindow : Window
{
    protected readonly TitleBar Bar;
    /// Ledger's icon, for the taskbar and for a title bar, which draws none unless given one.
    internal static readonly string Icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Ledger.ico");
    /// The main window's own copy of it, which the other windows share: a window that loads the file keeps its copy, three
    /// graphics handles, after it closes.
    internal static IconId SharedIcon;
    internal static ImageIconSource IconSource() => new() { ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(Icon)) };
    protected static Prefs Prefs => App.Current!.Prefs;

    protected ExtraWindow(string title)
    {
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
        AppWindow.SetIcon(SharedIcon);
        Bar = new TitleBar { IconSource = IconSource() };
        SetTitle(title);
    }

    protected void SetTitle(string title) => Title = AppWindow.Title = Bar.Title = title;

    /// Shows `root` (Bar is in it) where the last one was closed. `first` is the size the first time and `least` the smallest,
    /// both before `scale`, the main window's; `save` keeps the place when the window closes.
    protected void Use(Panel root, Action undo, double scale, WindowPlace? saved, (int W, int H) first, (int W, int H) least, Action<WindowPlace> save)
    {
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(root, FontNumeralAlignment.Tabular);
        // Edit > Undo is in the main window's menu; Ctrl+Z works here too (a text box takes it first for its own typing).
        var ctrlZ = new KeyboardAccelerator { Modifiers = VirtualKeyModifiers.Control, Key = VirtualKey.Z };
        ctrlZ.Invoked += (_, e) => { e.Handled = true; undo(); };
        root.KeyboardAccelerators.Add(ctrlZ);
        Content = root;
        SetTitleBar(Bar);

        var place = new WindowPlacer(AppWindow, saved, new Windows.Graphics.SizeInt32((int)(first.W * scale), (int)(first.H * scale)));
        if (AppWindow.Presenter is OverlappedPresenter o) { o.PreferredMinimumWidth = (int)(least.W * scale); o.PreferredMinimumHeight = (int)(least.H * scale); }
        // An open dialog here would never answer if the window went. Close() doesn't come here, so Closed forgets the dialog.
        AppWindow.Closing += (_, e) => e.Cancel = VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot).Any(p => p.Child is ContentDialog) || !MayClose();
        this.WhenClosed(() =>
        {
            Dialog.WindowClosed(root.XamlRoot);
            save(place.Place);
            Prefs.Save();
            // Otherwise Windows keeps about 30 of the 10,000 graphics handles an app may have, for every window ever opened.
            AppWindow.TitleBar.ResetToDefault();
        });
    }

    /// The close button, Alt+F4 or the taskbar, with no dialog open: false keeps the window. Close() itself doesn't ask.
    protected virtual bool MayClose() => true;

    internal void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
    }
}
