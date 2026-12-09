# PC handoff, round 4 (2026-12-08)

The Windows steps from the round 3 review (`R3-W1` to `R3-W12`), found by reading the Windows code on the Mac, so none of them
has been run on a PC yet. Check each on the PC first, then build it. Line numbers are from `main` on 2026-12-08 and may have
moved. One commit per step, naming its step id.

## 0. First: the core changed

```
git pull
dotnet build windows/Ledger.slnx     # gen-bindings.ps1 rebuilds the core and regenerates the bindings
dotnet test windows/Ledger.Tests
```

Two calls are new (`FinishReconcileAndPay`, and the plain function `WriteCsv`; R3-W9 uses them) and `TidyBankName` is no longer
exported (Windows never called it). These behaviours changed, and Windows gets them without code changes. Check them only:

| # | What changed in the core | Check on the PC |
|---|---|---|
| R3-1 | A statement in any layout other than Amex (`Date`, `Amount`) or Capital One (`Transaction Date`, `Debit`, `Credit`) is refused with the "isn't one of those" message. | Import a CSV whose header is `Transaction Date,Post Date,Description,Category,Type,Amount`: refused, nothing added. |
| R3-2 | A quote left open, a blank Amex amount, or a Capital One line with both Debit and Credit blank is "Line N couldn't be read". | Import an Amex file with one amount blank: the message names that line. |
| R3-3 | A two-digit year (`10/15/26`) is refused, as typed dates are. | Same, with one date `10/15/26`. |
| R3-4 | A line of only commas is skipped like a blank line. | Add a line `,,` to a good file: it imports. |
| R3-20 | Net Worth's history is one pass: on the Mac's 60,000-entry test file it went from about 100 ms to 11 ms per load. | Dashboard on a big file: Net Worth shows the same figures as before. |

## 1. Round 3 items to confirm

These have no commit naming them, so the round 3 hand-off plans stay unmarked until each is confirmed here. Write "confirmed" or
what was wrong beside each, in the commit that confirms them.

| # | Check on the PC | On the PC (2026-12-09) |
|---|---|---|
| W3-1 | Settings > Back Up Now: the sidebar and Settings show today's date and the time you clicked. | Not as described. The time is recorded (Settings reads “Last automatic backup 12/9/2026 at 6:40 AM”), but only after leaving Settings and coming back: Back Up Now doesn't read the page again, so it still said “No automatic backup yet”. The sidebar shows only problems, so it never shows a date. The label says “automatic” for a Back Up Now copy. |
| W3-10 | In Checking, pay the card with Transfer Money: the row shows the card's name as payee, not "Transfer Money". | Confirmed: the row's payee is Visa, its category [Visa]. |
| W3-14 | Type a full category name, click it in the list: the list closes. | Confirmed. |
| W3-15 | In the Date box press End, then Home, type 9: it lands before the date. | Confirmed: “9” lands before “12/9/2026”. |
| W3-19 | A week with −150.00 income among 3,500.00 weeks: no "−$5K" label, the axis runs $0 to $8K and the small bar shows just under $0. | Confirmed: no “−$5K” label, the −150.00 bar shows just under $0. The axis runs $0 to $4K, not $8K: with 3,500.00 weeks the rule (steps of 1, 2 or 5 × 10ⁿ, about 4 of them) gives $1K steps. |
| W3-20 | Point at a −150.00 week on Income & Expense: the box reads Income −$150.00 and goes when the pointer leaves. | Confirmed: “Week of Nov 12, Income −$150.00, Expense −$20.00”; it goes when the pointer leaves. |

## 2. Steps (Windows app)

