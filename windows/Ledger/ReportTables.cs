using LedgerKit;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using uniffi.ledger_core;

namespace Ledger;

// The Reports window's Transactions, Summary, Comparison and Net Worth (docs/REPORTS.md, section 4; like
// mac/Ledger/ReportTables.swift). The core does the grouping, totals, columns and differences; this only draws the rows.

/// A long list of report rows: a stock ListView, which makes only the rows on screen.
static class ReportList
{
    /// Each row's place; what goes in it is made when the row comes on screen.
    static readonly DataTemplate Host = (DataTemplate)XamlReader.Load(
        "<DataTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><ContentControl HorizontalContentAlignment=\"Stretch\" IsTabStop=\"False\" /></DataTemplate>");

    /// `make` draws a row; `spoken` is what a screen reader says for it.
    internal static ListView Make<T>(IReadOnlyList<T> rows, Func<T, FrameworkElement> make, Func<T, string> spoken) where T : class
    {
        var row = new Style(typeof(ListViewItem)) { BasedOn = TextStyles.Get("DefaultListViewItemStyle") };
        row.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        row.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 0d));
        row.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        var list = new ListView { SelectionMode = ListViewSelectionMode.None, ItemTemplate = Host, ItemContainerStyle = row };
        list.ContainerContentChanging += (_, e) =>
        {
            if (e.ItemContainer.ContentTemplateRoot is not ContentControl host) return;
            e.Handled = true;
            if (e.InRecycleQueue || e.Item is not T item) { host.Content = null; return; }
            e.ItemContainer.FontSize = Cols.FontSize; // a ListViewItem sets its own
            host.Content = make(item);
            AutomationProperties.SetName(e.ItemContainer, spoken(item));
        };
        list.ItemsSource = rows;
        return list;
    }

    /// An amount: above 0 green with Show deposits in green on; a balance below 0 red.
    internal static Style? AmountStyle(long? cents, bool balance = false) =>
        balance ? cents < 0 ? TextStyles.Negative : null : cents > 0 && App.Current!.Prefs.GreenDeposits ? TextStyles.Deposit : null;
}

/// Transactions: every entry in the dates and accounts chosen, in groups with a total each.
sealed partial class TransactionsReportPage : ReportPage
{
    readonly Func<TransactionsBy> _by;
    List<TransactionRow> _rows = [];
    string _look = "";
    ListView? _list;

    internal TransactionsReportPage(LedgerFile file, Window window) : base(file, window, "Transactions")
    {
        AddDates("transactions", Period.YearToDate);
        AddAccounts();
        _by = AddChoice("Group by", "transactions.by", Reports.Label, TransactionsBy.Account, TransactionsBy.Category, TransactionsBy.Payee, TransactionsBy.Month);
        Reload();
    }

    protected override void Load(Account[] accounts)
    {
        var (by, range) = (_by(), Range());
        var report = File.TransactionsReport(by, range.From, range.To, Picked);
        if (report.Groups.Length == 0)
        {
            _list = null;
            Present(null, Empty("\uE8A5", "No entries", $"Nothing for {Dates.InSentence}."), null);
            return;
        }
        var ends = Dates.TitleEnd; // as shown now, not as the menu is when it prints
        var columns = Reports.TransactionColumns(by);
        var rows = Reports.TransactionRows(report);
        // The same rows stay on screen, at their place in the list.
        var look = $"{by} {Prefs.GreenDeposits} {Format.DateStyle}";
        if (_list is null || look != _look || !rows.SequenceEqual(_rows))
        {
            (_rows, _look) = (rows, look);
            _list = ReportList.Make(rows, r => Row(r, columns), r => r.Line is { } l
                ? Rows.Spoken([Format.Date(l.Date), .. columns.Select(c => c.Text(l)), Format.Money(l.AmountCents)])
                : Rows.Spoken(r.Name, r.Cents is { } c ? Format.Money(c) : ""));
        }
        var (title, subtitle) = (Reports.Title(by), Reports.Subtitle(range, PickedNames(accounts)));
        Present(Headings(columns), _list, new ReportSheet(title + ends, paper => ReportLayout.Pages(paper, title + ends, subtitle, columns, rows, Footer(title)),
            () => Reports.TransactionsCsv(report), $"{title} {Dates.Label}"));
    }

