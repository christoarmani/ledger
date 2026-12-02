using System.Diagnostics;
using uniffi.ledger_core;

Console.WriteLine($"core_version: {LedgerCoreMethods.CoreVersion()}");
var s = new Spike();
Console.WriteLine($"balance cents: {s.Balance().cents}");
try { s.Fail(42); Console.WriteLine("ERROR NOT THROWN"); }
catch (SpikeException.NotFound e) { Console.WriteLine($"caught NotFound id: {e.id}"); }
Console.WriteLine($"memo set: {s.Row(true).memo ?? "nil"} | memo empty: {s.Row(false).memo ?? "nil"}");
var sw = Stopwatch.StartNew();
var rows = s.Rows(50_000);
Console.WriteLine($"rows: {rows.Count} last payee: {rows[^1].payee} in {sw.Elapsed.TotalMilliseconds:F1} ms");

// ---- Step 10 scenario: same steps as spikes/swift/Sources/Spike/main.swift; output must match. ----
var dir = Path.Combine(Path.GetTempPath(), $"ledger-spike-{Environment.ProcessId}");
Directory.CreateDirectory(dir);
try
{
    var f = LedgerFile.Create(Path.Combine(dir, "Spike.ldg"));
    var chk = f.CreateAccount("Checking", AccountKind.Checking);
    var sav = f.CreateAccount("Savings", AccountKind.Savings);
    f.AddTransaction(new TxnInput(chk, "2026-01-01", "", "Opening", "", Cleared.None,
        new List<SplitInput> { new SplitInput(null, null, 100_000, "") }));
    f.TransferMoney(chk, sav, 25_000, "2026-01-02", "spike");
    f.StartReconcile(chk, "2026-01-31", null, 75_000, null, null);
    f.MarkAll(chk);
    Console.WriteLine($"reconcile difference: {f.ReconcileStatus(chk).differenceCents}");
    f.FinishReconcile(chk, false);
    f.CreateSchedule(new ScheduleInput("Rent", "bill", Frequency.Monthly, 1, "2026-02-01", true,
        new List<ScheduleLine> { new ScheduleLine(chk, "Landlord", "", "", new List<SplitInput> { new SplitInput(null, null, -50_000, "") }) }));
    Console.WriteLine($"schedule entries: {f.RunDueSchedules("2026-02-15")}");
    var backup = Path.Combine(dir, "backup.ldg");
    f.BackupTo(backup);
    f.TransferMoney(chk, sav, 1, "2026-02-16", "after backup");
    f.Restore(backup);
    try { LedgerFile.Open(f.Path()); Console.WriteLine("ERROR second open allowed"); }
    catch (LedgerException.AlreadyOpen) { Console.WriteLine("second open: AlreadyOpen"); }
    foreach (var a in f.Accounts()) Console.WriteLine($"balance {a.name}: {f.EndingBalance(a.id)}");
    Console.WriteLine($"unmatched transfers: {f.CheckConsistency().unmatchedTransfers}");
    f.Dispose();
}
finally { Directory.Delete(dir, true); }
