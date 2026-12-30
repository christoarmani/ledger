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
sealed partial class ReconcileWindow : ExtraWindow
{
    readonly LedgerFile _file;
    readonly long _accountId;
    readonly Action _changed;
    readonly Action<long, bool> _show;
    readonly ContentControl _page = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly InfoBar _notice = new() { Severity = InfoBarSeverity.Success, ActionButton = new Button() };
    string _name;

    /// `changed` runs after each change made here; `undo` is Edit > Undo; `show` (entry, edit) shows an entry in the main
    /// window's register. `scale` is the main window's, for the first size.
    internal ReconcileWindow(LedgerFile file, long accountId, string name, Action changed, Action undo, Action<long, bool> show, double scale)
        : base($"Reconcile: {name}")
    {
        _file = file;
        _accountId = accountId;
        _name = name;
        _changed = changed;
        _show = show;

        var main = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        main.Children.Add(Bar);
        Grid.SetRow(_notice, 1);
        main.Children.Add(_notice);
        Grid.SetRow(_page, 2);
        main.Children.Add(_page);
        // Where the last one was closed; the first time 960 × 600, and Windows chooses where.
        Use(main, undo, scale, Prefs.ReconcileWindow, (960, 600), (720, 420), p => Prefs.ReconcileWindow = p);
        Rebuild();
        Notice.Attach(this, _notice, resize => resize());
    }

    internal long AccountId => _accountId;
    internal bool AllTicked => (_page.Content as ReconcileView)?.AllTicked == true;

    /// The main window's Account menu: the button of that name.
    internal void Press(string button) => (_page.Content as ReconcileView)?.Press(button);

    void SetName(string name)
    {
        _name = name;
        SetTitle($"Reconcile: {name}");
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
}
