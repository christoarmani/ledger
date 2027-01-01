using LedgerKit;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using uniffi.ledger_core;
using Windows.Foundation;

namespace Ledger;

/// The Reports window (docs/REPORTS.md, wireframe option A, Chris 2026-12-16; like ReportsView in mac/Ledger/Reports.swift):
/// the reports listed on the left as in Manage, and each report's settings as menus at the top instead of Quicken's
/// Customize tabs. Print goes through the Windows print dialog, where Microsoft Print to PDF saves the PDF.
sealed partial class ReportsWindow : ExtraWindow
{
    /// The reports, in the order the sidebar and the main window's Reports menu list them. `Make` takes the file and the window.
    internal static readonly (string Key, string Title, string Glyph, Func<LedgerFile, Window, ReportPage> Make)[] Pages =
    [
        ("categories", "Categories", "\uE8FD", (f, w) => new CategoryReportPage(f, w)),
        ("balances", "Balances", "\uE825", (f, w) => new BalancesReportPage(f, w)),
        ("transactions", "Transactions", "\uE8A5", (f, w) => new TransactionsReportPage(f, w)),
        ("summary", "Summary", "\uE9F9", (f, w) => new SummaryReportPage(f, w)),
        ("comparison", "Comparison", "\uE8AB", (f, w) => new ComparisonReportPage(f, w)),
        ("netWorth", "Net Worth", "\uE9D2", (f, w) => new NetWorthReportPage(f, w)),
    ];

    readonly LedgerFile _file;
    readonly NavigationView _nav;
    readonly ContentControl _page = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly InfoBar _notice = new() { Severity = InfoBarSeverity.Success, ActionButton = new Button() };

    /// `undo` is Edit > Undo; `scale` is the main window's, for the first size.
    internal ReportsWindow(LedgerFile file, Action undo, double scale) : base("Reports")
    {
        _file = file;
        _nav = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsPaneToggleButtonVisible = false,
            IsSettingsVisible = false,
            OpenPaneLength = 200,
        };
        foreach (var p in Pages) _nav.MenuItems.Add(new NavigationViewItem { Content = p.Title, Tag = p.Key, Icon = new FontIcon { Glyph = p.Glyph } });
        _nav.SelectionChanged += (_, e) => { if ((e.SelectedItem as NavigationViewItem)?.Tag is string page) Show(page); };
        var main = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        main.Children.Add(_notice);
        Grid.SetRow(_page, 1);
        main.Children.Add(_page);
        _nav.Content = main;

        var root = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        root.Children.Add(Bar);
        Grid.SetRow(_nav, 1);
        root.Children.Add(_nav);
        Use(root, undo, scale, Prefs.ReportsWindow, (1100, 680), (760, 420), p => Prefs.ReportsWindow = p);
        Notice.Attach(this, _notice, resize => resize());
    }

    /// Opens at a report, or brings the window forward at it.
    internal void Open(string page)
    {
        _nav.SelectedItem = _nav.MenuItems.OfType<NavigationViewItem>().First(i => Equals(i.Tag, page));
        BringToFront();
    }

    void Show(string page) => _page.Content = Pages.First(p => p.Key == page).Make(_file, this);

    /// After a change made elsewhere (an entry, an account, Undo): the report reads the file again.
    internal void Reload() => (_page.Content as IFilePage)?.Reload();

    /// The text size changed: column widths are read once, so the page is made again.
    internal void Rebuild()
    {
        if ((_nav.SelectedItem as NavigationViewItem)?.Tag is string page) Show(page);
    }
}

/// What Print and Export need: the print job's title, and the pages for a sheet of paper; the CSV, made when Export is
/// pressed, and its file name; and whether the paper starts in landscape.
sealed record ReportSheet(string Title, Func<Size, List<Lazy<UIElement>>>? Pages, Func<List<string[]>>? Csv = null, string CsvName = "", bool Landscape = false);

