using LedgerKit;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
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
        _by = AddChoice("Group by", "transactions.by", (TransactionsBy.Account, "By Account"), (TransactionsBy.Category, "By Category"), (TransactionsBy.Payee, "By Payee"), (TransactionsBy.Month, "By Month"));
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
        Present(Headings(columns), _list, new ReportSheet("", null));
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
        var g = Columns(columns.Length, r.Kind == ReportRowKind.Entry || r.Kind == ReportRowKind.Subheading && r.Cents is not null ? 16 : 0);
        g.Padding = new Thickness(16, 4, 16, 4);
        if (r.Line is { } line)
        {
            ReportLayout.Cell(g, Format.Date(line.Date), 0, null, null);
            for (var i = 0; i < columns.Length; i++) ReportLayout.Cell(g, columns[i].Text(line), i + 1, null, null);
        }
        else Grid.SetColumnSpan(ReportLayout.Cell(g, r.Name, 0, null, null, bold: true), last);
        if (r.Cents is { } c) ReportLayout.Cell(g, Format.Money(c), last, null, null, bold: r.Line is null, right: true).Style = ReportList.AmountStyle(c);
        return g;
    }
}
