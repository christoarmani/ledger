# Windows catch-up: everything since Ledger for Windows 0.5.6

Written 2026-12-24, with the Mac release `mac-v0.5.6`. Windows is at `win-v0.5.6` (commit `fb1b054`). Since then the Mac
and the shared core got 76 commits and the Windows app got none that were built: nothing below was compiled or run on a PC.
This page is the one list of what Windows still has to receive. The details and line numbers stay in the files it points to.

The file format did not change. A ledger saved by Mac 0.5.6 opens in Windows 0.5.6 and the other way round.

## Order of work

| # | What | Where the steps are | Size |
|---|---|---|---|
| 1 | Pull, rebuild the core and the bindings, run all tests | below, "First" | one sitting |
| 2 | The first two reports (Itemized Categories, Account Balances): Windows code is written, never built | `docs/REPORTS.md`, "Windows: to check on the PC" (9 steps); round 7 steps W7-1, W7-2 | fix what the compiler says, then check |
| 3 | The release review: fixes and Chris's decisions | `plans/pc-handoff-round-6.md`, W6-1 to W6-43 | the largest part |
| 4 | The four new reports (Transactions, Summary, Comparison, Net Worth) | `plans/pc-handoff-round-7.md`, W7-3 to W7-14 and its 12-step check | new pages, no new design |
| 5 | Version and release | below, "Release" | after 1 to 4 pass |

Do them in this order: 2 before 4 (the new pages sit in the window that 2 builds), and 1 before all.

## First

```
git pull
dotnet build windows/Ledger.slnx     # gen-bindings.ps1 rebuilds the core and regenerates the bindings
dotnet test windows/Ledger.Tests
cargo test --workspace --locked      # 161 tests on the Mac
```

New in the bindings since 0.5.6 (the app compiles without using them, except where a step says so):

- Reports: `CategoryReport`, `AllDates`, `TransactionsReport`, `SummaryReport`, `ComparisonReport`, `NetWorthReport`
  and their types (round 7 lists them).
- `PayeesTotal` (W6-36) and the error `EntryDeleted` ("This entry was deleted.", W6-33).
- The rest of round 6's core changes arrive through calls the app already makes.

## What changed, in plain words

### Comes with the core: check only (no Windows code)

Round 6 marks these "Windows gets these from the shared core". They need the rebuild and a look on the PC.
This is a summary by subject: round 6 says for each step whether it needs code or only a check, and it wins where they differ.

- **Files are safer.** An empty file or another app's database is refused, not turned into a ledger. Saving stops when a
  sync service replaced the open file. A damaged or read-only file and a full disk get plain messages.
- **Backups.** A replaced or empty ledger can't overwrite a good backup. A folder holding another ledger's backups is
  refused. "Home" and "home" don't share a folder. A read-only ledger is still backed up.
- **Quicken import.** UTF-8 files keep their letters. An account without its type line is not left out. Entries dated long
  ago are pointed out. Lines that couldn't be read are listed.
- **Import Statement.** A file that is mostly credits isn't taken for Amex. A line already typed is left out. "PAYMENT
  THANK YOU" without the dash is a card payment too. A run of equal charges is handled.
- **Register and Reconcile.** Delete and Void are refused from one side of a split transfer. A name taken in other
  capitals is refused. Unmark All with nothing to untick adds no Undo step. Amounts over 10 trillion dollars are refused.
- **Dashboard.** A credit card with a balance in your favor counts under Assets. The payee total leaves refunds out.
- **Scheduled.** Catching up more than a year asks first.

### Needs Windows code (round 6, sections 1, 3 and 4)

- Messages and questions that the Mac now shows: the import questions, why Add is dimmed in Import Statement, the
  three approved texts of 2026-12-24.
- Keyboard: the register, Reconcile and Manage in reach (Ctrl+F in Manage, Space in Reconcile skipping a deleted entry).
- Credit cards: "Charge" and "Payment" as column names, "Charges" and "Payments" in Reconcile, the no-amount message.
- "Unmark All" spelling. Ctrl+Z after Delete. Income & Expense's first month. A new file's suggested name.
- Chris's decisions of 2026-12-22 (a line already typed, the backup folder question, a long catch-up): W6-14 to W6-16.

### Reports (round 7)

- Six reports in one window: Categories, Balances, Transactions, Summary, Comparison, Net Worth.
- Dates menu with Quicken's presets, All Dates and Custom.
- Print: title, dates line and headings on every page, "Page X of Y", Landscape for wide tables, columns that don't fit
  continue on the next page with the names repeated. The Mac's print panel offers Paper Size and Orientation on all six.
- Export as CSV on all six.
- Past 241 columns the core sends the columns with no rows: show "Too many columns" before "no entries" (W7-7).
- Charts (Summary's bars, Net Worth's line) are on screen only.

### Mac only: skip on Windows

- The print panel's upright preview (a macOS panel quirk).
- `fullfsync` on save, the NAS wake-up off the main thread, the Mac build warnings, `mac/check.sh`.
- `CLAUDE.md` (rules for testing without touching real ledger files) applies on the PC too: test on a copy, never on dad's file.

## Decided, don't build

Chris asked dad on 2026-12-24: category and payee filters on reports, click a number to see its entries, saved reports,
a reconciliation report and a tax-year report are all rare or not needed. The TXFR payees report is still unanswered.

## Release

When 1 to 4 pass on the PC: next Windows version is 0.5.7 (check `git tag -l 'win-v*'` first), tag `win-v0.5.7` on main.
Until then dad's 0.5.6 keeps working with files the Mac saves.