/// What every report shares: the title bar of the page with its menus and Print and Export, the place for the column
/// headings and the rows, and printing and exporting them.
abstract partial class ReportPage : UserControl, IFilePage
{
    public LedgerFile File { get; }
    protected static Prefs Prefs => App.Current!.Prefs;
    readonly Window _window;
    /// The page's menus, between its name and Print, or on a line of their own under them (see Wrap).
    readonly RelativePanel _filters = new() { VerticalAlignment = VerticalAlignment.Center };
    /// The menu that takes the room that is left, down to its MinWidth.
    FrameworkElement? _fills;
    /// How the menus are laid out now (see Wrap).
    string _wrapped = "";
    readonly TextBlock _name;
    readonly StackPanel _buttons;
    readonly Button _print = new() { Content = "Print…" };
    readonly Button _export = new() { Content = "Export as CSV…" };
    readonly ContentControl _body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };

    readonly ContentControl _heading = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false };
    /// What the page shows now; null when there is nothing to print or export.
    ReportSheet? _sheet;

    protected ReportPage(LedgerFile file, Window window, string name, bool exports = true)
    {
        File = file;
        _window = window;
        FontSize = Cols.FontSize;

        ToolTipService.SetToolTip(_print, "Print, or save as PDF with Microsoft Print to PDF");
        _print.Click += (_, _) => Print();
        _export.Click += (_, _) => ExportCsv();
        _export.Visibility = exports ? Visibility.Visible : Visibility.Collapsed;
        _buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = { _print, _export } };

        var top = new Grid
        {
            Style = TextStyles.Get("PageTitle"),
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto } },
        };
        _name = new TextBlock { Text = name, Style = TextStyles.Get("PageTitleText") };
        top.Children.Add(_name);
        Grid.SetColumn(_filters, 1);
        top.Children.Add(_filters);
        Grid.SetColumn(_buttons, 2);
        top.Children.Add(_buttons);
        SizeChanged += (_, _) => Wrap();
        Look.WhenChanged(this, Redraw);

        var layout = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        layout.Children.Add(top);
        Grid.SetRow(_heading, 1);
        layout.Children.Add(_heading);
        Grid.SetRow(_body, 2);
        layout.Children.Add(_body);
        Content = layout;
    }

    /// Reads the file again: when the page opens, when one of its menus changes, and after every change to the file.
    public void Reload()
    {
        try
        {
            var accounts = File.Accounts();
            _picked.IntersectWith(accounts.Select(a => a.Id));
            AccountsMenu(accounts);
            Load(accounts);
        }
        catch (LedgerException e) { Failed(e); }
    }

    /// The theme changed: a chart and an empty state have plain colours, which don't follow it (as the Dashboard's).
    protected virtual void Redraw() => Reload();

    protected abstract void Load(Account[] accounts);

    /// Puts a menu after the others, `name` for its tooltip and a screen reader. One that `fills` (the last) takes the room
    /// that is left, down to its MinWidth.
    protected void AddFilter(FrameworkElement menu, string? name = null, bool fills = false)
    {
        if (name is not null)
        {
            AutomationProperties.SetName(menu, name);
            ToolTipService.SetToolTip(menu, name);
        }
        if (fills) (_fills, menu.HorizontalAlignment) = (menu, HorizontalAlignment.Stretch);
        _filters.Children.Add(menu);
        menu.SizeChanged += (_, _) => Wrap();
    }

    /// In a narrow window the menus go on a line of their own under the name, and on another when that is full, so none of
    /// them is cut off. Every width used here is the same on any line, so this can't go back and forth.
    void Wrap()
    {
        const double gap = 8;
        var menus = _filters.Children.Cast<FrameworkElement>().Where(m => m.Visibility == Visibility.Visible).ToList();
        if (menus.Count == 0 || ActualWidth == 0) return;
        double Wide(FrameworkElement m) => m == _fills ? m.MinWidth : Math.Max(m.MinWidth, m.DesiredSize.Width - m.Margin.Left - m.Margin.Right);
        // With the gaps between the menus, between the three parts, and at the sides (PageTitle).
        var room = ActualWidth - 2 * 16;
        var under = _name.DesiredSize.Width + _buttons.DesiredSize.Width + menus.Sum(Wide) + gap * (menus.Count - 1) + 2 * 16 > room;
        // The menus that start a line.
        HashSet<int> starts = [0];
        if (under)
        {
            var x = Wide(menus[0]);
            for (var i = 1; i < menus.Count; i++)
                if ((x += gap + Wide(menus[i])) > room) { starts.Add(i); x = Wide(menus[i]); }
        }
        var layout = $"{under} {string.Join(",", starts)} {string.Join(",", menus.Select(_filters.Children.IndexOf))}";
        if (layout == _wrapped) return;
        _wrapped = layout;

        Grid.SetRow(_filters, under ? 1 : 0);
        Grid.SetColumn(_filters, under ? 0 : 1);
        Grid.SetColumnSpan(_filters, under ? 3 : 1);
        _filters.Margin = new Thickness(0, under ? gap : 0, 0, 0);
        FrameworkElement? before = null, first = null;
        for (var i = 0; i < menus.Count; i++)
        {
            var m = menus[i];
            foreach (var p in new[] { RelativePanel.RightOfProperty, RelativePanel.BelowProperty, RelativePanel.AlignVerticalCenterWithProperty, RelativePanel.AlignRightWithPanelProperty }) m.ClearValue(p);
            if (starts.Contains(i))
            {
                if (first is not null) RelativePanel.SetBelow(m, first);
                m.Margin = new Thickness(0, first is null ? 0 : gap, 0, 0);
                first = m;
            }
            else
            {
                RelativePanel.SetRightOf(m, before);
                RelativePanel.SetAlignVerticalCenterWith(m, before);
                m.Margin = new Thickness(gap, 0, 0, 0);
            }
            if (m == _fills) RelativePanel.SetAlignRightWithPanel(m, true);
            before = m;
        }
    }

    // ---- Accounts, and a report's own menus ----

    DropDownButton? _accounts;
    /// Empty: every account, closed ones included, like Quicken's All Accounts. Not kept: a report opens on all of them.
    readonly HashSet<long> _picked = [];

    /// The accounts picked, for the core; none means every account.
    protected long[] Picked => [.. _picked];
    /// Their names, for the line under the title.
    protected List<string> PickedNames(Account[] accounts) => [.. accounts.Where(a => _picked.Contains(a.Id)).Select(a => a.Name)];

    protected void AddAccounts() => AddFilter(_accounts = new DropDownButton { MaxWidth = 170, Flyout = new MenuFlyout() }, "Accounts");

    /// All accounts, or a tick per account; closed ones are listed too, as Quicken's All Accounts counts them.
    void AccountsMenu(Account[] accounts)
    {
        if (_accounts is null) return;
        var picked = _picked.Count == 0 ? "All accounts"
            : _picked.Count == 1 ? accounts.First(a => _picked.Contains(a.Id)).Name
            : Format.Count(_picked.Count, "account", "accounts");
        _accounts.Content = new TextBlock { Text = picked, TextTrimming = TextTrimming.CharacterEllipsis };
        var menu = (MenuFlyout)_accounts.Flyout;
        menu.Items.Clear();
        var all = new ToggleMenuFlyoutItem { Text = "All accounts", IsChecked = _picked.Count == 0 };
        all.Click += (_, _) => { _picked.Clear(); Reload(); };
        menu.Items.Add(all);
        menu.Items.Add(new MenuFlyoutSeparator());
        foreach (var a in accounts)
        {
            var item = new ToggleMenuFlyoutItem { Text = Format.AccountName(a.Name, a.Closed), IsChecked = _picked.Contains(a.Id) };
            item.Click += (_, _) => { if (!_picked.Remove(a.Id)) _picked.Add(a.Id); Reload(); };
            menu.Items.Add(item);
        }
    }

    /// A menu of the report's own, such as Group by. It is kept in Prefs as `key` and starts on the first choice. Returns
    /// what gives its choice now.
    protected Func<T> AddChoice<T>(string name, string key, Func<T, string> label, params T[] choices) where T : struct, Enum
    {
        var box = new ComboBox { ItemsSource = choices.Select(label).ToList() };
        box.SelectedIndex = Math.Max(0, Array.FindIndex(choices, c => c.ToString() == Prefs.ReportMenus.GetValueOrDefault(key)));
        box.SelectionChanged += (_, _) =>
        {
            Prefs.ReportMenus[key] = choices[box.SelectedIndex].ToString();
            Prefs.Save();
            Reload();
        };
        AddFilter(box, name);
        return () => choices[Math.Max(0, box.SelectedIndex)];
    }

    // ---- Dates ----

    ComboBox? _dates;

    /// The Dates menu's choice now.
    protected ReportDates Dates => ReportDates.Choices[Math.Max(0, _dates?.SelectedIndex ?? 0)];

    /// First and last day as YYYY-MM-DD, both included.
    protected (string From, string To) Range()
    {
        var (from, to) = ReportDates.CustomDays(Prefs, Format.Today);
        return Dates.Range(File, Format.Today, from, to);
    }

    /// The Dates menu, with two date boxes beside it while it is on Custom. `report` names it in Prefs; `start` is the choice
    /// the first time.
    protected void AddDates(string report, Period start)
    {
        var key = $"{report}.dates";
        _dates = new ComboBox { MinWidth = 150, ItemsSource = ReportDates.Choices.Select(c => c.Label).ToList() };
        _dates.SelectedIndex = Array.IndexOf(ReportDates.Choices, ReportDates.Named(Prefs.ReportMenus.GetValueOrDefault(key), start));
        AddFilter(_dates, "Dates");

        var (from, to) = ReportDates.CustomDays(Prefs, Format.Today);
        var custom = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                Day("First day", from, d => Prefs.ReportsFrom = d),
                new TextBlock { Text = "to", VerticalAlignment = VerticalAlignment.Center },
                Day("Last day", to, d => Prefs.ReportsTo = d),
            },
        };
        void ShowCustom() => custom.Visibility = Dates == ReportDates.Custom ? Visibility.Visible : Visibility.Collapsed;
        ShowCustom();
        AddFilter(custom);
        _dates.SelectionChanged += (_, _) =>
        {
            Prefs.ReportMenus[key] = Dates.Key;
            Prefs.Save();
            ShowCustom();
            Wrap();
            Reload();
        };
    }

    /// One of Custom's boxes. Each date typed or picked shows at once; text that isn't a date yet leaves the last one shown.
    FrameworkElement Day(string name, DateOnly day, Action<string> keep)
    {
        var box = new TextBox { Text = Format.Date(day), Width = 130 };
        AutomationProperties.SetName(box, name);
        ToolTipService.SetToolTip(box, name);
        box.TextChanged += (_, _) =>
        {
            if (Format.ParseDate(box.Text, Format.Today) is not { } d || d == day) return;
            day = d;
            keep(Format.Iso(d));
            Prefs.Save();
            Reload();
        };
        return DateButton.Beside(box);
    }

    /// Shows a report, or an empty state (`sheet` null). `heading` goes over it, with a rule under it. A `body` that is on
    /// screen already stays as it is, at its place.
    protected void Present(FrameworkElement? heading, UIElement body, ReportSheet? sheet)
    {
        _sheet = sheet;
        _print.IsEnabled = sheet?.Pages is not null;
        _export.IsEnabled = sheet?.Csv is not null;
        if (ReferenceEquals(_body.Content, body)) return;
        _heading.Content = heading is null ? null : new Grid { Style = TextStyles.Get("ListHeading"), Children = { heading } };
        _body.Content = body;
    }

    /// The Mac's empty state, in the Windows design's look.
    protected static UIElement Empty(string glyph, string title, string message) => DashboardView.Empty(glyph, title, message);

    void Failed(LedgerException e) => Present(null, Empty("", "Couldn’t load", e.Message), null);

    void Print()
    {
        if (_sheet is { Pages: { } pages } sheet) ReportPrinter.Print(_window, XamlRoot, sheet.Title, sheet.Landscape, pages);
    }

    /// Every page's footer, left.
    protected string Footer(string report) => Reports.Footer(report, Path.GetFileNameWithoutExtension(File.Path()), Format.Today);

    async void ExportCsv()
    {
        if (_sheet is not { Csv: { } make } sheet) return;
        var csv = make(); // as shown now, whatever changes while the picker is open
        var picker = new FileSavePicker(_window.AppWindow.Id) { SuggestedFileName = sheet.CsvName, DefaultFileExtension = ".csv", CommitButtonText = "Export" };
        picker.FileTypeChoices.Add("CSV file", [".csv"]);
        if (await picker.PickSaveFileAsync() is not { } result) return;
        if (string.Equals(result.Path, File.Path(), StringComparison.OrdinalIgnoreCase))
        {
            await Dialogs.Message(XamlRoot, "Couldn't export", "That's the file you have open. Pick another name.");
            return;
        }
        try
        {
            // File > Export's quoting, byte-order mark and formula guard (R3-7), as the Dashboard's cards.
            LedgerCoreMethods.WriteCsv(result.Path, [.. csv]);
            Notice.Saved("Exported", $"{Format.Count(csv.Count - 1, "row", "rows")} saved as {result.Path}.", result.Path);
        }
        catch (LedgerException e) { await Dialogs.Error(XamlRoot, "Couldn't export", e); }
    }
}

