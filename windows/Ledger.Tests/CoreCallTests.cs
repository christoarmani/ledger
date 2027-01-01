using uniffi.ledger_core;

/// The core calls Import Statement, the Dashboard and Record Payment use (round 4, R3-W12). Invented names and amounts.
public class CoreCallTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
    readonly LedgerFile _f;
    readonly long _chk, _visa, _food, _pay;

    public CoreCallTests()
    {
        _f = LedgerFile.Create(Path.Combine(_dir, "Test.ldg"));
        _chk = _f.CreateAccount("Checking", AccountKind.Checking);
        _visa = _f.CreateAccount("Visa", AccountKind.Credit);
        _food = _f.CreateCategory(null, "Food", false, "");
        _pay = _f.CreateCategory(null, "Salary", true, "");
    }

    public void Dispose()
    {
        _f.Dispose();
        Directory.Delete(_dir, true);
    }

    long Add(long account, string date, string payee, long category, long cents) =>
        _f.AddTransaction(new TxnInput(account, date, "", payee, "", Cleared.None, [new SplitInput(category, null, cents, "")]));

    string Csv(string name, params string[] lines)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, string.Join("\r\n", ["Date,Description,Amount", .. lines]) + "\r\n");
        return path;
    }

    /// Preview: a payee whose name is in the bank name is suggested with its one category; an unknown one is blank. Add: a
    /// payee typed in other capitals is the existing one (R3-5), and the bank name is linked, so the next statement knows it.
    [Fact]
    public void StatementPreviewAddAndBankNames()
    {
        Add(_visa, "2026-11-20", "Corner Market", _food, -500);
        var csv = Csv("nov.csv", "12/01/2026,CORNER MARKET 0042,12.34", "12/03/2026,NEW SHOP 77,20.00");

        var preview = _f.PreviewStatement(_visa, csv);
        Assert.Equal(2, preview.Lines.Length);
        var corner = preview.Lines.Single(l => l.BankName.StartsWith("CORNER"));
        Assert.Equal((PayeeMatch.Suggested, "Corner Market", (long?)_food, -1234L), (corner.Matched, corner.Payee, corner.CategoryId, corner.AmountCents));
        var shop = preview.Lines.Single(l => l.BankName.StartsWith("NEW SHOP"));
        Assert.Equal((PayeeMatch.New, "", (long?)null), (shop.Matched, shop.Payee, shop.CategoryId));

        // A line without a payee or category is refused, and nothing is added.
        Assert.Throws<LedgerException.Invalid>(() => _f.AddStatement(_visa, [corner, shop]));
        Assert.Equal(-500L, _f.EndingBalance(_visa));

        Assert.Equal(2u, _f.AddStatement(_visa, [corner with { Payee = "corner market" }, shop with { Payee = "New Shop", CategoryId = _food }]));
        Assert.Equal(-500L - 1234 - 2000, _f.EndingBalance(_visa));
        Assert.Single(_f.Payees("corner"));

        // The same statement again: both lines were imported; a new one with the same bank name is known.
        var again = _f.PreviewStatement(_visa, csv);
        Assert.Empty(again.Lines);
        Assert.Equal(2u, again.DuplicatesSkipped);
        var dec = _f.PreviewStatement(_visa, Csv("dec.csv", "12/10/2026,NEW SHOP 77,5.00"));
        Assert.Equal((PayeeMatch.Known, "New Shop", (long?)_food), (dec.Lines[0].Matched, dec.Lines[0].Payee, dec.Lines[0].CategoryId));

        var shopId = _f.Payees("New Shop").Single().Id;
        var names = _f.PayeeBankNames(shopId);
        Assert.Single(names);
        _f.RemoveBankName(names[0]);
        Assert.Empty(_f.PayeeBankNames(shopId));
        Assert.NotEqual(PayeeMatch.Known, _f.PreviewStatement(_visa, Csv("dec2.csv", "12/10/2026,NEW SHOP 77,5.00")).Lines[0].Matched);
    }

    /// W6-14: a charge typed by hand is marked, the closer of two equal ones only. Left out, it isn't entered again, and the
    /// same statement later skips it.
    [Fact]
    public void StatementLineAlreadyInRegister()
    {
        Add(_visa, "2026-12-20", "Coffee Bar", _food, -525);
        var csv = Csv("dec.csv", "12/22/2026,COFFEE BAR 123 SMALLTOWN MI,5.25", "12/23/2026,CORNER CAFE 9,5.25");

        var lines = _f.PreviewStatement(_visa, csv).Lines;
        var coffee = lines.Single(l => l.BankName.StartsWith("COFFEE"));
        var cafe = lines.Single(l => l.BankName.StartsWith("CORNER"));
        Assert.Equal((true, false), (coffee.InRegister, cafe.InRegister));

        Assert.Equal(1u, _f.AddStatementExcept(_visa, [cafe with { Payee = "Corner Cafe", CategoryId = _food }], [coffee]));
        Assert.Equal(-1050L, _f.EndingBalance(_visa));
        var again = _f.PreviewStatement(_visa, csv);
        Assert.Equal((0, 2u), (again.Lines.Length, again.DuplicatesSkipped));
    }

    /// W6-20: a file that is mostly refunds comes with a mark to ask about; one refund among few lines doesn't.
    [Fact]
    public void StatementMostlyRefunds()
    {
        var refunds = _f.PreviewStatementAsking(_visa, Csv("refunds.csv", "12/01/2026,STORE A,-5.00", "12/02/2026,STORE B,-6.00", "12/03/2026,STORE C,-7.00"));
        Assert.True(refunds.MostlyRefunds);
        Assert.Equal([500L, 600L, 700L], refunds.Lines.Select(l => l.AmountCents));
        Assert.False(_f.PreviewStatementAsking(_visa, Csv("one.csv", "12/01/2026,STORE A,-5.00")).MostlyRefunds);
    }

    /// W6-34: Ctrl+Z in an empty new row undoes a deleted entry and no other change; it is told apart by its name.
    [Fact]
    public void UndoNamesADeletedEntry()
    {
        var id = Add(_chk, "2026-12-01", "Corner Market", _food, -500);
        Assert.NotEqual(LedgerKit.Entries.DeletedEntry, _f.UndoLabel());
        _f.DeleteTransaction(id, false);
        Assert.Equal(LedgerKit.Entries.DeletedEntry, _f.UndoLabel());
        _f.Undo();
        Assert.Single(_f.RegisterLines(_chk));
        Assert.NotEqual(LedgerKit.Entries.DeletedEntry, _f.UndoLabel());
    }

    /// W6-17: saving a row with the R taken off is refused until allowed, so the register asks once, at Save. A memo alone
    /// saves without a question.
    [Fact]
    public void TakingTheROffIsAskedAtSave()
    {
        var id = Add(_chk, "2026-12-01", "Corner Market", _food, -500);
        _f.SetCleared(id, Cleared.Reconciled);
        TxnInput Row(string memo, Cleared cleared) => new(_chk, "2026-12-01", "", "Corner Market", memo, cleared, [new SplitInput(_food, null, -500, "")]);

        _f.EditTransaction(id, Row("lunch", Cleared.Reconciled), false);
        Assert.Throws<LedgerException.Reconciled>(() => _f.EditTransaction(id, Row("lunch", Cleared.None), false));
        Assert.Equal(Cleared.Reconciled, _f.Transaction(id).Cleared);
        _f.EditTransaction(id, Row("lunch", Cleared.None), true);
        Assert.Equal(Cleared.None, _f.Transaction(id).Cleared);
    }

    /// Weekly bars: each entry falls in one week's bar, the bars are in order, and they add up to the period's totals.
    [Fact]
    public void WeeklyBars()
    {
        Add(_chk, "2026-11-02", "Employer", _pay, 100000);
        Add(_chk, "2026-11-04", "Corner Market", _food, -2500);
        Add(_chk, "2026-11-18", "Corner Market", _food, -1500);
        Add(_chk, "2026-12-02", "Corner Market", _food, -999); // after the period

        var weeks = _f.IncomeExpenseByWeek("2026-11-01", "2026-11-30", []);
        Assert.Equal(weeks.Select(w => w.Month).Order(), weeks.Select(w => w.Month));
        Assert.All(weeks, w => Assert.InRange(DateOnly.Parse(w.Month), new DateOnly(2026, 10, 26), new DateOnly(2026, 11, 30)));
        Assert.Equal(100000L, weeks.Sum(w => w.IncomeCents));
        Assert.Equal(4000L, Math.Abs(weeks.Sum(w => w.ExpenseCents)));
        // The two Corner Market entries are two weeks apart, so in different bars.
        Assert.Equal(2, weeks.Count(w => w.ExpenseCents != 0));
        Assert.Equal(_f.IncomeExpenseByMonth("2026-11-01", "2026-11-30", []).Single().IncomeCents, weeks.Sum(w => w.IncomeCents));
    }

    /// W6-36: Top spending payees' "X of Y". A payee with more refunded than spent is in neither, so X is never above Y.
    [Fact]
    public void PayeesTotalLeavesRefundsOut()
    {
        Add(_chk, "2026-11-02", "Store A", _food, -10000);
        Add(_chk, "2026-11-04", "Store B", _food, 5000);

        Assert.Equal([("Store A", 10000L)], _f.TopPayees("2026-11-01", "2026-11-30", [], 10).Select(p => (p.Payee, p.Cents)));
        Assert.Equal(10000L, _f.PayeesTotal("2026-11-01", "2026-11-30", []));
        Assert.Equal(5000L, _f.SpendingByCategory("2026-11-01", "2026-11-30", []).Sum(c => c.Cents));
    }

    /// Balance history: assets and liabilities at each date, as the registers show them.
    [Fact]
    public void BalanceHistory()
    {
        Add(_chk, "2026-10-01", "Employer", _pay, 100000);
        Add(_visa, "2026-10-15", "Corner Market", _food, -2500);
        Add(_chk, "2026-11-15", "Corner Market", _food, -1000);

        var points = _f.BalanceHistory(["2026-09-30", "2026-10-31", "2026-11-30"], []);
        Assert.Equal(["2026-09-30", "2026-10-31", "2026-11-30"], points.Select(p => p.Date));
        Assert.Equal((0L, 0L), (points[0].AssetsCents, points[0].LiabilitiesCents));
        Assert.Equal((100000L, -2500L), (points[1].AssetsCents, points[1].LiabilitiesCents));
        Assert.Equal((99000L, -2500L), (points[2].AssetsCents, points[2].LiabilitiesCents));
        // Only the accounts asked for.
        Assert.Equal(0L, _f.BalanceHistory(["2026-11-30"], [_visa]).Single().AssetsCents);
    }

    /// Record Payment after a card's reconcile: Done and the payment are one step, so one Undo takes back both (R3-6).
    [Fact]
    public void FinishThenPay()
    {
        Add(_chk, "2026-11-01", "Employer", _pay, 100000);
        Add(_visa, "2026-11-05", "Corner Market", _food, -5000);
        _f.StartReconcile(_visa, "2026-11-30", 0, -5000, null, null);
        _f.MarkAll(_visa);

        _f.FinishReconcileAndPay(_visa, false, _chk, _visa, 5000, "2026-12-01", "");
        Assert.Null(_f.ReconcileSession(_visa));
        Assert.Equal((0L, 95000L), (_f.EndingBalance(_visa), _f.EndingBalance(_chk)));
        Assert.Equal(Cleared.Reconciled, _f.RegisterLines(_visa).Single(l => l.AmountCents == -5000).Cleared);

        _f.Undo();
        Assert.NotNull(_f.ReconcileSession(_visa));
        Assert.Equal((-5000L, 100000L), (_f.EndingBalance(_visa), _f.EndingBalance(_chk)));
        Assert.NotEqual(Cleared.Reconciled, _f.RegisterLines(_visa).Single().Cleared);

        // A difference without an adjustment is refused, and nothing is paid.
        _f.ToggleCleared(_f.ReconcileItems(_visa).Single().Id);
        Assert.Throws<LedgerException.Invalid>(() => _f.FinishReconcileAndPay(_visa, false, _chk, _visa, 5000, "2026-12-01", ""));
        Assert.Equal(100000L, _f.EndingBalance(_chk));
    }
}

