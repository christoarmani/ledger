using LedgerKit;
using uniffi.ledger_core;

/// The rules the register's edit row, the split editor, the schedule editor and the name boxes follow (review step 50).
[Collection("Format.DateStyle")]
public class EntriesTests
{
    static readonly DateOnly Today = new(2026, 12, 4);

    // Food:Groceries 2 (under Food 1), Salary 3, and the account Savings (id 7) as a transfer.
    static readonly Names Names = new([
        new CategoryRow(1, null, "Food", "Food", "expense", "", false, 0),
        new CategoryRow(2, 1, "Groceries", "Food:Groceries", "expense", "", false, 1),
        new CategoryRow(3, null, "Salary", "Salary", "income", "", false, 0),
        new CategoryRow(7, null, "Savings", "[Savings]", "transfer", "", false, 0),
    ]);

    static Entries.Typed Row(string date = "12/1/2026", string payment = "", string deposit = "", string category = "") =>
        new(date, " 101 ", " Grocer ", payment, deposit, category, "memo", Cleared.None);

    static (TxnInput? Input, (string Text, Entries.Field Where)? Problem) Input(Entries.Typed t, SplitInput[]? kept = null, AccountKind kind = AccountKind.Checking)
    {
        var input = Entries.Input(5, t, kept, Names, AmountNames.Of(kind), Today, out var problem);
        return (input, problem);
    }

    /// A card's columns are Charge and Payment (W6-37).
    [Fact]
    public void ACardNamesItsAmounts()
    {
        Assert.Equal(new AmountNames("Charge", "Payment"), AmountNames.Of(AccountKind.Credit));
        Assert.Equal(new AmountNames("Payment", "Deposit"), AmountNames.Of(AccountKind.Savings));
        Assert.Equal(new AmountNames("Payment", "Deposit"), AmountNames.Of(null));
    }

    [Fact]
    public void ARegisterEntry()
    {
        var (input, problem) = Input(Row(payment: "12.50", category: "food:groceries"));
        Assert.Null(problem);
        Assert.Equal(new TxnInput(5, "2026-12-01", "101", "Grocer", "memo", Cleared.None, []), input! with { Splits = [] });
        Assert.Equal([new SplitInput(2, null, -1250, "")], input.Splits);
        // A deposit to a transfer account, and 0.00 typed on purpose.
        Assert.Equal([new SplitInput(null, 7, 2000, "")], Input(Row(deposit: "20", category: "[Savings]")).Input!.Splits);
        Assert.Equal([new SplitInput(null, null, 0, "")], Input(Row(payment: "0.00")).Input!.Splits);
    }

    [Fact]
    public void ARegisterEntrySaysWhatIsWrongAndWhere()
    {
        Assert.Equal(Entries.Field.Date, Input(Row(date: "13/45", payment: "1")).Problem!.Value.Where);
        Assert.Equal(Entries.Field.Payment, Input(Row(payment: "abc")).Problem!.Value.Where);
        Assert.Equal(Entries.Field.Deposit, Input(Row(deposit: "abc")).Problem!.Value.Where);
        Assert.Equal(("Enter a payment or deposit amount. Use 0.00 for an entry with no amount.", Entries.Field.Payment), Input(Row()).Problem);
        Assert.Equal(("Enter a charge or payment amount. Use 0.00 for an entry with no amount.", Entries.Field.Payment), Input(Row(), kind: AccountKind.Credit).Problem);
        Assert.Equal(("There's no category named Fuel.", Entries.Field.Category), Input(Row(payment: "1", category: " Fuel ")).Problem);
        Assert.Equal(("There's no account named [Visa].", Entries.Field.Category), Input(Row(payment: "1", category: "[Visa]")).Problem);
    }