/// A report whose rows are ReportRows: Itemized Categories and Account Balances.
abstract partial class RowsReportPage : ReportPage
{
    readonly string _report;
    readonly string[] _columns;
    List<ReportRow> _rows = [];
    ScrollViewer? _shown;
    /// A heading can fold away the rows under it. Print and Export have them all the same, as on the Mac.
    readonly bool _folds;
    /// The headings folded now. Not kept: a report opens with every row, as on the Mac.
    readonly HashSet<(ReportRowKind, string)> _folded = [];
    /// Left of the names, for the arrows.
    double Gutter => _folds ? 20 * Cols.Scale : 0;

    protected RowsReportPage(LedgerFile file, Window window, string report, string[] columns, bool exports, bool folds = false) : base(file, window, report, exports) =>
        (_report, _columns, _folds) = (report, columns, folds);

    /// Shows the rows. It runs after every change to the file, and making hundreds of rows is slow, so rows that are the same
    /// as on screen stay, at their place in the list.
    protected void Show(List<ReportRow> rows, string title, string subtitle, List<string[]>? csv = null, string csvName = "")
    {
        if (_shown is null || !rows.SequenceEqual(_rows))
        {
            _rows = rows;
            var list = new StackPanel();
            foreach (var r in rows)
            {
                var row = ReportLayout.Row(r, _columns.Length > 2, Cols.Scale, null);
                row.Padding = new Thickness(16 + Gutter, 4, 16, 4);
                if (_folds && r.Kind != ReportRowKind.Entry) row.Children.Add(Arrow(r, list));
                list.Children.Add(row);
            }
            Fold(list);
            _shown = new ScrollViewer { Content = list };
        }
        Present(ScreenHeadings(), _shown, new ReportSheet(title,
            paper => ReportLayout.Pages(paper, title, subtitle, _columns, rows, Footer(_report)), csv is { Count: > 1 } ? () => csv : null, csvName));
    }

