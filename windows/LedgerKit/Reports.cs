using uniffi.ledger_core;

namespace LedgerKit;

/// A printed report's row, as on the Mac (PrintRow in mac/Ledger/Reports.swift): the category or an overall total, a
/// subcategory or group, or one entry. Each total sits on its own name's line (dad's Quicken for Windows layout).
public enum ReportRowKind { Heading, Subheading, Entry }

/// `Date` is empty on Account Balances, whose entries are an account and its balance.
public sealed record ReportRow(ReportRowKind Kind, string Name, long? Cents, string Date = "", string Memo = "");

/// A row of the Transactions report: a group's name (a Subheading without Cents), one of its entries (`Line`), "Total <group>",
/// and at the end the Heading "Total".
internal sealed record TransactionRow(ReportRowKind Kind, string Name, long? Cents, TransactionLine? Line = null)
{
    /// Entries and a group's total sit under the group's name.
    public bool IsIndented => Kind == ReportRowKind.Entry || Kind == ReportRowKind.Subheading && Cents is not null;
}

/// Summary, Comparison or Net Worth: the core's table with the words around it (the Mac's `ReportSheet`). `Headers` has one
/// text per column of the table; `Report` is the title without its dates, for the footer; `Changes` adds Difference and %.
internal sealed record TableReport(ReportTable Table, string[] Headers, string NameHeader, string Report, string TitleEnd, string Subtitle, bool Changes = false, bool Balances = false, bool Landscape = false)
{
    public string Title => Report + TitleEnd;
    public string[] AllHeaders => Changes ? [.. Headers, "Difference", "%"] : Headers;

    /// 20 years of months at most: a mistyped year would ask for thousands of columns. The core sends such a table without
    /// rows, so ask this first.
    public bool IsTooWide => Headers.Length > 241;

    public static TableReport Summary(ReportTable t, SummaryBy by, ReportInterval interval, string titleEnd, string subtitle) =>
        new(t, [.. t.Columns.Select(c => c.Label)], Reports.Name(by), $"{Reports.Name(by)} Summary{Reports.TitleEnd(interval)}", titleEnd, subtitle, Landscape: interval != ReportInterval.Total);

    /// Compare sets both periods, so the line under the title has the accounts only.
    public static TableReport Comparison(ReportTable t, SummaryBy by, ReportCompare compare, string subtitle) =>
        new(t, [.. t.Columns.Select(c => $"{Format.Date(c.From)} – {Format.Date(c.To)}")], Reports.Name(by), $"{Reports.Name(by)} Comparison", $" · {Reports.Label(compare)}", subtitle, Changes: true);

    public static TableReport NetWorth(ReportTable t, ReportInterval interval, string titleEnd, string subtitle) =>
        new(t, [.. t.Columns.Select(c => Format.Date(c.To))], "Account", $"Net Worth{Reports.TitleEnd(interval)}", titleEnd, subtitle, Balances: true, Landscape: true);

    /// Every column's text but the name's; none on a heading.
    public string[] Texts(ReportTableRow r) =>
        [.. r.Cents.Select(Format.Money), .. r.Change is { } c ? [Format.Money(c.Cents), c.Percent] : Array.Empty<string>()];

    /// Subcategories by their full names ("Auto:Fuel"), headings with empty cells, and the percent as a plain number: with
    /// its sign, or as "–", Excel would take it for text.
    public List<string[]> Csv() =>
        [[NameHeader, .. AllHeaders], .. Table.Rows.Select(r => (string[])[r.FullName, .. r.Kind == ReportTableRowKind.Heading ? AllHeaders.Select(_ => "") : Plain(r)])];

    IEnumerable<string> Plain(ReportTableRow r) =>
        [.. r.Cents.Select(Format.Money), .. r.Change is { } c ? [Format.Money(c.Cents), c.Percent == "–" ? "" : c.Percent.Replace("%", "")] : Array.Empty<string>()];

    /// "Payee Comparison Last year vs. year before".
    public string CsvName => Title.Replace(" ·", "");