    /// Saving offers to create a category nobody has, but not for a transfer, a split entry or a subcategory.
    [Fact]
    public void AnUnknownCategoryCanBeCreated()
    {
        Assert.Equal("Fuel", Entries.UnknownCategory(" Fuel ", null, Names));
        Assert.Null(Entries.UnknownCategory("[Visa]", null, Names));
        Assert.Null(Entries.UnknownCategory("--Split--", [new(1, null, -500, "a"), new(3, null, -700, "b")], Names));
        Assert.Null(Entries.UnknownCategory("Food:Fuel", null, Names));
        Assert.Null(Entries.UnknownCategory("salary", null, Names)); // there is one
        Assert.Null(Entries.UnknownCategory("", null, Names));
    }

    /// The memo typed on a one-line split, or a Quicken line's own memo: kept by any other change, replaced by a new Memo.
    [Fact]
    public void TheOneLinesMemoIsKept()
    {
        Assert.Equal([new SplitInput(2, null, -500, "lunch")], Input(Row(payment: "5", category: "Food:Groceries") with { LineMemo = "lunch" }).Input!.Splits);
        Assert.Equal("lunch", Entries.LineMemo("", "lunch", "", ""));            // typed in Split… on a new entry
        Assert.Equal("lunch", Entries.LineMemo("Trip", "lunch", "", ""));        // and a Memo on the row
        Assert.Equal("lunch", Entries.LineMemo("Trip", "lunch", "Trip", "lunch")); // an amount or a date was changed
        Assert.Equal("", Entries.LineMemo("New", "lunch", "Trip", "lunch"));     // only the row's Memo was changed
        Assert.Equal("dinner", Entries.LineMemo("New", "dinner", "Trip", "lunch")); // both were
        Assert.Equal("", Entries.LineMemo("Trip", "", "Trip", "lunch"));         // cleared in Split…
    }
    /// A split entry's lines come from the split editor; the row's own amount and category don't count.
    [Fact]
    public void ASplitEntryKeepsItsLines()
    {
        SplitInput[] kept = [new(1, null, -500, "a"), new(3, null, -700, "b")];
        Assert.Equal(kept, Input(Row(category: "--Split--"), kept).Input!.Splits);
    }

    [Fact]
    public void SplitMaths()
    {
        Assert.Equal(1250, Entries.Sum(["10", "", " 2.50 "]));
        Assert.Null(Entries.Sum(["10", "x"]));
        Assert.Equal(250, Entries.Remaining(1500, 1250));
        Assert.Equal(0, Entries.Remaining(null, 1250)); // no total typed: the total follows the lines
        Assert.Null(Entries.Remaining(1500, null));
    }

    [Fact]
    public void SplitLines()
    {
        var lines = Entries.SplitLines([("Food", "lunch", "5"), ("", "", ""), ("[Savings]", "", "")], -1, Names, out var problem);
        Assert.Null(problem);
        Assert.Equal([new SplitInput(1, null, -500, "lunch"), new SplitInput(null, 7, 0, "")], lines!);
        Assert.Null(Entries.SplitLines([("Nope", "", "5")], 1, Names, out problem));
        Assert.Equal("There's no category named Nope.", problem);
        Assert.Null(Entries.SplitLines([("", "", "")], 1, Names, out problem));
        Assert.Equal("Add at least one line.", problem);
    }

    [Fact]
    public void ScheduleSigns()
    {
        Assert.Equal(-500, Entries.Signed("bill", 500));
        Assert.Equal(-500, Entries.Signed("bill", -500));
        Assert.Equal(500, Entries.Signed("income", -500));
        Assert.Equal(-500, Entries.Signed("group", -500));
        Assert.Equal(500, Entries.Shown("bill", -500));
        Assert.Equal(-500, Entries.Shown("group", -500));
        Assert.Equal(-500, Entries.KindChanged("bill", "group", 500));
        Assert.Equal(500, Entries.KindChanged("income", "group", 500));
        Assert.Equal(500, Entries.KindChanged("group", "bill", -500));
        Assert.Null(Entries.KindChanged("bill", "income", 500));
        Assert.Null(Entries.KindChanged("group", "group", 500));
    }

