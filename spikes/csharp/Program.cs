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