    static Grid Columns(int texts, double indent)
    {
        var g = new Grid { ColumnSpacing = 8, Margin = new Thickness(indent * Cols.Scale, 0, 0, 0), ColumnDefinitions = { new ColumnDefinition { Width = new GridLength((100 - indent + 16) * Cols.Scale) } } };
        for (var i = 0; i < texts; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120 * Cols.Scale) });
        return g;
    }

    static Grid Headings((string Name, Func<TransactionLine, string> Text)[] columns)
    {
        var g = Columns(columns.Length, 16);
        ReportLayout.Cell(g, "Date", 0, null, null, bold: true);
        for (var i = 0; i < columns.Length; i++) ReportLayout.Cell(g, columns[i].Name, i + 1, null, null, bold: true);
        ReportLayout.Cell(g, "Amount", columns.Length + 1, null, null, bold: true, right: true);
        return g;
    }

    /// An entry, or a group's name or a total, which run across the columns.
    static Grid Row(TransactionRow r, (string Name, Func<TransactionLine, string> Text)[] columns)
    {
        var last = columns.Length + 1;
        var g = Columns(columns.Length, r.IsIndented ? 16 : 0);
        g.Padding = new Thickness(16, 4, 16, 4);
        if (r.Line is { } line)
        {
            ReportLayout.Cell(g, Format.Date(line.Date), 0, null, null);
            for (var i = 0; i < columns.Length; i++) ReportLayout.Cell(g, columns[i].Text(line).ReplaceLineEndings(" "), i + 1, null, null);
        }
        else Grid.SetColumnSpan(ReportLayout.Cell(g, r.Name, 0, null, null, bold: true), last);
        if (r.Cents is { } c) ReportLayout.Cell(g, Format.Money(c), last, null, null, bold: r.Line is null, right: true).Style = ReportList.AmountStyle(c);
        return g;
    }
}

/// A report whose figures are a ReportTable, with one column per period: Summary, Comparison and Net Worth.
abstract partial class TableReportPage : ReportPage
{
    readonly string _glyph;
    TableReport? _shown;
    bool _green;
    UIElement? _table;

    protected TableReportPage(LedgerFile file, Window window, string name, string glyph) : base(file, window, name)
    {
        _glyph = glyph;
        // The chart takes its colours as plain colours, which don't follow a switch between light and dark (as the Dashboard's).
        ActualThemeChanged += (_, _) => { _table = null; Reload(); };
    }

    /// `nothing` is said when the report has no rows. `chart` is the title of the one above the table, bars or a line.
    protected void Show(TableReport t, string nothing, (string Title, bool Bars)? chart = null)
    {
        // Too wide first: the core sends such a table without rows.
        if (t.IsTooWide) { ShowEmpty("Too many columns", "Choose fewer dates, or quarters or years as the columns."); return; }
        if (t.Table.Rows.Length == 0) { ShowEmpty("No entries", nothing); return; }
        // The same report stays on screen, at its place.
        if (_table is null || _shown?.Same(t) != true || _green != Prefs.GreenDeposits) (_shown, _green, _table) = (t, Prefs.GreenDeposits, new ReportTableView(t, chart).Root);
        Present(null, _table, new ReportSheet(t.Title, paper => ReportLayout.Pages(paper, t, Footer(t.Report)), t.Csv, t.CsvName, t.Landscape));
    }

    void ShowEmpty(string title, string message)
    {
        _table = null;
        Present(null, Empty(_glyph, title, message), null);
    }
}

/// The table: a name and a column per period, as many as there are. A wide one scrolls sideways and the names stay.
sealed class ReportTableView
{
    internal Grid Root { get; }
    readonly TableReport _report;
    readonly double[] _widths;
    /// What the names and the columns need; a wider window's room goes to the names.
    readonly double _least;
    double _width;
    readonly ListView _list;
    readonly Grid _heading;

    internal ReportTableView(TableReport report, (string Title, bool Bars)? chart)
    {
        _report = report;
        // A comparison's columns are headed by two dates.
        _widths = [.. report.Headers.Select(_ => (report.Changes ? 176 : 104) * Cols.Scale), .. report.Changes ? [112 * Cols.Scale, 84 * Cols.Scale] : Array.Empty<double>()];
        _width = _least = 2 * 16 + 220 * Cols.Scale + _widths.Sum();

        _heading = Line(new TextBlock { Text = report.NameHeader, FontWeight = FontWeights.SemiBold }, report.AllHeaders, (_, _) => null, bold: true);
        _heading.HorizontalAlignment = HorizontalAlignment.Left;
        var ruled = new Grid { Style = TextStyles.Get("ListHeading"), Padding = new Thickness(0), Children = { _heading } };

        _list = ReportList.Make(report.Table.Rows, Row, r => Rows.Spoken([r.FullName, .. report.Texts(r).Select((t, i) => $"{report.AllHeaders[i]} {t}")]));
        ScrollViewer.SetHorizontalScrollMode(_list, ScrollMode.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Auto);
        _list.SizeChanged += (_, e) => Fit(e.NewSize.Width);
        _list.Loaded += (_, _) => Pin(_heading, heading: true);

        Root = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        if (chart is { } c) Root.Children.Add(Chart(c.Title, c.Bars, [.. report.Table.Columns.Select(x => x.Label)], report.Table.ChartCents));
        Grid.SetRow(ruled, 1);
        Root.Children.Add(ruled);
        Grid.SetRow(_list, 2);
        Root.Children.Add(_list);
    }