    /// The arrow before a heading's name: down while the rows under it show, right while they're folded, as Manage's sections.
    Button Arrow(ReportRow r, StackPanel list)
    {
        var icon = new FontIcon { FontSize = 12 * Cols.Scale };
        var arrow = new Button
        {
            Content = icon,
            Width = Gutter,
            Padding = new Thickness(0),
            Margin = new Thickness(-Gutter - 2, -4, 0, -4),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        void Say()
        {
            var folded = _folded.Contains((r.Kind, r.Name));
            icon.Glyph = folded ? "\uE76C" : "\uE70D";
            AutomationProperties.SetName(arrow, $"{r.Name}, {(folded ? "collapsed" : "expanded")}");
        }
        Say();
        arrow.Click += (_, _) =>
        {
            if (!_folded.Remove((r.Kind, r.Name))) _folded.Add((r.Kind, r.Name));
            Say();
            Fold(list);
        };
        return arrow;
    }

    /// Hides the rows under the folded headings.
    void Fold(StackPanel list)
    {
        if (!_folds) return;
        var shown = Reports.Unfolded(_rows, r => _folded.Contains((r.Kind, r.Name)));
        for (var i = 0; i < shown.Length; i++) list.Children[i].Visibility = shown[i] ? Visibility.Visible : Visibility.Collapsed;
    }

    FrameworkElement ScreenHeadings()
    {
        var headings = ReportLayout.Headings(_columns, Cols.Scale, null);
        headings.Padding = new Thickness(Gutter, 0, 0, 0);
        return headings;
    }

    /// Nothing to list: no category chosen, or no entries. The headings stay.
    protected void ShowEmpty(string glyph, string title, string message)
    {
        _shown = null;
        Present(ScreenHeadings(), Empty(glyph, title, message), null);
    }
}

/// Itemized Categories: one category with its subcategories and every entry in the dates and accounts chosen.
sealed partial class CategoryReportPage : RowsReportPage
{
    // The widths fit the smallest window (760): the category takes what the other two menus leave.
    readonly ComboBox _category = new() { MinWidth = 170, PlaceholderText = "Choose a category" };
    CategoryRow[] _categories = [];
    bool _filling;

