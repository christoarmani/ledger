using System.Globalization;
using uniffi.ledger_core;

namespace LedgerKit;

/// The Dashboard's six cards, as on the Mac (mac/Ledger/Dashboard.swift). The order of the names is the order the cards
/// start in.
public enum DashCard { Category, Income, NetWorth, Payees, Recent, Uncategorized }

/// The periods every card offers, as on the Mac.
public enum Period
{
    MonthToDate, QuarterToDate, YearToDate, LastMonth, LastQuarter, LastYear,
    Last7Days, Last14Days, Last30Days, Last60Days, Last90Days, Last6Months, Last12Months,
}

/// What the Dashboard works out without the screen: names, periods, the net worth chart's days and its money text
/// (the figures themselves come from core/src/dashboard.rs).
public static class Dash
{
    /// The name in the file's settings and in Prefs; the same as the Mac's, so a file's card accounts carry across.
    public static string Key(DashCard c) => c switch
    {
        DashCard.Category => "category",
        DashCard.Income => "income",
        DashCard.NetWorth => "netWorth",
        DashCard.Payees => "payees",
        DashCard.Recent => "recent",
        _ => "uncategorized",
    };

    public static DashCard? FromKey(string key) => Enum.GetValues<DashCard>().Cast<DashCard?>().FirstOrDefault(c => Key(c!.Value) == key);

    /// Sentence case, as in the Windows design.
    public static string Title(DashCard c) => c switch
    {
        DashCard.Category => "Spending by category",
        DashCard.Income => "Income and expense",
        DashCard.NetWorth => "Net worth",
        DashCard.Payees => "Top spending payees",
        DashCard.Recent => "Recent transactions",
        _ => "Uncategorized transactions",
    };

    /// The zero state: title, message, and the header's summary.
    public static (string Title, string Message, string Summary) Empty(DashCard c) => c switch
    {
        DashCard.Category => ("No spending yet", "Categorized expenses in this period appear here.", "Total: $0.00"),
        DashCard.Income => ("No income or expenses", "Try a longer time period, or add a transaction.", "No activity"),
        DashCard.NetWorth => ("No balances to chart", "Add an account to start tracking your net worth.", "No accounts"),
        DashCard.Payees => ("No payees yet", "The payees you spend the most with appear here.", "$0.00 of $0.00"),
        DashCard.Recent => ("No transactions found", "Try changing the time period at the top of this card.", "None"),
        _ => ("All caught up", "Every transaction in this period has a category.", "No transactions"),
    };

    public static Period DefaultPeriod(DashCard c) => c == DashCard.Recent ? Period.Last90Days : Period.Last12Months;

    /// The file setting with the accounts a card follows: "3,7", or none for every account.
    public static string AccountsKey(DashCard c) => $"dashboard.accounts.{Key(c)}";

    /// Cards in the saved order, with any not listed added at the end, less the hidden ones.
    public static List<DashCard> Shown(IEnumerable<string> order, IEnumerable<string> hidden)
    {
        var listed = order.Select(FromKey).OfType<DashCard>().Distinct().ToList();
        var off = hidden.ToHashSet();
        return [.. listed.Concat(Enum.GetValues<DashCard>().Except(listed)).Where(c => !off.Contains(Key(c)))];
    }

    /// Every card in the saved order, hidden ones included, for Customize dashboard.
    public static List<DashCard> Ordered(IEnumerable<string> order) => Shown(order, []);

    public static string Label(Period p) => p switch
    {
        Period.MonthToDate => "Month to date",
        Period.QuarterToDate => "Quarter to date",
        Period.YearToDate => "Year to date",
        Period.LastMonth => "Last month",
        Period.LastQuarter => "Last quarter",
        Period.LastYear => "Last year",
        Period.Last7Days => "Last 7 days",
        Period.Last14Days => "Last 14 days",
        Period.Last30Days => "Last 30 days",
        Period.Last60Days => "Last 60 days",
        Period.Last90Days => "Last 90 days",
        Period.Last6Months => "Last 6 months",
        _ => "Last 12 months",
    };