    /// The same report with the same figures: a change to the file didn't alter it.
    public bool Same(TableReport o) =>
        (NameHeader, Title, Subtitle, Changes, Balances) == (o.NameHeader, o.Title, o.Subtitle, o.Changes, o.Balances)
        && Headers.SequenceEqual(o.Headers) && Table.ChartCents.SequenceEqual(o.Table.ChartCents) && Table.Rows.Length == o.Table.Rows.Length
        && Table.Rows.Zip(o.Table.Rows).All(p => (p.First.Kind, p.First.Name, p.First.FullName, p.First.Depth, p.First.Change) == (p.Second.Kind, p.Second.Name, p.Second.FullName, p.Second.Depth, p.Second.Change)
            && p.First.Cents.SequenceEqual(p.Second.Cents));
}

/// A wide table on paper: which columns each run of pages has and how wide everything is, in 1/96 inch (the Mac's
/// `printTable`). `Names` is the name column's width, repeated on every page.
internal sealed record PrintColumns(double Names, List<(int First, double[] Widths)> Parts)
{
    /// Names are cut to no less than 120 points to keep one page, and on several pages are never wider than 200.
    const double LeastNames = 160, MostNames = 800 / 3.0;

    /// `widest` is what the longest name needs, `widths` what each column does with its gap. If they fit beside the names
    /// they keep their widths, on one page; else every column is as wide as the next, as many as fit, and the last page's
    /// keep the same places.
    public static PrintColumns Split(double paper, double widest, double[] widths)
    {
        var wanted = Math.Min(widest, MostNames);
        var room = paper - widths.Sum();
        if (room >= Math.Min(wanted, LeastNames)) return new(room, [(0, widths)]);
        var fit = Math.Max(1, (int)((paper - wanted) / widths.Max()));
        var each = (paper - wanted) / fit;
        return new(wanted, [.. widths.Chunk(fit).Select((w, i) => (i * fit, Enumerable.Repeat(each, w.Length).ToArray()))]);
    }
}

/// One Account Balances group: "Bank Accounts" and its open accounts with their balances.
public sealed record BalanceGroup(string Title, List<(string Name, long Cents)> Rows)
{
    public long Total => Rows.Sum(r => r.Cents);
}

/// A choice in a report's Dates menu: the Dashboard's periods, then All dates and Custom (the Mac's `ReportDates`). Not in
/// `Period`, so the Dashboard's own menus don't get these two. `Key` is the name in Prefs.
internal sealed record ReportDates(string Key, string Label, Period? Period)
{
    static readonly ReportDates All = new("AllDates", "All dates", null);
    public static readonly ReportDates Custom = new("Custom", "Custom", null);
    public static readonly ReportDates[] Choices = [.. Enum.GetValues<Period>().Select(p => new ReportDates(p.ToString(), Dash.Label(p), p)), All, Custom];

    /// The choice kept in Prefs, or `start` the first time.
    public static ReportDates Named(string? key, Period start) => Choices.FirstOrDefault(c => c.Key == key) ?? Choices.First(c => c.Period == start);

    /// At the end of a report's title; custom days are on the line under it.
    public string TitleEnd => this == Custom ? "" : $" · {Label}";

    /// "Nothing in Auto for last year."
    public string InSentence => this == All ? "any date" : this == Custom ? "these dates" : Label.ToLowerInvariant();

    /// First and last day as YYYY-MM-DD, both included. `from` and `to` are Custom's.
    public (string From, string To) Range(LedgerFile file, DateOnly today, DateOnly from, DateOnly to)
    {
        if (this == All) return file.AllDates(Format.Iso(today)) is var d ? (d.From, d.To) : default;
        if (Period is { } p) (from, to) = Dash.Range(p, today);
        if (from > to) (from, to) = (to, from); // typed the wrong way around
        return (Format.Iso(from), Format.Iso(to));
    }

    /// Custom's days as kept in Prefs: January 1 and today until others are picked.
    public static (DateOnly From, DateOnly To) CustomDays(Prefs prefs, DateOnly today) =>
        (Day(prefs.ReportsFrom) ?? new(today.Year, 1, 1), Day(prefs.ReportsTo) ?? today);

