#:project ../LedgerKit/LedgerKit.csproj
// Makes an invented .ldg for trying the app and timing the register (never real data).
// Run: dotnet run windows\tools\make-demo.cs -- <out.ldg> [rows]
using System.Diagnostics;
using LedgerKit;
using uniffi.ledger_core;

var path = args.Length > 0 ? args[0] : "Demo.ldg";
var rows = args.Length > 1 ? int.Parse(args[1]) : 50_000;
using var f = LedgerFile.Create(path);
var chk = f.CreateAccount("Checking", AccountKind.Checking);
var sav = f.CreateAccount("Savings", AccountKind.Savings);
f.CreateAccount("Wallet", AccountKind.Cash);
f.CreateAccount("Visa", AccountKind.Credit);
var food = f.CreateCategory(null, "Food", false, "");
var groceries = f.CreateCategory(food, "Groceries", false, "");
var utilities = f.CreateCategory(null, "Utilities", false, "House bills");
var water = f.CreateCategory(utilities, "Water", false, "");
var income = f.CreateCategory(null, "Income", true, "");
var salary = f.CreateCategory(income, "Salary", true, "");

string[] payees = ["Corner Market", "City Water", "Hardware Barn", "Book Nook", "Gas & Go", "Pizza Place"];
var start = DateOnly.FromDateTime(DateTime.Today).AddDays(-rows / 6);
var sw = Stopwatch.StartNew();
var check = 1000;
for (var i = 0; i < rows; i++)
{
    var date = Format.Iso(start.AddDays(i / 6));
    SplitInput Line(long? cat, long cents) => new(cat, null, cents, "");
    if (i % 60 == 0) f.AddTransaction(new TxnInput(chk, date, "DEP", "Paycheck", "", Cleared.Reconciled, [Line(salary, 185_000)]));
    else if (i % 97 == 0) f.TransferMoney(chk, sav, 50_000, date, "Monthly");
    else if (i % 53 == 0) f.AddTransaction(new TxnInput(chk, date, (check++).ToString(), "Corner Market", "", Cleared.Cleared,
        [Line(groceries, -9_840), new SplitInput(null, null, -2_500, "Cash back")]));
    else
    {
        var p = payees[i % payees.Length];
        var cat = p == "City Water" ? water : groceries;
        f.AddTransaction(new TxnInput(chk, date, i % 3 == 0 ? (check++).ToString() : "", p, i % 7 == 0 ? "note" : "",
            i < rows - 40 ? Cleared.Reconciled : Cleared.None, [Line(cat, -(1_000 + i % 9_000))]));
    }
}
Console.WriteLine($"made {rows} entries in {sw.Elapsed.TotalSeconds:F1} s");
for (var n = 0; n < 3; n++)
{
    sw.Restart();
    var reg = f.Register(chk);
    Console.WriteLine($"register: {reg.Length} rows in {sw.Elapsed.TotalMilliseconds:F0} ms");
}
