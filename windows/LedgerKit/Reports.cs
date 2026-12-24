using uniffi.ledger_core;

namespace LedgerKit;

/// A printed report's row, as on the Mac (PrintRow in mac/Ledger/Reports.swift): the category or an overall total, a
/// subcategory or group, or one entry. Each total sits on its own name's line (dad's Quicken for Windows layout).
public enum ReportRowKind { Heading, Subheading, Entry }

/// `Date` is empty on Account Balances, whose entries are an account and its balance.
public sealed record ReportRow(ReportRowKind Kind, string Name, long? Cents, string Date = "", string Memo = "");

/// One Account Balances group: "Bank Accounts" and its open accounts with their balances.
public sealed record BalanceGroup(string Title, List<(string Name, long Cents)> Rows)
{
    public long Total => Rows.Sum(r => r.Cents);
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
    public static string Subtitle(DateOnly from, DateOnly to, IReadOnlyList<string> accounts) =>
        $"{Format.Date(from)} through {Format.Date(to)} · {(accounts.Count == 0 ? "All accounts" : string.Join(", ", accounts))}";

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