    internal CategoryReportPage(LedgerFile file, Window window)
        : base(file, window, Reports.Categories, ["Date", "Description", "Memo", "Amount"], exports: true, folds: true)
    {
        _category.SelectionChanged += (_, _) =>
        {
            if (_filling || _category.SelectedIndex < 0) return;
            Prefs.ReportsCategory = _categories[_category.SelectedIndex].Id;
            Prefs.Save();
            Reload();
        };
        AddDates("categories", Period.LastYear);
        AddAccounts();
        AddFilter(_category, "Category", fills: true);
        Reload();
    }

    protected override void Load(Account[] accounts)
    {
        _categories = [.. File.Categories("", CategoryFilter.All).Where(c => c.Kind != "transfer")];
        _filling = true;
        _category.ItemsSource = _categories.Select(c => c.FullName).ToList();
        _category.SelectedIndex = Array.FindIndex(_categories, c => c.Id == Prefs.ReportsCategory);
        _filling = false;
        if (_category.SelectedIndex < 0)
        {
            ShowEmpty("\uE8FD", "Choose a category", "Pick a category at the top to list its entries and totals.");
            return;
        }
        var range = Range();
        var report = File.CategoryReport(Prefs.ReportsCategory, range.From, range.To, Picked);
        if (report.Groups.Length == 0)
        {
            ShowEmpty("\uE8FD", "No entries", $"Nothing in {report.Name} for {Dates.InSentence}.");
            return;
        }
        Show(Reports.CategoryRows(report), report.Name + Dates.TitleEnd, Reports.Subtitle(range, PickedNames(accounts)), csv: Reports.CategoryCsv(report), csvName: $"{report.Name} {Dates.Label}");
    }
}

/// Account Balances: each open account's balance on a day, grouped Bank, Cash and Credit Card, as Quicken shows them.
sealed partial class BalancesReportPage : RowsReportPage
{
    readonly TextBox _asOf = new() { Text = Format.Date(Format.Today), Width = 130 };
    DateOnly _day = Format.Today;