    /// One bar or point per column, in the Dashboard's colours: spending is orange, net worth the text's colour over a light
    /// fill. At most 12 labels.
    static Border Chart(string title, bool bars, string[] labels, long[] cents)
    {
        var plot = DashboardCard.Plot(Math.Min(0, cents.Min()) / 100.0, Math.Max(0, cents.Max()) / 100.0, labels[..cents.Length], (canvas, left, _, w, _, y) =>
        {
            var slot = w / cents.Length;
            double X(int i) => left + slot * i + slot / 2;
            if (bars)
            {
                var wide = Math.Clamp(slot * 0.6, 1, 40);
                for (var i = 0; i < cents.Length; i++)
                {
                    if (cents[i] == 0) continue;
                    var (y0, y1) = (y(Math.Max(cents[i], 0) / 100.0), y(Math.Min(cents[i], 0) / 100.0));
                    var bar = new Rectangle { Width = wide, Height = Math.Max(1, y1 - y0), Fill = DashboardCard.Fill(DashboardCard.Expense), RadiusX = 2, RadiusY = 2 };
                    Canvas.SetLeft(bar, X(i) - wide / 2);
                    Canvas.SetTop(bar, y0);
                    canvas.Children.Add(bar);
                }
                return;
            }
            var area = new Polygon { Fill = DashboardCard.Fill(DashboardCard.Text, 0.08) };
            var line = new Polyline { Stroke = DashboardCard.Fill(DashboardCard.Text), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
            area.Points.Add(new(X(0), y(0)));
            for (var i = 0; i < cents.Length; i++)
            {
                var at = new Windows.Foundation.Point(X(i), y(cents[i] / 100.0));
                area.Points.Add(at);
                line.Points.Add(at);
            }
            area.Points.Add(new(X(cents.Length - 1), y(0)));
            canvas.Children.Add(area);
            canvas.Children.Add(line);
        }, each: 64, most: 12);
        // The figures are the table's; a screen reader reads them there.
        AutomationProperties.SetName(plot, $"{(bars ? "Bar" : "Line")} chart: {title}");
        var box = new Grid { Height = 200, Padding = new Thickness(16, 12, 16, 8), RowSpacing = 8, RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        box.Children.Add(new TextBlock { Text = title, Style = TextStyles.Get("BodyStrongTextBlockStyle") });
        Grid.SetRow(plot, 1);
        box.Children.Add(plot);
        return new Border { BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = TextStyles.Brush("DividerStrokeColorDefaultBrush"), Child = box };
    }

    /// Every row is as wide as the window, or as the columns need.
    void Fit(double room)
    {
        _width = Math.Max(room, _least);
        _heading.Width = _width;
        if (_list.ItemsPanelRoot is not { } panel) return;
        foreach (var item in panel.Children.OfType<ListViewItem>()) if (item.ContentTemplateRoot is ContentControl { Content: Grid row }) row.Width = _width;
    }

    Grid Row(ReportTableRow r)
    {
        var bold = r.Kind != ReportTableRowKind.Entry;
        var name = new TextBlock { Text = r.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(r.Depth * 16 * Cols.Scale, 0, 0, 0) };
        ToolTipService.SetToolTip(name, r.FullName);
        // Difference and %: green is good for the wallet, more income or less spending. By the cents: the percent's sign says something else.
        Style? Look(int i, string text) => i < r.Cents.Length ? ReportList.AmountStyle(r.Cents[i], _report.Balances)
            : r.Change is { } c ? c.Cents > 0 ? TextStyles.Deposit : c.Cents < 0 ? TextStyles.Negative : null : null;
        var row = Line(name, _report.Texts(r), Look, bold);
        row.Loaded += (_, _) => Pin(row, heading: false);
        return row;
    }

    /// A name and its right-aligned columns.
    Grid Line(TextBlock name, string[] texts, Func<int, string, Style?> look, bool bold)
    {
        var cells = new Grid();
        foreach (var w in _widths) cells.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        for (var i = 0; i < texts.Length; i++) ReportLayout.Cell(cells, texts[i], i, null, null, bold, right: true).Style = look(i, texts[i]);
        var line = new Grid { Width = _width, Padding = new Thickness(16, 4, 16, 4), ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        Grid.SetColumn(cells, 1);
        line.Children.Add(name);
        line.Children.Add(cells);
        return line;
    }

    /// Scrolled sideways, the names keep their place and the columns go under them: the names move back by what was
    /// scrolled, and the columns are cut off there. The heading isn't in the list, so its columns are moved along.
    void Pin(Grid line, bool heading)
    {
        if (AccountView.Scroller(_list) is not { } scroller) return;
        var scroll = ElementCompositionPreview.GetScrollViewerManipulationPropertySet(scroller);
        var compositor = scroll.Compositor;
        Microsoft.UI.Composition.ExpressionAnimation By(string expression)
        {
            var a = compositor.CreateExpressionAnimation(expression);
            a.SetReferenceParameter("scroll", scroll);
            return a;
        }
        var (name, cells) = (line.Children[0], line.Children[1]);
        var moved = heading ? cells : name;
        ElementCompositionPreview.SetIsTranslationEnabled(moved, true);
        ElementCompositionPreview.GetElementVisual(moved).StartAnimation("Translation.X", By(heading ? "scroll.Translation.X" : "-scroll.Translation.X"));
        var clip = compositor.CreateInsetClip();
        ElementCompositionPreview.GetElementVisual(cells).Clip = clip;
        clip.StartAnimation("LeftInset", By("-scroll.Translation.X"));
    }
}

/// Summary: income and expenses by category or payee, in one total or a column per month, quarter or year.
sealed partial class SummaryReportPage : TableReportPage
{
    readonly Func<SummaryBy> _by;
    readonly Func<ReportInterval> _interval;

    internal SummaryReportPage(LedgerFile file, Window window) : base(file, window, "Summary", "\uE9F9")
    {
        AddDates("summary", Period.YearToDate);
        AddAccounts();
        _by = AddChoice("Rows", "summary.by", Reports.Label, SummaryBy.Category, SummaryBy.Payee);
        _interval = AddChoice("Columns", "summary.interval", Reports.Label, ReportInterval.Total, ReportInterval.Month, ReportInterval.Quarter, ReportInterval.Year);
        Reload();
    }

    protected override void Load(Account[] accounts)
    {
        var (by, interval, range) = (_by(), _interval(), Range());
        var table = File.SummaryReport(by, interval, range.From, range.To, Picked);
        Show(TableReport.Summary(table, by, interval, Dates.TitleEnd, Reports.Subtitle(range, PickedNames(accounts))), $"Nothing for {Dates.InSentence}.",
            interval == ReportInterval.Total ? null : ("Expenses", Bars: true));
    }
}

/// Comparison: two periods side by side with the difference. Compare sets both periods, so there is no Dates menu.
sealed partial class ComparisonReportPage : TableReportPage
{
    readonly Func<ReportCompare> _compare;
    readonly Func<SummaryBy> _by;

    internal ComparisonReportPage(LedgerFile file, Window window) : base(file, window, "Comparison", "\uE8AB")
    {
        _compare = AddChoice("Compare", "comparison.compare", Reports.Label, ReportCompare.MonthToLastMonth, ReportCompare.YearToDateToLastYear, ReportCompare.LastYearToYearBefore);
        AddAccounts();
        _by = AddChoice("Rows", "comparison.by", Reports.Label, SummaryBy.Category, SummaryBy.Payee);
        Reload();
    }

    protected override void Load(Account[] accounts)
    {
        var (by, compare) = (_by(), _compare());
        var table = File.ComparisonReport(by, compare, Format.Iso(Format.Today), Picked);
        Show(TableReport.Comparison(table, by, compare, Reports.AccountsLine(PickedNames(accounts))), "Nothing in either period.");
    }
}

/// Net Worth: every account's balance at the end of each month, quarter or year.
sealed partial class NetWorthReportPage : TableReportPage
{
    readonly Func<ReportInterval> _interval;

    internal NetWorthReportPage(LedgerFile file, Window window) : base(file, window, "Net Worth", "\uE9D2")
    {
        AddDates("netWorth", Period.YearToDate);
        AddAccounts();
        _interval = AddChoice("Columns", "netWorth.interval", Reports.Label, ReportInterval.Month, ReportInterval.Quarter, ReportInterval.Year);
        Reload();
    }

    protected override void Load(Account[] accounts)
    {
        var (interval, range) = (_interval(), Range());
        var table = File.NetWorthReport(interval, range.From, range.To, Picked);
        Show(TableReport.NetWorth(table, interval, Dates.TitleEnd, Reports.Subtitle(range, PickedNames(accounts))), "Add an account to see your net worth.",
            table.Columns.Length > 1 ? ("Net Worth", Bars: false) : null); // one point is no line
    }
}
