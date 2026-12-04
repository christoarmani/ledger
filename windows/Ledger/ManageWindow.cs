using LedgerKit;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using uniffi.ledger_core;
using Windows.System;

namespace Ledger;

/// Scheduled, Payees and Categories: lists that change a few times a year, kept out of the accounts sidebar in a window of
/// their own, opened from the Manage menu (Chris, 2026-12-04; like ManageView in mac/Ledger/MainView.swift). A fixed list on
/// the left, as in Windows Settings. There is one, for the open file; the main window closes it with the file.
sealed partial class ManageWindow : Window
{
    internal const string Scheduled = "scheduled", Payees = "payees", Categories = "categories";

    readonly LedgerFile _file;
    readonly Action _changed;
    readonly Action<long, long> _goTo;
    readonly NavigationView _nav;
    readonly ContentControl _page = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly InfoBar _notice = new() { Severity = InfoBarSeverity.Success, ActionButton = new Button() };
    Prefs Prefs => App.Current!.Prefs;

    /// `changed` runs after each change made here; `undo` is Edit > Undo; `goTo` shows an entry in the main window's register.
    /// `scale` is the main window's, for the first size.
    internal ManageWindow(LedgerFile file, Action changed, Action undo, Action<long, long> goTo, double scale)
    {
        _file = file;
        _changed = changed;
        _goTo = goTo;
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Ledger.ico");
        AppWindow.SetIcon(icon);
        Title = AppWindow.Title = "Manage";
        var bar = new TitleBar
        {
            Title = "Manage",
            IconSource = new ImageIconSource { ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(icon)) },
        };

        _nav = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsPaneToggleButtonVisible = false,
            IsSettingsVisible = false,
            OpenPaneLength = 200,
        };
        _nav.MenuItems.Add(new NavigationViewItem { Content = "Scheduled", Tag = Scheduled, Icon = new SymbolIcon(Symbol.Calendar) });
        _nav.MenuItems.Add(new NavigationViewItem { Content = "Payees", Tag = Payees, Icon = new FontIcon { Glyph = "" } });
        _nav.MenuItems.Add(new NavigationViewItem { Content = "Categories", Tag = Categories, Icon = new SymbolIcon(Symbol.List) });
        _nav.SelectionChanged += (_, e) => { if ((e.SelectedItem as NavigationViewItem)?.Tag is string page) Show(page); };
        var main = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        main.Children.Add(_notice);
        Grid.SetRow(_page, 1);
        main.Children.Add(_page);
        _nav.Content = main;

        var root = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        root.Children.Add(bar);
        Grid.SetRow(_nav, 1);
        root.Children.Add(_nav);
        // Every digit the same width, so amounts line up, as in the main window.
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(root, FontNumeralAlignment.Tabular);
        // Edit > Undo is in the main window's menu; Ctrl+Z works here too (a text box takes it first for its own typing).
        var ctrlZ = new KeyboardAccelerator { Modifiers = VirtualKeyModifiers.Control, Key = VirtualKey.Z };
        ctrlZ.Invoked += (_, e) => { e.Handled = true; undo(); };
        root.KeyboardAccelerators.Add(ctrlZ);
        Content = root;
        SetTitleBar(bar);

        Notice.Attach(this, _notice, resize => resize());
        Place(scale);
        // An open dialog here would never answer if the window went, and every later dialog would be refused.
        AppWindow.Closing += (_, e) => e.Cancel = VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot).Any(p => p.Child is ContentDialog);
        Closed += (_, _) => SavePlace();
    }

    /// Opens at a page, or brings the window forward at it.
    internal void Open(string page)
    {
        _nav.SelectedItem = _nav.MenuItems.OfType<NavigationViewItem>().First(i => Equals(i.Tag, page));
        Activate();
    }

    void Show(string page) => _page.Content = page switch
    {
        Scheduled => new ScheduledView(_file, _changed, _goTo),
        Payees => new PayeesView(_file, _changed),
        _ => new CategoriesView(_file, _changed),
    };

    /// After a change made elsewhere (the register, Undo, a new day): the page reads the file again and keeps its place.
    internal void Reload() => (_page.Content as IFilePage)?.Reload();

    /// The text size changed: column widths are read once, so the page is made again.
    internal void Rebuild()
    {
        if ((_nav.SelectedItem as NavigationViewItem)?.Tag is string page) Show(page);
    }

    // ---- Size and place ----

    Windows.Graphics.RectInt32 _normal;

    /// Where it was last closed; the first time 1100 × 640 (wide enough for Scheduled's columns), and Windows chooses where.
    void Place(double scale)
    {
        if (Prefs.ManageWindow is { Width: > 0, Height: > 0 } w)
        {
            var rect = new Windows.Graphics.RectInt32(w.X, w.Y, w.Width, w.Height);
            if (DisplayArea.GetFromRect(rect, DisplayAreaFallback.None) is not null) AppWindow.MoveAndResize(rect);
            else AppWindow.Resize(new Windows.Graphics.SizeInt32(w.Width, w.Height));
            if (w.Maximized && AppWindow.Presenter is OverlappedPresenter p) p.Maximize();
        }
        else AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1100 * scale), (int)(640 * scale)));
        if (AppWindow.Presenter is OverlappedPresenter o) { o.PreferredMinimumWidth = (int)(640 * scale); o.PreferredMinimumHeight = (int)(420 * scale); }
        _normal = new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        AppWindow.Changed += (_, e) =>
        {
            if ((e.DidPositionChange || e.DidSizeChange) && AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
                _normal = new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        };
    }

    void SavePlace()
    {
        Prefs.ManageWindow = new WindowPlace(_normal.X, _normal.Y, _normal.Width, _normal.Height,
            AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized });
        Prefs.Save();
    }
}