    static DateOnly? Day(string? iso) =>
        DateOnly.TryParseExact(iso, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : null;
}

/// What the Reports window works out without the screen (docs/REPORTS.md): rows to show and print, CSV rows, balance groups
/// and pages. The figures come from the core (core/src/reports.rs and balance_as_of).
internal static class Reports
{
    public const string Categories = "Itemized Categories", Balances = "Account Balances";

    // The menus' choices, in sentence case like the Dates menu (Chris, 2026-12-29).
    public static string Label(TransactionsBy by) => by switch { TransactionsBy.Account => "By account", TransactionsBy.Category => "By category", TransactionsBy.Payee => "By payee", _ => "By month" };
    public static string Label(SummaryBy by) => $"By {Name(by).ToLowerInvariant()}";
    public static string Label(ReportInterval i) => i switch { ReportInterval.Total => "Total only", ReportInterval.Month => "By month", ReportInterval.Quarter => "By quarter", _ => "By year" };
    public static string Label(ReportCompare c) => c switch
    {
        ReportCompare.MonthToLastMonth => "This month vs. last month",
        ReportCompare.YearToDateToLastYear => "Year to date vs. last year",
        _ => "Last year vs. year before",
    };

    public static string Name(SummaryBy by) => by == SummaryBy.Category ? "Category" : "Payee";
    /// "Category Summary by Month".
    public static string TitleEnd(ReportInterval i) => i == ReportInterval.Total ? "" : $" {InTitle(Label(i))}";
    /// "Transactions by Payee".
    public static string Title(TransactionsBy by) => $"Transactions {InTitle(Label(by))}";
    /// "by Month": a report's name keeps its capitals.
    static string InTitle(string label) => $"by {char.ToUpperInvariant(label[3])}{label[4..]}";

    /// The category with its grand total, then each subcategory with its total and its entries.
    public static List<ReportRow> CategoryRows(CategoryReport r)
    {
        List<ReportRow> rows = [new(ReportRowKind.Heading, r.Name, r.TotalCents)];
        foreach (var g in r.Groups)
        {
            rows.Add(new(ReportRowKind.Subheading, g.Name, g.TotalCents));
            rows.AddRange(g.Lines.Select(l => new ReportRow(ReportRowKind.Entry, l.Payee, l.AmountCents, Format.Date(l.Date), l.Memo)));
        }
        return rows;
    }

    /// Which of the Categories report's rows are on screen when some are folded: the category's own row hides everything under
    /// it, a subcategory's row its entries. Print and Export have every row, folded or not, as on the Mac.
    public static bool[] Unfolded(IReadOnlyList<ReportRow> rows, Func<ReportRow, bool> folded)
    {
        var shown = new bool[rows.Count];
        bool top = true, group = true;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            shown[i] = r.Kind switch { ReportRowKind.Heading => true, ReportRowKind.Subheading => top, _ => top && group };
            if (r.Kind == ReportRowKind.Heading) (top, group) = (!folded(r), true);
            else if (r.Kind == ReportRowKind.Subheading) group = !folded(r);
        }
        return shown;
    }

    /// The Mac's columns, one row per entry.
    public static List<string[]> CategoryCsv(CategoryReport r) =>
        [["Subcategory", "Date", "Description", "Memo", "Amount"],
         .. r.Groups.SelectMany(g => g.Lines.Select(l => new[] { g.Name, l.Date, l.Payee, l.Memo, Format.Money(l.AmountCents) }))];

    /// The Transactions report's rows, in the core's order with the core's totals.
    public static List<TransactionRow> TransactionRows(TransactionsReport r) =>
        [.. r.Groups.SelectMany(g => (TransactionRow[])
            [new(ReportRowKind.Subheading, g.Name, null),
             .. g.Lines.Select(l => new TransactionRow(ReportRowKind.Entry, l.Payee, l.AmountCents, l)),
             new(ReportRowKind.Subheading, $"Total {g.Name}", g.TotalCents)]),
         new(ReportRowKind.Heading, "Total", r.TotalCents)];