    internal BalancesReportPage(LedgerFile file, Window window)
        : base(file, window, Reports.Balances, ["Account", "Balance"], exports: false)
    {
        AutomationProperties.SetName(_asOf, "As of");
        ToolTipService.SetToolTip(_asOf, "Balances as of this date");
        // Each date typed or picked shows at once; text that isn't a date yet leaves the last one shown.
        _asOf.TextChanged += (_, _) =>
        {
            if (Format.ParseDate(_asOf.Text, Format.Today) is not { } day || day == _day) return;
            _day = day;
            Reload();
        };
        AddFilter(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { new TextBlock { Text = "As of", VerticalAlignment = VerticalAlignment.Center }, DateButton.Beside(_asOf) },
        });
        Reload();
    }

    protected override void Load(Account[] accounts)
    {
        var groups = Reports.BalanceGroups(accounts, id => File.BalanceAsOf(id, Format.Iso(_day)));
        Show(Reports.BalanceRows(groups), Reports.Balances, $"As of {Format.Date(_day)}");
    }
}

/// A report's rows on screen and on paper: Date · Description · Memo · Amount, or Account · Balance. Totals sit on their
/// name's line, bold; entries are indented under them, as on the Mac.
static class ReportLayout
{
    static ColumnDefinition[] Columns(bool dated, double scale) => dated
        ? [new() { Width = new GridLength(100 * scale) }, new(), new(), new() { Width = new GridLength(120 * scale) }]
        : [new(), new() { Width = new GridLength(120 * scale) }];

    static Grid Make(bool dated, double scale, double indent)
    {
        var g = new Grid { ColumnSpacing = 8, Margin = new Thickness(indent * scale, 0, 0, 0) };
        foreach (var c in Columns(dated, scale)) g.ColumnDefinitions.Add(c);
        return g;
    }

