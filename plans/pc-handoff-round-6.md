# PC handoff, round 6 (2026-12-22)

The Windows side of the release review (branch `claude/release-review-1222`). Nothing in `windows/` was changed or built on the
Mac: everything below comes from reading the code. Line numbers are from commit `fb1b054`. One commit per step.

## 0. First: the core changed

```
git pull
dotnet build windows/Ledger.slnx     # gen-bindings.ps1 rebuilds the core and regenerates the bindings
dotnet test windows/Ledger.Tests
cargo test --workspace --locked      # the core's own tests, on Windows
```

No exported signatures changed and the file format is the same. Windows gets these without code changes. Check them only:

| # | What changed in the core | Check on the PC |
|---|---|---|
| W6-1 | **An empty file, or another app's database, is refused** ("not a Ledger file"). Before, a 0-byte `.ldg` opened as a new, empty ledger. | Make an empty `Test.ldg` in Explorer, File > Open: a message, and the file stays 0 bytes. |
| W6-2 | **Amounts over 10 trillion dollars are refused**, typed or saved. Before, one such typo made every balance fail. | Type 99,999,999,999,999 as a payment and save: refused. The balances still show. |
| W6-3 | **Import Statement opens much faster on a big file** (500 lines on 60,000 entries: 1.4 s before, 0.06 s now, on the Mac). | Import a long statement: the same payees and categories are filled in as before. |
| W6-4 | **Un-Mark All is faster** (10,000 ticks: 0.65 s before, 0.08 s now, on the Mac). | Reconcile, Mark All, Un-Mark All, Cancel: every entry is as it was. |
| W6-5 | **`ExportCsv` refuses the open file's own path**, as `BackupTo` does. Windows already asks for another name (`MainWindow.xaml.cs`, `Export_Click`); keep that. | Nothing to see. |
| W6-6 | **`EditPayee` keeps the split mark** when it is given no category or transfer. | Edit a split payee's amount: Payees still says --Split--. |
| W6-7 | **Saving stops when another program replaced the open file.** Windows should refuse the replacing itself, so this should never show there. | With `Test.ldg` open, try to copy another file over it in Explorer: Windows refuses. |
| W6-10 | **Quicken files saved as UTF-8 come in with the right letters.** | Import a small QIF with "Café" saved as UTF-8, then as ANSI: both say Café. |
| W6-11 | **An account without a name no longer adds its entries to the account before it.** They go to "Unnamed Account". | Nothing to see with a normal export. |
| W6-12 | **Plain messages** for a damaged file, a read-only file and a full disk. | Set `Test.ldg` to read-only, open it, add an entry: "The file can’t be changed: it or its folder is read-only." |

## 1. Steps (Windows app)

| # | Where | Change | Check on the PC |
|---|---|---|---|
| W6-8 | `windows/Ledger/PayeesView.xaml.cs:168` | The comment "The core drops the split mark on any edit" is no longer true. Reword it, or drop the check with it: saving an unchanged payee is now harmless. | Edit a split payee, Save without a change: still --Split--. |
| W6-9 | `windows/Ledger/ReconcileView.xaml.cs:147` | Check first: Space with many entries selected should refresh the window once, not once per entry, as the Mac now does. | Select 200 entries, Space: no visible stepping. |
| W6-13 | The import's check window | Show the report's `Warnings`, as the Mac now does ("3 lines in the file to check"): an amount that can't be read comes in as 0.00. | A QIF with `T12x.50`: the window says so. |

Not steps yet: anything in the plan page marked **PC** under "Needs your call".