    /// One row per entry with every column, and no totals.
    public static List<string[]> TransactionsCsv(TransactionsReport r) =>
        [["Date", "Account", "Payee", "Category", "Memo", "Amount"],
         .. r.Groups.SelectMany(g => g.Lines.Select(l => new[] { l.Date, l.Account, l.Payee, l.Category, l.Memo, Format.Money(l.AmountCents) }))];

    /// The columns between Date and Amount, without the one the report is grouped by.
    public static (string Name, Func<TransactionLine, string> Text)[] TransactionColumns(TransactionsBy by)
    {
        (TransactionsBy? By, string Name, Func<TransactionLine, string> Text)[] all =
            [(TransactionsBy.Account, "Account", l => l.Account), (TransactionsBy.Payee, "Payee", l => l.Payee), (TransactionsBy.Category, "Category", l => l.Category), (null, "Memo", l => l.Memo)];
        return [.. all.Where(c => c.By != by).Select(c => (c.Name, c.Text))];
    }

    /// Quicken's groups, in its order.
    static readonly (string Title, AccountKind[] Kinds)[] Groups =
        [("Bank Accounts", new[] { AccountKind.Checking, AccountKind.Savings }), ("Cash Accounts", new[] { AccountKind.Cash }), ("Credit Card Accounts", new[] { AccountKind.Credit })];

    /// Open accounts only, as the sidebar's net worth counts them (N6), in the file's order. Groups with no account are left out.
    public static List<BalanceGroup> BalanceGroups(IEnumerable<Account> accounts, Func<long, long> balance)
    {
        var open = accounts.Where(a => !a.Closed).ToList();
        return [.. Groups
            .Select(g => new BalanceGroup(g.Title, [.. open.Where(a => g.Kinds.Contains(a.Kind)).Select(a => (a.Name, balance(a.Id)))]))
            .Where(g => g.Rows.Count > 0)];
    }

    /// Each group, its accounts and its total, then the overall total.
    public static List<ReportRow> BalanceRows(List<BalanceGroup> groups)
    {
        List<ReportRow> rows = [];
        foreach (var g in groups)
        {
            rows.Add(new(ReportRowKind.Subheading, g.Title, null));
            rows.AddRange(g.Rows.Select(r => new ReportRow(ReportRowKind.Entry, r.Name, r.Cents)));
            rows.Add(new(ReportRowKind.Subheading, $"Total {g.Title}", g.Total));
        }
        rows.Add(new(ReportRowKind.Heading, "Overall Total", groups.Sum(g => g.Total)));
        return rows;
    }

    /// The line under the title: "1/1/2025 through 12/31/2025 · All accounts".
    public static string Subtitle((string From, string To) range, IReadOnlyList<string> accounts) =>
        $"{Format.Date(range.From)} through {Format.Date(range.To)} · {AccountsLine(accounts)}";

    public static string AccountsLine(IReadOnlyList<string> accounts) => accounts.Count == 0 ? "All accounts" : string.Join(", ", accounts);

    /// Every page's footer, left: "Itemized Categories printed from Dad on 1/4/2027".
    public static string Footer(string report, string fileName, DateOnly today) => $"{report} printed from {fileName} on {Format.Date(today)}";

    /// Every page's footer, right.
    public static string PageOf(int page, int pages) => $"Page {page} of {pages}";

    /// How many rows fit on a page: the height between the header and the footer over one row's height, at least one.
    public static int RowsPerPage(double pageHeight, double header, double footer, double row) => Math.Max(1, (int)((pageHeight - header - footer) / row));

    /// The rows each page prints, as first row and count, in order; always at least one page, so an empty report still prints
    /// its headings.
    public static List<(int First, int Count)> Pages(int rows, int perPage)
    {
        List<(int, int)> pages = [];
        for (var i = 0; i < rows; i += perPage) pages.Add((i, Math.Min(perPage, rows - i)));
        return pages.Count == 0 ? [(0, 0)] : pages;
    }
}
