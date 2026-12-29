using uniffi.ledger_core;

namespace LedgerKit;

/// A printed report's row, as on the Mac (PrintRow in mac/Ledger/Reports.swift): the category or an overall total, a
/// subcategory or group, or one entry. Each total sits on its own name's line (dad's Quicken for Windows layout).
public enum ReportRowKind { Heading, Subheading, Entry }

/// `Date` is empty on Account Balances, whose entries are an account and its balance.
public sealed record ReportRow(ReportRowKind Kind, string Name, long? Cents, string Date = "", string Memo = "");

/// A row of the Transactions report: a group's name (a Subheading without Cents), one of its entries (`Line`), "Total <group>",
/// and at the end the Heading "Total".
internal sealed record TransactionRow(ReportRowKind Kind, string Name, long? Cents, TransactionLine? Line = null);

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