    /// `color` and `size` null: the theme's text color and the page's text size.
    internal static TextBlock Cell(Grid g, string text, int column, Brush? color, double? size, bool bold = false, bool right = false)
    {
        var t = new TextBlock
        {
            Text = text,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (color is not null) t.Foreground = color;
        if (size is { } s) t.FontSize = s;
        Grid.SetColumn(t, column);
        g.Children.Add(t);
        return t;
    }

    /// The column headings, lined up with the entries.
    internal static Grid Headings(string[] columns, double scale, Brush? color, double? size = null)
    {
        var g = Make(columns.Length > 2, scale, 32);
        for (var i = 0; i < columns.Length; i++) Cell(g, columns[i], i, color, size, bold: true, right: i == columns.Length - 1);
        return g;
    }

    internal static Grid Row(ReportRow r, bool dated, double scale, Brush? color, double? size = null)
    {
        var last = dated ? 3 : 1;
        var money = r.Cents is { } c ? Format.Money(c) : "";
        if (r.Kind != ReportRowKind.Entry)
        {
            var g = Make(dated, scale, r.Kind == ReportRowKind.Heading ? 0 : 16);
            Grid.SetColumnSpan(Cell(g, r.Name, 0, color, size, bold: true), last);
            Cell(g, money, last, color, size, bold: true, right: true);
            return g;
        }
        var e = Make(dated, scale, 32);
        if (dated)
        {
            Cell(e, r.Date, 0, color, size);
            Cell(e, r.Name, 1, color, size);
            Cell(e, r.Memo, 2, color, size);
        }
        else Cell(e, r.Name, 0, color, size);
        Cell(e, money, last, color, size, right: true);
        return e;
    }

    // Printed page, in the print system's units (1/96 inch): half-inch margins, as on the Mac.
    const double Margin = 48, TitleHeight = 28, SubtitleHeight = 20, HeadingsHeight = 24, FooterHeight = 28, RowHeight = 19;
    const double TitleSize = 18.67, BodySize = 13.33, FooterSize = 10.67; // 14, 10 and 8 points

    const double Step = 18.67, Gap = 16; // a level's indent and the room between columns: 14 and 12 points

    /// Pages, each with the title, the dates line and the column headings at the top, as many whole rows as fit, and
    /// "<report> printed from <file> on <date>" and "Page X of Y" at the bottom. On white with black text whatever the
    /// app's theme.
    internal static List<Lazy<UIElement>> Pages(Size paper, string title, string subtitle, string[] columns, List<ReportRow> rows, string footer) =>
        Pages(paper, title, subtitle, footer, rows.Count, [(ink => Headings(columns, 1, ink, BodySize), (i, ink) => Row(rows[i], columns.Length > 2, 1, ink, BodySize))]);

    /// A name and a column per period. Columns that don't fit the paper go on the next pages, with the names and every row
    /// repeated.
    internal static List<Lazy<UIElement>> Pages(Size paper, TableReport report, string footer)
    {
        var rows = report.Table.Rows;
        string[][] texts = [.. rows.Select(report.Texts)];
        var measure = new Measure();
        var widest = rows.Select(r => r.Depth * Step + measure.Width(r.Name)).Append(measure.Width(report.NameHeader)).Max();
        var headers = report.AllHeaders;
        double[] widths = [.. headers.Select((h, i) => Gap + texts.Where(t => t.Length > 0).Select(t => measure.Width(t[i])).Append(measure.Width(h)).Max())];
        var split = PrintColumns.Split(paper.Width - 2 * Margin, widest, widths);

        return Pages(paper, report.Title, report.Subtitle, footer, rows.Length, [.. split.Parts.Select(part =>
        {
            Grid Line(string name, double indent, string[] cells, bool bold, Brush ink)
            {
                var g = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(split.Names) } } };
                foreach (var w in part.Widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
                Cell(g, name, 0, ink, BodySize, bold).Margin = new Thickness(indent, 0, 0, 0);
                for (var i = 0; i < part.Widths.Length && cells.Length > 0; i++) Cell(g, cells[part.First + i], i + 1, ink, BodySize, bold, right: true);
                return g;
            }
            return ((Func<Brush, Grid>)(ink => Line(report.NameHeader, 0, headers, true, ink)),
                (Func<int, Brush, Grid>)((i, ink) => Line(rows[i].Name, rows[i].Depth * Step, texts[i], rows[i].Kind != ReportTableRowKind.Entry, ink)));
        })]);
    }

    /// Transactions: the date, the text columns sharing the room equally, and the amount. A group's name and "Total <group>"
    /// run across the columns.
    internal static List<Lazy<UIElement>> Pages(Size paper, string title, string subtitle, (string Name, Func<TransactionLine, string> Text)[] columns, List<TransactionRow> rows, string footer)
    {
        var measure = new Measure();
        var amount = rows.Select(r => r.Cents is { } c ? measure.Width(Format.Money(c)) : 0).Append(measure.Width("Amount")).Max();
        var last = columns.Length + 1;
        Grid Make(double indent)
        {
            var g = new Grid { ColumnSpacing = 8, Padding = new Thickness(indent, 0, 0, 0), ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(82 + Step - indent) } } };
            foreach (var _ in columns) g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(amount) });
            return g;
        }
        Grid Headings(Brush ink)
        {
            var g = Make(Step);
            Cell(g, "Date", 0, ink, BodySize, bold: true);
            for (var i = 0; i < columns.Length; i++) Cell(g, columns[i].Name, i + 1, ink, BodySize, bold: true);
            Cell(g, "Amount", last, ink, BodySize, bold: true, right: true);
            return g;
        }
        Grid Row(int n, Brush ink)
        {
            var r = rows[n];
            var g = Make(r.IsIndented ? Step : 0);
            if (r.Line is { } line)
            {
                Cell(g, Format.Date(line.Date), 0, ink, BodySize);
                for (var i = 0; i < columns.Length; i++) Cell(g, columns[i].Text(line).ReplaceLineEndings(" "), i + 1, ink, BodySize);
            }
            else Grid.SetColumnSpan(Cell(g, r.Name, 0, ink, BodySize, bold: true), r.Cents is null ? last + 1 : last);
            if (r.Cents is { } c) Cell(g, Format.Money(c), last, ink, BodySize, bold: r.Line is null, right: true);
            return g;
        }
        return Pages(paper, title, subtitle, footer, rows.Count, [(Headings, Row)]);
    }

    /// How wide a printed text is, in bold, which is the wider. Digits are all as wide as each other, so texts that differ
    /// only in theirs are measured once.
    sealed class Measure
    {
        readonly Dictionary<string, double> _widths = [];
        readonly TextBlock _text = new() { FontSize = BodySize, FontWeight = FontWeights.SemiBold };
        internal Measure() => Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_text, FontNumeralAlignment.Tabular);

        internal double Width(string s)
        {
            var shape = string.Concat(s.Select(c => char.IsAsciiDigit(c) ? '0' : c));
            if (_widths.TryGetValue(shape, out var w)) return w;
            _text.Text = shape;
            _text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return _widths[shape] = Math.Ceiling(_text.DesiredSize.Width) + 1;
        }
    }

    /// `parts` are the runs of pages, each with its headings and all `rows` rows. A page is made when the dialog or the
    /// printer asks for it.
    static List<Lazy<UIElement>> Pages(Size paper, string title, string subtitle, string footer, int rows, IReadOnlyList<(Func<Brush, Grid> Headings, Func<int, Brush, Grid> Row)> parts)
    {
        var header = TitleHeight + SubtitleHeight + HeadingsHeight + 12;
        var pages = Reports.Pages(rows, Reports.RowsPerPage(paper.Height - 2 * Margin, header, FooterHeight, RowHeight));
        return [.. parts.SelectMany((part, n) => pages.Select((p, i) => new Lazy<UIElement>(() =>
        {
            Brush black = new SolidColorBrush(Colors.Black), gray = new SolidColorBrush(Colors.DimGray);
            TextBlock Line(string text, double size, Brush color, double height, bool bold = false) =>
                new() { Text = text, FontSize = size, Foreground = color, Height = height, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
            var top = new StackPanel();
            top.Children.Add(Line(title, TitleSize, black, TitleHeight, bold: true));
            top.Children.Add(Line(subtitle, BodySize, gray, SubtitleHeight));
            var headings = part.Headings(black);
            headings.Height = HeadingsHeight;
            headings.Margin = new Thickness(0, 12, 0, 0);
            top.Children.Add(headings);
            for (var r = p.First; r < p.First + p.Count; r++)
            {
                var row = part.Row(r, black);
                row.Height = RowHeight;
                top.Children.Add(row);
            }

            var bottom = new Grid { Height = FooterHeight, VerticalAlignment = VerticalAlignment.Bottom, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
            var left = Line(footer, FooterSize, gray, FooterSize * 1.5);
            var right = Line(Reports.PageOf(n * pages.Count + i + 1, parts.Count * pages.Count), FooterSize, gray, FooterSize * 1.5);
            left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetColumn(right, 1);
            bottom.Children.Add(left);
            bottom.Children.Add(right);

            var page = new Grid { Width = paper.Width, Height = paper.Height, Padding = new Thickness(Margin), Background = new SolidColorBrush(Colors.White) };
            Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(page, FontNumeralAlignment.Tabular);
            page.Children.Add(top);
            page.Children.Add(bottom);
            return page;
        })))];
    }
}