| # | Where | Change | Check on the PC |
|---|---|---|---|
| R3-W1 | `windows/Ledger/ReconcileView.xaml.cs:63-75`, `MainWindow.xaml.cs:96,468,696-700` | Reconcile's two lists keep their scroll place and selection when something changes outside the window. Today they jump to the top each time, for example after adding a missing entry in the register. | Scroll Payments halfway, select an entry, add an entry in the register behind: the list stays where it was with the same entry selected. |
| R3-W2 | `windows/Ledger/StatementWindow.cs:125-128`, `MainWindow.xaml.cs:379-406,460-506` | Import Statement reads payee and category names again when the file changes elsewhere, keeping the rows already filled in, and closes on Restore (the Mac does this since R3-12). | With the window open, make a category in Manage, type it on a line, Add: accepted. Restore a backup: the window closes. |
| R3-W3 | `windows/Ledger/AccountView.xaml.cs:535-540` | Starting a reconcile with interest, a service charge or an opening adjustment refreshes the register behind it. One line. | Start a reconcile with interest 1.00: the interest entry shows in the register at once. |
| R3-W4 | `windows/Ledger/StatementWindow.cs:195-211`, `CategoryArrow.cs:40` | A category picked with the box's arrow counts as chosen by hand, so correcting the payee afterwards doesn't blank it. | Pick a category with the arrow, then change the payee: the category stays. |
| R3-W5 | `windows/Ledger/MainWindow.xaml.cs:102,929-936,1089-1095` | Closing the main window, Exit and Restart Now wait while a dialog is open in another window, and `_file` is set to null after the file is closed. | Open Reconcile's adjustment question, then close the main window: Ledger stays open until the question is answered. |
| R3-W6 | `windows/Ledger/ReconcileView.xaml.cs:215-227` | Done on a card does nothing while a dialog is open in another window. Today the Reconcile window just closes. | Open a dialog in the main window, press Done in a card's Reconcile: nothing happens; close the dialog, Done works. |
| R3-W7 | `windows/Ledger/SplitEditor.cs:159,185-189`, `AccountView.xaml.cs:46` | Transfer Money's remembered From, To and date are cleared on opening another file (the Mac does this since R3-15). | Transfer from Savings, open another file, Transfer Money: From is that file's account on screen, the date today. |
| R3-W8 | `windows/Ledger/MainWindow.xaml.cs:696-700,767-781`, `DashboardView.cs:96-99` | **Measure first.** Every tick in Reconcile reads the whole page behind it again (the full register or all six cards). Time a tick on a 50,000-entry file (`windows/tools/make-demo.cs`). Only if it is slow, read the main window again when it is next activated instead. Report the numbers. | The timing before and after, with Reconcile ticking while the Dashboard and then a register shows. |
| R3-W9 | `windows/Ledger/StatementWindow.cs:272`, `ReconcileView.xaml.cs:217-226`, `LedgerKit/Dashboard.cs:197` | The Windows halves of R3-5, R3-6 and R3-7: drop the window's own "existing payee in other capitals" lookup (the core does it now); Record Payment calls `FinishReconcileAndPay` (Done and the payment as one undo step); a Dashboard card's Export as CSV calls `WriteCsv` (the core's quoting, byte-order mark and formula guard). | Record Payment, then Undo once: the payment goes and the reconcile is open again. Name a payee `=1+1`, export Top Payees, open it in Excel: it shows as text. |
| R3-W10 | `windows/Ledger/DashboardView.cs:141,197-224` | Dashboard cards draw again when Windows switches between light and dark. | Switch Windows to dark with the Dashboard open: every card's colours follow. |
| R3-W11 | several | Small one-liners: the drag deferral in a try/finally; a card's Export refuses the open file as its destination; the Reconcile window's heading follows an account rename; a second CSV dropped while one is importing says why it was ignored; Text Size reaches the Import Statement window. | Each: rename an account with its Reconcile open (heading follows); drop a second CSV (message); change Text Size (Import Statement follows). |
| R3-W13 | `windows/Ledger/StatementWindow.cs:103-104` (Cancel) | Once a payee or category was changed, Cancel asks "Discard this import?" with **Discard Import** (closes) and **Keep Importing** (the default; nothing changes), and the text "The payees and categories you filled in are lost. Nothing has been added to <card>." Unchanged, it closes at once. Once changed, the window's own close button doesn't close it either (Mac greys it out; on Windows cancel `AppWindow.Closing` while changed and ask the same question, as WinUI can't grey it). Also check Esc: it must not close the window (the code has no Esc handling, so it shouldn't). Mac: `StatementImportWindow` (Chris, 2026-12-08). | Open a statement, Esc: still open. Cancel: closes. Open it again, type a payee, Cancel: the question; Keep Importing keeps the payee. |
| R3-W12 | `windows/Ledger.Tests`, `windows/LedgerKit`, the three extra window classes | Tests for the new core calls (statement preview and add, bank names, weekly bars, balance history, finish then pay), with the statement row rules moved into LedgerKit so they can be tested. Tidy-ups: one base class for the three extra windows, two unused members, five duplicate helpers (about 60–70 lines less). | `dotnet test windows/Ledger.Tests` passes with the new tests; the three windows open and close as before. |

Spec: `docs/SPEC.md` (Import Statement, Dashboard, Reconcile) and `docs/API.md` (Dashboard, Statement import) have the rules,
updated 2026-12-08.
