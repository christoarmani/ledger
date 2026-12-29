using LedgerKit;

namespace Ledger.Tests;

public class DashboardTests
{
    static readonly DateOnly Today = new(2026, 12, 5);

    [Theory]
    [InlineData(Period.MonthToDate, "2026-12-01", "2026-12-05")]
    [InlineData(Period.QuarterToDate, "2026-10-01", "2026-12-05")]
    [InlineData(Period.YearToDate, "2026-01-01", "2026-12-05")]
    [InlineData(Period.LastMonth, "2026-11-01", "2026-11-30")]
    [InlineData(Period.LastQuarter, "2026-07-01", "2026-09-30")]
    [InlineData(Period.LastYear, "2025-01-01", "2025-12-31")]
    [InlineData(Period.Last7Days, "2026-11-29", "2026-12-05")]
    [InlineData(Period.Last90Days, "2026-09-07", "2026-12-05")]
    [InlineData(Period.Last6Months, "2026-06-06", "2026-12-05")]
    [InlineData(Period.Last12Months, "2025-12-06", "2026-12-05")]
    public void Ranges(Period p, string from, string to) =>
        Assert.Equal((DateOnly.Parse(from), DateOnly.Parse(to)), Dash.Range(p, Today));

    [Fact]
    public void LastQuarterInJanuaryIsLastYears()
    {
        Assert.Equal((new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31)), Dash.Range(Period.LastQuarter, new DateOnly(2027, 1, 15)));
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), Dash.Range(Period.LastMonth, new DateOnly(2027, 1, 15)));
    }

    [Fact]
    public void ChartDaysAreDailyForAMonthThenMonthEnds()
    {
        Assert.Equal(7, Dash.ChartDays(new DateOnly(2026, 11, 29), Today).Count);
        var year = Dash.ChartDays(new DateOnly(2025, 12, 6), Today);
        Assert.Equal(new DateOnly(2025, 12, 31), year[0]);
        Assert.Equal(new DateOnly(2026, 2, 28), year[2]);
        Assert.Equal(new DateOnly(2026, 11, 30), year[^2]);
        Assert.Equal(Today, year[^1]);
        Assert.Equal(13, year.Count);
    }

    [Fact]
    public void CardOrderKeepsNewCardsAndHidesHiddenOnes()
    {
        Assert.Equal(Enum.GetValues<DashCard>(), Dash.Shown([], []));
        Assert.Equal([DashCard.Recent, DashCard.Category, DashCard.Income, DashCard.Payees, DashCard.Uncategorized],
            Dash.Shown(["recent", "nonsense", "category"], ["netWorth"]));
        Assert.Equal(6, Dash.Ordered(["payees"]).Count);
        Assert.Equal("dashboard.accounts.netWorth", Dash.AccountsKey(DashCard.NetWorth)); // the Mac's key
    }

    [Fact]
    public void MoneyText()
    {
        Assert.Equal("$1,234.56", Dash.Dollars(123456));
        Assert.Equal("−$12.00", Dash.Dollars(-1200));
        Assert.Equal("+$5.00", Dash.Dollars(500, sign: true));
        Assert.Equal("$0.00", Dash.Dollars(0, sign: true));
        Assert.Equal("$47.2K", Dash.Compact(4_721_000));
        Assert.Equal("$1.5M", Dash.Compact(150_000_000));
        Assert.Equal("$950", Dash.Compact(95_000));
        Assert.Equal("$6K", Dash.AxisMoney(6000));
        Assert.Equal("−$2.5K", Dash.AxisMoney(-2500));
        Assert.Equal("$500", Dash.AxisMoney(500));
        Assert.Equal("$500K", Dash.AxisMoney(500_000));
        Assert.Equal("−$1M", Dash.AxisMoney(-1_000_000));
        Assert.Equal("−$1.25M", Dash.AxisMoney(-1_250_000));
        Assert.Equal(1000, Dash.Step(5000));
        Assert.Equal(2000, Dash.Step(5800));
        Assert.Equal(2500, Dash.Step(11000));
        // A small dip below $0 gets just the room it needs; a big one gets whole steps.
        var small = Dash.Axis(-100, 4800);
        Assert.Equal(-120, small.Low, 6);
        Assert.Equal((5000, 1000, 0), (small.High, small.Step, small.First));
        Assert.Equal((-2000, 6000, 2000, -2000), Dash.Axis(-1500, 4800));
        Assert.Equal((0, 5000, 1000, 0), Dash.Axis(0, 4800));
    }

    /// A card's Export as CSV: the core's quoting, byte-order mark and formula guard; a negative amount is left alone (R3-7).
    [Fact]
    public void ExportCsv()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ledger-test-{Guid.NewGuid():N}.csv");
        try
        {
            uniffi.ledger_core.LedgerCoreMethods.WriteCsv(path, [["Payee", "Spending"], ["Joe \"J\"", "1.00"], ["=1+1", "-2.50"]]);
            Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(path)[..3]);
            Assert.Equal("Payee,Spending\r\n\"Joe \"\"J\"\"\",1.00\r\n'=1+1,-2.50\r\n", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void BarRange()
    {
        var today = new DateOnly(2026, 12, 6);
        // Last 60 Days: 9 whole weeks ending today.
        Assert.Equal((new DateOnly(2026, 10, 5), today, true), Dash.BarRange(Period.Last60Days, today));
        Assert.Equal((new DateOnly(2026, 11, 30), today, true), Dash.BarRange(Period.Last7Days, today));
        // Last 12 Months: December to November, no partial month.
        Assert.Equal((new DateOnly(2025, 12, 1), new DateOnly(2026, 11, 30), false), Dash.BarRange(Period.Last12Months, today));
        Assert.Equal((new DateOnly(2026, 6, 1), new DateOnly(2026, 11, 30), false), Dash.BarRange(Period.Last6Months, today));
        // Other periods keep their own range: weekly under 92 days.
        Assert.True(Dash.BarRange(Period.LastQuarter, today).Weekly);
        Assert.False(Dash.BarRange(Period.YearToDate, today).Weekly);
    }
}
