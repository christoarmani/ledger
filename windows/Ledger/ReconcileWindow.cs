using LedgerKit;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using uniffi.ledger_core;
using Windows.System;

namespace Ledger;

/// Reconcile in a window of its own, one per account, so the register stays open behind it to look things up (Chris,
/// 2026-12-06; like the Mac's Reconcile window). Closing it is Finish Later: the ticks stay and Reconcile opens it again.
/// The main window closes them all with the file.
sealed partial class ReconcileWindow : Window
{
    readonly LedgerFile _file;
    readonly long _accountId;
    readonly Action _changed;
    readonly Action<long, bool> _show;
    readonly ContentControl _page = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly InfoBar _notice = new() { Severity = InfoBarSeverity.Success, ActionButton = new Button() };
    readonly TitleBar _bar;
    string _name;
    Prefs Prefs => App.Current!.Prefs;

    /// `changed` runs after each change made here; `undo` is Edit > Undo; `show` (entry, edit) shows an entry in the main
    /// window's register. `scale` is the main window's, for the first size.
    internal ReconcileWindow(LedgerFile file, long accountId, string name, Action changed, Action undo, Action<long, bool> show, double scale)
    {
        _file = file;
        _accountId = accountId;
        _name = name;
        _changed = changed;
        _show = show;
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Ledger.ico");
        AppWindow.SetIcon(icon);
        _bar = new TitleBar { IconSource = new ImageIconSource { ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(icon)) } };
        SetName(name);

        var main = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        main.Children.Add(_bar);
        Grid.SetRow(_notice, 1);
        main.Children.Add(_notice);
        Grid.SetRow(_page, 2);
        main.Children.Add(_page);
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(main, FontNumeralAlignment.Tabular);
        // Edit > Undo is in the main window's menu; Ctrl+Z works here too.
        var ctrlZ = new KeyboardAccelerator { Modifiers = VirtualKeyModifiers.Control, Key = VirtualKey.Z };
        ctrlZ.Invoked += (_, e) => { e.Handled = true; undo(); };
        main.KeyboardAccelerators.Add(ctrlZ);
        Content = main;
        SetTitleBar(_bar);
        Rebuild();

        Notice.Attach(this, _notice, resize => resize());
        Place(scale);
        // An open dialog here would never answer if the window went, and every later dialog would be refused.
        AppWindow.Closing += (_, e) => e.Cancel = VisualTreeHelper.GetOpenPopupsForXamlRoot(main.XamlRoot).Any(p => p.Child is ContentDialog);
        Closed += (_, _) => SavePlace();
    }

    internal long AccountId => _accountId;

    void SetName(string name)
    {
        _name = name;
        Title = AppWindow.Title = _bar.Title = $"Reconcile: {name}";
        (_page.Content as ReconcileView)?.SetName(name);
    }

    /// Made again when the text size changes: column widths are read once.
    internal void Rebuild() => _page.Content = new ReconcileView(_file, _accountId, _name, _changed, Close, _show);

    /// After a change made elsewhere (the register, Undo): reads the reconcile again, keeping each list's place, or closes if
    /// it is gone.
    internal void Reload(string? name = null)
    {
        if (name is not null && name != _name) SetName(name);
        (_page.Content as ReconcileView)?.Reload(keepPlace: true);
    }

    internal void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
    }

    // ---- Size and place ----

    WindowPlacer _place = null!;

    /// Where the last one was closed; the first time 960 × 600, and Windows chooses where.
    void Place(double scale)
    {
        _place = new WindowPlacer(AppWindow, Prefs.ReconcileWindow, new Windows.Graphics.SizeInt32((int)(960 * scale), (int)(600 * scale)));
        if (AppWindow.Presenter is OverlappedPresenter o) { o.PreferredMinimumWidth = (int)(720 * scale); o.PreferredMinimumHeight = (int)(420 * scale); }
    }

    void SavePlace()
    {
        Prefs.ReconcileWindow = _place.Place;
        Prefs.Save();
    }
}
