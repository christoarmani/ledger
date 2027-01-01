using LedgerKit;
using uniffi.ledger_core;

/// The Reports window's rows, groups and pages, on a new file with invented names and amounts.
public class ReportsTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
    readonly LedgerFile _f;
    readonly long _chk, _visa, _old, _wallet, _savings, _utilities, _electric, _water;

    public ReportsTests()
    {
        _f = LedgerFile.Create(Path.Combine(_dir, "Test.ldg"));
        _chk = _f.CreateAccount("Checking", AccountKind.Checking);
        _visa = _f.CreateAccount("Visa", AccountKind.Credit);
        _old = _f.CreateAccount("Old Checking", AccountKind.Checking);
        _wallet = _f.CreateAccount("Wallet", AccountKind.Cash);
        _savings = _f.CreateAccount("Savings", AccountKind.Savings);
        _utilities = _f.CreateCategory(null, "Utilities", false, "");
        _electric = _f.CreateCategory(_utilities, "Electric", false, "");
        _water = _f.CreateCategory(_utilities, "Water", false, "");
    }

    public void Dispose()
    {
        _f.Dispose();
        Directory.Delete(_dir, true);
    }

    void Add(long account, string date, string payee, long category, long cents, string memo = "") =>
        _f.AddTransaction(new TxnInput(account, date, "", payee, memo, Cleared.None, [new SplitInput(category, null, cents, "")]));

    /// The Dashboard's Income & Expense on a new file: this month alone until an account it shows has an earlier entry (W6-35).
    [Fact]
    public void ANewFilesBarsAreThisMonth()
    {
        var today = new DateOnly(2026, 12, 5);
        long[] all = [];
        Add(_chk, "2026-12-02", "Power Co", _electric, -4000);
        foreach (var p in new[] { Period.Last6Months, Period.Last12Months })
        {
            var (bars, weekly) = Dash.IncomeBars(_f, p, today, all);
            Assert.False(weekly);
            Assert.Equal(("2026-12-01", 4000L), (Assert.Single(bars).Month, bars[0].ExpenseCents));
        }
        Assert.Equal(12, Dash.IncomeBars(_f, Period.YearToDate, today, all).Bars.Length);

        Add(_visa, "2026-11-20", "Shop", _utilities, -100);
        var six = Dash.IncomeBars(_f, Period.Last6Months, today, all).Bars;
        Assert.Equal(("2026-06-01", "2026-11-01", 6), (six[0].Month, six[^1].Month, six.Length));
        Assert.Single(Dash.IncomeBars(_f, Period.Last6Months, today, [_chk]).Bars); // Checking still has none
        Add(_chk, "2020-01-01", "Shop", _utilities, 0); // long ago, and for nothing: an entry all the same
        Assert.Equal(6, Dash.IncomeBars(_f, Period.Last6Months, today, [_chk]).Bars.Length);
    }

    /// The category's total, then each subcategory's total with its entries; a closed account still counts (All Accounts).
    [Fact]
    public void CategoryRowsAndCsv()
    {
        Add(_chk, "2025-02-01", "Power Co", _electric, -4000, "January");
        Add(_chk, "2025-03-01", "Power Co", _electric, -4500);
        Add(_old, "2025-04-01", "City Water", _water, -2000);
        Add(_chk, "2025-05-01", "Town", _utilities, -100);
        Add(_chk, "2026-01-02", "Power Co", _electric, -9999); // outside the year
        _f.SetAccountClosed(_old, true);

        var report = _f.CategoryReport(_utilities, "2025-01-01", "2025-12-31", []);
        var rows = Reports.CategoryRows(report);
        Assert.Equal([ReportRowKind.Heading, ReportRowKind.Subheading, ReportRowKind.Entry, ReportRowKind.Subheading, ReportRowKind.Entry,
            ReportRowKind.Entry, ReportRowKind.Subheading, ReportRowKind.Entry], rows.Select(r => r.Kind));
        Assert.Equal(("Utilities", -10600L), (rows[0].Name, rows[0].Cents!.Value));
        Assert.Equal(("Utilities", -100L), (rows[1].Name, rows[1].Cents!.Value)); // filed on the category itself
        Assert.Equal(("Electric", -8500L), (rows[3].Name, rows[3].Cents!.Value));
        Assert.Equal(("Power Co", "January", -4000L), (rows[4].Name, rows[4].Memo, rows[4].Cents!.Value));
        Assert.Equal(("Water", -2000L), (rows[6].Name, rows[6].Cents!.Value));

        // Folded away: Electric's two entries; then everything under the category, whatever Electric is.
        Assert.All(Reports.Unfolded(rows, _ => false), Assert.True);
        Assert.Equal([true, true, true, true, false, false, true, true], Reports.Unfolded(rows, r => r == rows[3]));
        Assert.Equal([true, false, false, false, false, false, false, false], Reports.Unfolded(rows, r => r == rows[0]));
        Assert.Equal([true, false, false, false, false, false, false, false], Reports.Unfolded(rows, r => r == rows[0] || r == rows[3]));

        var csv = Reports.CategoryCsv(report);
        Assert.Equal(["Subcategory", "Date", "Description", "Memo", "Amount"], csv[0]);
        Assert.Equal(5, csv.Count);
        Assert.Equal(["Electric", "2025-02-01", "Power Co", "January", "-40.00"], csv[2]);

        // One account only.
        Assert.Equal(-8600, _f.CategoryReport(_utilities, "2025-01-01", "2025-12-31", [_chk]).TotalCents);
    }

    /// Bank (checking and savings), Cash, Credit Card, each with a total, and the overall total; closed accounts left out.
    [Fact]
    public void BalanceGroupsAndRows()
    {
        Add(_chk, "2025-01-01", "Pay", _utilities, 50000);
        Add(_chk, "2026-06-01", "Later", _utilities, -1000);
        Add(_savings, "2025-01-01", "Pay", _utilities, 20000);
        Add(_visa, "2025-02-01", "Shop", _utilities, -3000);
        Add(_old, "2025-01-01", "Pay", _utilities, 7000);
        _f.SetAccountClosed(_old, true);

        var groups = Reports.BalanceGroups(_f.Accounts(), id => _f.BalanceAsOf(id, "2025-12-31"));
        Assert.Equal(["Bank Accounts", "Cash Accounts", "Credit Card Accounts"], groups.Select(g => g.Title));
        Assert.Equal([("Checking", 50000L), ("Savings", 20000L)], groups[0].Rows);
        Assert.Equal(70000, groups[0].Total);
        Assert.Equal(0, groups[1].Total);
        Assert.Equal(-3000, groups[2].Total);

        var rows = Reports.BalanceRows(groups);
        Assert.Equal(new ReportRow(ReportRowKind.Subheading, "Total Bank Accounts", 70000), rows[3]);
        Assert.Equal(new ReportRow(ReportRowKind.Heading, "Overall Total", 67000), rows[^1]);
        Assert.Equal(11, rows.Count);
    }

    [Fact]
    public void GroupsWithNoOpenAccountAreLeftOut()
    {
        _f.SetAccountClosed(_wallet, true);
        Assert.DoesNotContain(Reports.BalanceGroups(_f.Accounts(), _ => 0), g => g.Title == "Cash Accounts");
        Assert.Equal([new ReportRow(ReportRowKind.Heading, "Overall Total", 0)], Reports.BalanceRows([]));
    }

    /// The Dates menu: the Dashboard's periods, then All dates and Custom, which the Dashboard doesn't get (W7-4).
    [Fact]
    public void DatesMenu()
    {
        Assert.Equal(Enum.GetValues<Period>().Select(Dash.Label).Concat(["All dates", "Custom"]), ReportDates.Choices.Select(c => c.Label));
        Assert.Equal(ReportDates.Choices.Length, ReportDates.Choices.Select(c => c.Key).Distinct().Count());
        Assert.Equal(Period.LastYear, ReportDates.Named(null, Period.LastYear).Period);
        Assert.Equal(Period.LastYear, ReportDates.Named("gone", Period.LastYear).Period);
        var all = ReportDates.Named("AllDates", Period.LastYear);
        Assert.Equal((" · All dates", "any date"), (all.TitleEnd, all.InSentence));
        Assert.Equal(("", "these dates"), (ReportDates.Custom.TitleEnd, ReportDates.Custom.InSentence));
        Assert.Equal((" · Last year", "last year"), (ReportDates.Choices[5].TitleEnd, ReportDates.Choices[5].InSentence));

        Add(_chk, "2019-05-04", "Shop", _utilities, -100);
        Add(_chk, "2026-02-01", "Shop", _utilities, -100);
        var today = new DateOnly(2026, 12, 5);
        var (from, to) = ReportDates.CustomDays(new Prefs(), today);
        Assert.Equal((new DateOnly(2026, 1, 1), today), (from, to));
        Assert.Equal(("2025-01-01", "2025-12-31"), ReportDates.Named("LastYear", Period.YearToDate).Range(_f, today, from, to));
        var ever = _f.AllDates("2026-12-05");
        Assert.Equal((ever.From, ever.To), all.Range(_f, today, from, to));
        Assert.Equal("2019-05-04", ever.From);

        var prefs = new Prefs { ReportsFrom = "2026-06-30", ReportsTo = "2026-06-01" };
        (from, to) = ReportDates.CustomDays(prefs, today);
        Assert.Equal(("2026-06-01", "2026-06-30"), ReportDates.Custom.Range(_f, today, from, to)); // the wrong way around
        Assert.Equal(new DateOnly(2026, 1, 1), ReportDates.CustomDays(new Prefs { ReportsFrom = "junk" }, today).From);
    }

    /// Transactions: each group's name, its entries and its total, then the total of all, as the core gives them (W7-6).
    [Fact]
    public void TransactionRowsAndColumns()
    {
        Add(_chk, "2026-02-01", "Power Co", _electric, -4000, "January");
        Add(_visa, "2026-03-01", "City Water", _water, -2000);
        Add(_chk, "2026-04-01", "Power Co", _electric, -4500);

        var rows = Reports.TransactionRows(_f.TransactionsReport(TransactionsBy.Payee, "2026-01-01", "2026-12-31", []));
        Assert.Equal([("City Water", null), ("City Water", -2000L), ("Total City Water", -2000L), ("Power Co", null), ("Power Co", -4000L), ("Power Co", -4500L), ("Total Power Co", -8500L), ("Total", -10500L)],
            rows.Select(r => (r.Name, r.Cents)));
        Assert.Equal(ReportRowKind.Heading, rows[^1].Kind);
        Assert.Equal([false, true, true, false, true, true, true, false], rows.Select(r => r.IsIndented));
        Assert.Equal(["By account", "By category", "By payee", "By month"], Enum.GetValues<TransactionsBy>().Select(Reports.Label));
        Assert.Equal(["By category", "By payee"], Enum.GetValues<SummaryBy>().Select(Reports.Label));
        Assert.Equal(["Total only", "By month", "By quarter", "By year"], new[] { ReportInterval.Total, ReportInterval.Month, ReportInterval.Quarter, ReportInterval.Year }.Select(Reports.Label));
        Assert.Equal(["This month vs. last month", "Year to date vs. last year", "Last year vs. year before"], new[] { ReportCompare.MonthToLastMonth, ReportCompare.YearToDateToLastYear, ReportCompare.LastYearToYearBefore }.Select(Reports.Label));
        Assert.Equal(["Transactions by Account", "Transactions by Category", "Transactions by Payee", "Transactions by Month"], Enum.GetValues<TransactionsBy>().Select(Reports.Title));
        Assert.Equal(3, rows.Count(r => r.Line is not null));

        Assert.Equal(["Payee", "Category", "Memo"], Reports.TransactionColumns(TransactionsBy.Account).Select(c => c.Name));
        Assert.Equal(["Account", "Payee", "Memo"], Reports.TransactionColumns(TransactionsBy.Category).Select(c => c.Name));
        Assert.Equal(["Account", "Payee", "Category", "Memo"], Reports.TransactionColumns(TransactionsBy.Month).Select(c => c.Name));
        Assert.Equal(["Checking", "Utilities:Electric", "January"], Reports.TransactionColumns(TransactionsBy.Payee).Select(c => c.Text(rows[4].Line!)));
        var csv = Reports.TransactionsCsv(_f.TransactionsReport(TransactionsBy.Payee, "2026-01-01", "2026-12-31", []));
        Assert.Equal(["Date", "Account", "Payee", "Category", "Memo", "Amount"], csv[0]);
        Assert.Equal(["2026-02-01", "Checking", "Power Co", "Utilities:Electric", "January", "-40.00"], csv[2]);
        Assert.Equal(4, csv.Count); // no totals
        // The same report again compares equal, so the page leaves the list on screen alone.
        Assert.Equal(rows, Reports.TransactionRows(_f.TransactionsReport(TransactionsBy.Payee, "2026-01-01", "2026-12-31", [])));
    }

    /// Summary: a column per month and Total, headed by the core's labels, titled as on the Mac (W7-7).
    [Fact]
    public void SummaryTable()
    {
        Add(_chk, "2026-01-05", "Power Co", _electric, -4000);
        Add(_chk, "2026-02-05", "City Water", _water, -2000);
        var table = _f.SummaryReport(SummaryBy.Category, ReportInterval.Month, "2026-01-01", "2026-02-28", []);
        var t = TableReport.Summary(table, SummaryBy.Category, ReportInterval.Month, " · Custom", "line");
        Assert.Equal(["Jan 2026", "Feb 2026", "Total"], t.AllHeaders);
        Assert.Equal(("Category", "Category Summary by Month", "Category Summary by Month · Custom", false), (t.NameHeader, t.Report, t.Title, t.IsTooWide));
        var electric = table.Rows.Single(r => r.Name == "Electric");
        Assert.Equal("Utilities:Electric", electric.FullName);
        Assert.Equal(["-40.00", "0.00", "-40.00"], t.Texts(electric));
        Assert.Empty(t.Texts(table.Rows.First(r => r.Kind == ReportTableRowKind.Heading)));
        Assert.Equal([4000L, 2000L], table.ChartCents); // the bars: spending, one per month and none for Total (W7-8)

        var csv = t.Csv();
        Assert.Equal(["Category", "Jan 2026", "Feb 2026", "Total"], csv[0]);
        Assert.Contains(csv, r => r.SequenceEqual(["Utilities:Electric", "-40.00", "0.00", "-40.00"]));
        Assert.All(csv, r => Assert.Equal(4, r.Length)); // headings have empty cells
        Assert.Equal("Category Summary by Month Custom", t.CsvName);

        // By category, by payee, in Transactions and in Itemized Categories: one figure.
        var payees = _f.SummaryReport(SummaryBy.Payee, ReportInterval.Total, "2026-01-01", "2026-02-28", []);
        Assert.Equal(table.Rows[^1].Cents[^1], payees.Rows[^1].Cents[^1]);
        Assert.Equal(-6000, payees.Rows[^1].Cents[^1]);
        Assert.Equal(-6000, _f.TransactionsReport(TransactionsBy.Category, "2026-01-01", "2026-02-28", []).TotalCents);
        Assert.Equal(-6000, _f.CategoryReport(_utilities, "2026-01-01", "2026-02-28", []).TotalCents);

        // The same again is the same; another entry isn't.
        TableReport Again() => TableReport.Summary(_f.SummaryReport(SummaryBy.Category, ReportInterval.Month, "2026-01-01", "2026-02-28", []), SummaryBy.Category, ReportInterval.Month, " · Custom", "line");
        Assert.True(t.Same(Again()));
        Add(_chk, "2026-02-06", "City Water", _water, -1);
        Assert.False(t.Same(Again()));

        // Past 20 years of months the core sends the columns and no rows.
        var wide = _f.SummaryReport(SummaryBy.Category, ReportInterval.Month, "1900-01-01", "2026-12-31", []);
        Assert.Empty(wide.Rows);
        Assert.True(TableReport.Summary(wide, SummaryBy.Category, ReportInterval.Month, "", "").IsTooWide);
        Assert.Equal("Payee Summary", TableReport.Summary(payees, SummaryBy.Payee, ReportInterval.Total, "", "").Title);
        Assert.Equal((true, false), (t.Landscape, TableReport.Summary(payees, SummaryBy.Payee, ReportInterval.Total, "", "").Landscape)); // paper (W7-11)
    }

    /// Comparison: two periods, the difference and the percent; only the accounts are on the line under the title (W7-9).
    [Fact]
    public void ComparisonTable()
    {
        Add(_chk, "2026-11-05", "Power Co", _electric, -4000);
        Add(_chk, "2026-12-02", "Power Co", _electric, -3000);
        var table = _f.ComparisonReport(SummaryBy.Payee, ReportCompare.MonthToLastMonth, "2026-12-05", []);
        var t = TableReport.Comparison(table, SummaryBy.Payee, ReportCompare.MonthToLastMonth, Reports.AccountsLine([]));
        Assert.Equal(("Payee Comparison", "Payee Comparison · This month vs. last month", "All accounts"), (t.Report, t.Title, t.Subtitle));
        Assert.Equal(["Difference", "%"], t.AllHeaders[2..]);
        Assert.All(t.Headers, h => Assert.Contains(" – ", h)); // the dates' style is checked elsewhere
        var row = table.Rows.Single(r => r.Name == "Power Co");
        var texts = t.Texts(row);
        Assert.Equal(4, texts.Length);
        Assert.Equal(["-40.00", "-30.00"], texts[..2].Order(StringComparer.Ordinal).Reverse()); // whichever period comes first
        Assert.Equal((1000L, "10.00"), (row.Change!.Cents, texts[2])); // less spending is above 0
        Assert.Equal(row.Change.Percent, texts[3]);
        Assert.Equal(["Power Co", .. texts[..3], row.Change.Percent.TrimEnd('%')], t.Csv().Single(r => r[0] == "Power Co")); // a plain number (W7-14)
        Assert.Equal("Payee Comparison This month vs. last month", t.CsvName);
        Add(_chk, "2026-12-03", "New Shop", _water, -500); // nothing to compare with: no percent
        var again = TableReport.Comparison(_f.ComparisonReport(SummaryBy.Payee, ReportCompare.MonthToLastMonth, "2026-12-05", []), SummaryBy.Payee, ReportCompare.MonthToLastMonth, "");
        Assert.Equal("–", again.Table.Rows.Single(r => r.Name == "New Shop").Change!.Percent);
        Assert.Equal("", again.Csv().Single(r => r[0] == "New Shop")[4]);
        Assert.Empty(table.ChartCents); Assert.False(t.Landscape);
    }

    /// Net Worth: the last column is Account Balances' overall total for that date (W7-10).
    [Fact]
    public void NetWorthTable()
    {
        Add(_chk, "2025-06-01", "Pay", _utilities, 50000);
        Add(_visa, "2026-01-15", "Shop", _utilities, -3000);
        Add(_savings, "2026-02-10", "Pay", _utilities, 700);
        var table = _f.NetWorthReport(ReportInterval.Month, "2026-01-01", "2026-02-20", []);
        var t = TableReport.NetWorth(table, ReportInterval.Month, " · Year to date", "line");
        Assert.Equal(("Account", "Net Worth by Month · Year to date", true, 2), (t.NameHeader, t.Title, t.Balances, t.Headers.Length)); Assert.True(t.Landscape);
        Assert.Equal(["2026-01-31", "2026-02-20"], table.Columns.Select(c => c.To));
        var total = Reports.BalanceGroups(_f.Accounts(), id => _f.BalanceAsOf(id, "2026-02-20")).Sum(g => g.Total);
        Assert.Equal(47700, total);
        Assert.Equal([47000L, total], table.Rows[^1].Cents);
        Assert.Equal([47000L, total], table.ChartCents);
    }

    /// A wide table on paper (W7-12): the columns' own widths if they fit once the names are cut to no less than 160; else
    /// equal ones, the rest on the next pages.
    [Fact]
    public void WideTablesGoOnTheNextPages()
    {
        // They fit: the names get the room that is left.
        var one = PrintColumns.Split(720, 200, [80, 80, 100]);
        Assert.Equal(460, one.Names);
        Assert.Equal((0, 3), (Assert.Single(one.Parts).First, one.Parts[0].Widths.Length));
        Assert.Equal([80, 80, 100], one.Parts[0].Widths);
        // They fit with the names cut to exactly 160, but not to 159. Names that need less aren't in the way.
        Assert.Equal(160, PrintColumns.Split(720, 250, [280, 280]).Names);
        Assert.Equal(2, PrintColumns.Split(719, 250, [280, 280]).Parts.Count);
        Assert.Single(PrintColumns.Split(620, 50, [280, 280]).Parts);

        // 11 columns beside names of 220, 500 for the columns: 5 a page, the last page's in the same places.
        var many = PrintColumns.Split(720, 220, [.. Enumerable.Repeat(90d, 10), 95]);
        Assert.Equal(220, many.Names);
        Assert.Equal([(0, 5), (5, 5), (10, 1)], many.Parts.Select(p => (p.First, p.Widths.Length)));
        Assert.All(many.Parts.SelectMany(p => p.Widths), w => Assert.Equal(100, w));
        // Names are never wider than 200 points there, and a column wider than the paper still gets a page.
        Assert.Equal(800 / 3.0, PrintColumns.Split(720, 5000, [300, 300]).Names);
        Assert.Equal(2, PrintColumns.Split(300, 200, [500, 500]).Parts.Count);
    }

    [Fact]
    public void PagesHoldWholeRows()
    {
        Assert.Equal(40, Reports.RowsPerPage(1056 - 96, 100, 30, 20.5));
        Assert.Equal(1, Reports.RowsPerPage(100, 90, 30, 20));
        Assert.Equal([(0, 40), (40, 40), (80, 3)], Reports.Pages(83, 40));
        Assert.Equal([(0, 40)], Reports.Pages(40, 40));
        Assert.Equal([(0, 0)], Reports.Pages(0, 40));
        Assert.Equal("Page 2 of 3", Reports.PageOf(2, 3));
    }

    [Fact]
    public void HeaderAndFooterText()
    {
        // Date text follows Format.DateStyle, which other test classes change while these run, so only the rest is checked.
        Assert.EndsWith(" · All accounts", Reports.Subtitle(("2025-01-01", "2025-12-31"), []));
        Assert.Contains(" through ", Reports.Subtitle(("2025-01-01", "2025-12-31"), []));
        Assert.EndsWith(" · Checking, Visa", Reports.Subtitle(("2025-01-01", "2025-12-31"), ["Checking", "Visa"]));
        Assert.StartsWith("Itemized Categories printed from Dad on ", Reports.Footer(Reports.Categories, "Dad", new(2027, 1, 4)));
    }
}