/// Import Statement's rules for one line (LedgerKit.Statement).
public class StatementRuleTests
{
    static ImportLine Line(PayeeMatch matched, string payee, bool inRegister = false) => new("2026-12-01", "CORNER MARKET 0042", "CORNER MARKET", -1234, payee, matched, null, 1, inRegister);
    static readonly string[] Payees = ["Corner Market", "Pizza Place"];

    [Fact]
    public void Status()
    {
        var suggested = Line(PayeeMatch.Suggested, "Corner Market");
        Assert.Equal(("Needs payee", true), LedgerKit.Statement.Status(suggested, true, " ", 7, Payees));
        Assert.Equal(("Needs category", true), LedgerKit.Statement.Status(suggested, true, "Corner Market", null, Payees));
        Assert.Equal(("Suggested", false), LedgerKit.Statement.Status(suggested, true, "Corner Market", 7, Payees));
        // Another existing payee, in other capitals: not new, and no longer the suggestion.
        Assert.Equal(("", false), LedgerKit.Statement.Status(suggested, true, "pizza place", 7, Payees));
        Assert.Equal(("New payee", false), LedgerKit.Statement.Status(suggested, true, "New Shop", 7, Payees));
        Assert.Equal(("", false), LedgerKit.Statement.Status(Line(PayeeMatch.Known, "Corner Market"), true, "Corner Market", 7, Payees));
        // Not ticked: nothing is needed, and only a line already in the register says why. Ticked, it is like any other.
        var typed = Line(PayeeMatch.New, "", inRegister: true);
        Assert.Equal(("Already in register", false), LedgerKit.Statement.Status(typed, false, "", null, Payees));
        Assert.Equal(("Needs payee", true), LedgerKit.Statement.Status(typed, true, "", null, Payees));
        Assert.Equal(("", false), LedgerKit.Statement.Status(suggested, false, "", null, Payees));
    }