    /// First and last day, both included.
    public static (DateOnly From, DateOnly To) Range(Period p, DateOnly today)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        var quarter = new DateOnly(today.Year, (today.Month - 1) / 3 * 3 + 1, 1);
        var year = new DateOnly(today.Year, 1, 1);
        (DateOnly, DateOnly) Back(DateOnly start) => (start.AddDays(1), today);
        return p switch
        {
            Period.MonthToDate => (month, today),
            Period.QuarterToDate => (quarter, today),
            Period.YearToDate => (year, today),
            Period.LastMonth => (month.AddMonths(-1), month.AddDays(-1)),
            Period.LastQuarter => (quarter.AddMonths(-3), quarter.AddDays(-1)),
            Period.LastYear => (year.AddYears(-1), year.AddDays(-1)),
            Period.Last7Days => Back(today.AddDays(-7)),
            Period.Last14Days => Back(today.AddDays(-14)),
            Period.Last30Days => Back(today.AddDays(-30)),
            Period.Last60Days => Back(today.AddDays(-60)),
            Period.Last90Days => Back(today.AddDays(-90)),
            Period.Last6Months => Back(today.AddMonths(-6)),
            _ => Back(today.AddMonths(-12)),
        };
    }

    /// Income & Expense's bars (W3-18, Chris 2026-12-06), like Period.barRange on the Mac: weekly for periods under 3 months,
    /// else monthly. Last N Days rounds out to whole weeks back from today, so no bar is short; Last 6 and 12 Months are whole
    /// months ending last month, so none is empty.
    public static (DateOnly From, DateOnly To, bool Weekly) BarRange(Period p, DateOnly today)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        (DateOnly, DateOnly, bool) Days(int n) => (today.AddDays(1 - 7 * ((n + 6) / 7)), today, true);
        (DateOnly, DateOnly, bool) Months(int n) => (month.AddMonths(-n), month.AddDays(-1), false);
        switch (p)
        {
            case Period.Last7Days: return Days(7);
            case Period.Last14Days: return Days(14);
            case Period.Last30Days: return Days(30);
            case Period.Last60Days: return Days(60);
            case Period.Last90Days: return Days(90);
            case Period.Last6Months: return Months(6);
            case Period.Last12Months: return Months(12);
            default:
                var (from, to) = Range(p, today);
                return (from, to, to.DayNumber - from.DayNumber < 92);
        }
    }

    /// Income & Expense's bars for `accounts` (none: every account). While none of them has an entry before this month, Last 6
    /// and 12 Months show this month alone, so the first month isn't empty (W6-35, Chris 2026-12-24; the Mac's `incomeBars`).
    internal static (MonthFlow[] Bars, bool Weekly) IncomeBars(LedgerFile file, Period p, DateOnly today, long[] accounts)
    {
        var (from, to, weekly) = BarRange(p, today);
        var bars = weekly ? file.IncomeExpenseByWeek(Format.Iso(from), Format.Iso(to), accounts) : file.IncomeExpenseByMonth(Format.Iso(from), Format.Iso(to), accounts);
        if (p is not (Period.Last6Months or Period.Last12Months) || bars.Any(b => b.IncomeCents != 0 || b.ExpenseCents != 0)
            || file.DashboardTransactions("1900-01-01", Format.Iso(to), accounts, false).Length > 0) return (bars, weekly);
        return (file.IncomeExpenseByMonth(Format.Iso(to.AddDays(1)), Format.Iso(today), accounts), false);
    }

    /// The net worth chart's points: each day for a month or less, else the end of each month, and the last day.
    public static List<DateOnly> ChartDays(DateOnly from, DateOnly to)
    {
        var days = new List<DateOnly>();
        if (to.DayNumber - from.DayNumber <= 31)
        {
            for (var d = from; d <= to; d = d.AddDays(1)) days.Add(d);
            return days;
        }
        static DateOnly MonthEnd(DateOnly d) => new DateOnly(d.Year, d.Month, 1).AddMonths(1).AddDays(-1);
        for (var d = MonthEnd(from); d < to; d = MonthEnd(d.AddDays(1))) days.Add(d);
        days.Add(to);
        return days;
    }

    /// "$1,234.56", "−$12.00", "+$5.00" with `sign`: the design's money, on the core's number text.
    public static string Dollars(long cents, bool sign = false) =>
        (cents < 0 ? "−" : sign && cents > 0 ? "+" : "") + "$" + Format.Money(cents == long.MinValue ? long.MaxValue : Math.Abs(cents));

    /// "$47.2K" in the middle of the donut.
    public static string Compact(long cents)
    {
        var d = cents / 100.0;
        return d >= 1_000_000 ? $"${(d / 1_000_000).ToString("0.0", CultureInfo.InvariantCulture)}M"
            : d >= 1000 ? $"${(d / 1000).ToString("0.0", CultureInfo.InvariantCulture)}K"
            : $"${d.ToString("0", CultureInfo.InvariantCulture)}";
    }

    /// "$6K", "−$2K", "$1.5K", "$500", "−$1.25M" on a chart's money axis.
    public static string AxisMoney(double dollars)
    {
        var a = Math.Abs(dollars);
        var sign = dollars < 0 ? "−" : "";
        return a >= 1_000_000 ? $"{sign}${(a / 1_000_000).ToString("0.##", CultureInfo.InvariantCulture)}M"
            : a >= 1000 ? $"{sign}${(a / 1000).ToString(a % 1000 == 0 ? "0" : "0.0", CultureInfo.InvariantCulture)}K" : $"{sign}${(long)a}";
    }

    /// A round step for a money axis, so about `lines` gridlines cover `span` dollars: 1, 2, 2.5 or 5 times a power of ten.
    public static double Step(double span, int lines = 5)
    {
        if (span <= 0) return 1;
        var raw = span / lines;
        var ten = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (var m in new[] { 1, 2, 2.5, 5, 10 }) if (m * ten >= raw) return m * ten;
        return 10 * ten;
    }

    /// A chart's money axis for values from `low` to `high`: its ends, its step and the first gridline. A small dip below $0
    /// gets just the room it needs, not a whole step with a "−$5K" label (Chris, 2026-12-06).
    public static (double Low, double High, double Step, double First) Axis(double low, double high)
    {
        var step = Step(high - low);
        var hi = Math.Ceiling(high / step) * step;
        var lo = low < 0 && -low < step / 2 ? low * 1.2 : Math.Floor(low / step) * step;
        if (hi <= lo) hi = lo + step;
        return (lo, hi, step, Math.Ceiling(lo / step) * step);
    }

    /// "Mar 4" for a list row.
    public static string ShortDate(string iso) => DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("MMM d", CultureInfo.InvariantCulture);
}