    /// The 31st stays the 31st through a short month: an unchanged due date keeps the saved day.
    [Fact]
    public void ScheduleAnchorDay()
    {
        var saved = new ScheduleInput("Rent", "bill", Frequency.Monthly, 31, "2027-02-28", true, []);
        Assert.Equal(31u, Entries.AnchorDay(new DateOnly(2027, 2, 28), saved));
        Assert.Equal(15u, Entries.AnchorDay(new DateOnly(2027, 3, 15), saved));
        Assert.Equal(28u, Entries.AnchorDay(new DateOnly(2027, 2, 28), null));
    }

    [Fact]
    public void ASchedule()
    {
        Entries.ScheduleTyped Line(string amount, long? account = 5, string category = "Food") => new(account, " Grocer ", category, amount, null);
        ScheduleInput? Make(string name, string due, params Entries.ScheduleTyped[] lines) =>
            Entries.Schedule(name, "bill", Frequency.Monthly, due, true, lines, null, Names, Today, out _);

        var s = Make(" Food ", "1/15/2027", Line("-40"))!;
        Assert.Equal(("Food", 15u, "2027-01-15"), (s.Name, s.AnchorDay, s.NextDue));
        Assert.Equal(new ScheduleLine(5, "Grocer", "", "", []), s.Lines.Single() with { Splits = [] });
        Assert.Equal([new SplitInput(1, null, -4000, "")], s.Lines[0].Splits);

        string? Problem(string name, string due, params Entries.ScheduleTyped[] lines)
        {
            Entries.Schedule(name, "bill", Frequency.Monthly, due, true, lines, null, Names, Today, out var p);
            return p;
        }
        Assert.Equal("Enter a name.", Problem(" ", "1/15/2027", Line("1")));
        Assert.StartsWith("Enter the next due date as", Problem("Rent", "soon", Line("1")));
        Assert.Equal("Choose an account for each line.", Problem("Rent", "1/15/2027", Line("1", account: null)));
        Assert.Equal("Enter an amount for Grocer.", Problem("Rent", "1/15/2027", Line("0")));
        Assert.Equal("There's no category named Fuel.", Problem("Rent", "1/15/2027", Line("1", category: "Fuel")));
        Assert.Equal("Add at least one line.", Problem("Rent", "1/15/2027", new Entries.ScheduleTyped(5, "", "", "", null)));
    }

    /// A saved line with several splits keeps them, with its check number and memos.
    [Fact]
    public void AScheduleKeepsASplitLine()
    {
        var was = new ScheduleLine(5, "Grocer", "100", "note", [new(1, null, -100, "x"), new(3, null, -200, "y")]);
        var s = Entries.Schedule("Rent", "group", Frequency.Monthly, "1/15/2027", true, [new(5, "Grocer", "", "-3.00", was)], null, Names, Today, out _)!;
        Assert.Equal(("100", "note"), (s.Lines[0].ChkNo, s.Lines[0].Memo));
        Assert.Equal(was.Splits, s.Lines[0].Splits);
    }

    /// Typing "sh" fills in "Shell Oil"; typing on with other capitals brings the user's own back when the name no longer fits.
    [Fact]
    public void TypeaheadSteps()
    {
        List<string>? Suggest(string q) => Names.Matching(["Shell Oil", "Safeway"], q);
        Assert.Equal(("sh", "Shell Oil"), Entries.Step("sh", "s", null, atEnd: true, deleting: false, Suggest));
        Assert.Equal(("sh", null), Entries.Step("sh", "s", null, atEnd: false, deleting: false, Suggest));
        Assert.Equal(("sh", null), Entries.Step("sh", "shx", null, atEnd: true, deleting: true, Suggest));
        // "sh" was filled in as "Shell Oil"; typing "x" over the selected part gives "Shx", which is "shx" as typed.
        Assert.Equal(("shx", null), Entries.Step("Shx", "sh", "Shell Oil", atEnd: true, deleting: false, Suggest));
    }
}