    [Fact]
    public void ATransferOrAnUnknownNameIsNoCategory()
    {
        CategoryRow Row(long id, string name, string kind) => new(id, null, name, name, kind, "", false, 1);
        var names = new LedgerKit.Names([Row(7, "Food", "expense"), Row(8, "[Checking]", "transfer")]);
        Assert.Equal([null, null, null, null, 7L], new[] { "", "[Checking]", " [checking]", "Nope", " food " }.Select(t => LedgerKit.Statement.Category(names, t)));
    }

    [Fact]
    public void OrderAndAdd()
    {
        Assert.True(LedgerKit.Statement.Answered(Line(PayeeMatch.Known, "Corner Market"), "Food"));
        Assert.False(LedgerKit.Statement.Answered(Line(PayeeMatch.Known, "Corner Market"), " "));
        Assert.False(LedgerKit.Statement.Answered(Line(PayeeMatch.Suggested, "Corner Market"), "Food"));
        Assert.True(LedgerKit.Statement.Answered(Line(PayeeMatch.New, "", inRegister: true), "")); // starts unticked
        Assert.False(LedgerKit.Statement.CanAdd([]));
        Assert.False(LedgerKit.Statement.CanAdd([("Corner Market", 7), ("New Shop", null)]));
        Assert.True(LedgerKit.Statement.CanAdd([("Corner Market", 7), ("New Shop", 7)]));
        Assert.Equal(["Add", "Add 1 Entry", "Add 2 Entries"], new[] { 0, 1, 2 }.Select(LedgerKit.Statement.AddLabel));
    }
}
