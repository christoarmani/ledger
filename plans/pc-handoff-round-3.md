# PC handoff, round 3 (2026-12-05)

The Windows halves of the Mac changes from 2026-12-05 (Mac commits `c3e0dfe` and the one after it). Check each on the PC,
and build the ones Windows doesn't have yet. Line numbers are from `main` on 2026-12-05 and may have moved. One commit per step.

## 0. First: the core changed

```
git pull
dotnet build windows/Ledger.slnx     # gen-bindings.ps1 rebuilds the core and regenerates the bindings
dotnet test windows/Ledger.Tests
```

No exported signatures changed. Two behaviours did, and Windows gets them without code changes. Check them only:

| # | What changed in the core | Check on the PC |
|---|---|---|
| W3-1 | **Back Up Now counts as the last backup.** `BackupTo` now records the date and time, as the daily backup does. | Settings > Back Up Now: the sidebar and Settings show today's date and the time you clicked. |
| W3-2 | **Reconcile leaves out entries after the statement.** `ReconcileItems` skips entries dated after the statement date unless they are already ticked. | Reconcile with a statement date before some entries: they aren't listed. Tick one first (Clr), then Reconcile: it is listed and can be unticked. |

## 1. Steps (Windows app)

| # | Where | Change | Check on the PC |
|---|---|---|---|
| W3-3 | `windows/Ledger/AccountView.xaml.cs:358` (`PayeeDone`) | After a remembered payee fills an amount, put the cursor in the box it filled (Payment or Deposit, not always Payment), with all its text selected, so typing replaces it, as the date box does. | Type a remembered payee, Tab: the filled amount is selected. Type 12: it becomes 12. A deposit payee lands in Deposit. |
| W3-4 | `windows/Ledger/SplitEditor.cs:155` (`TransferMoneyDialog`) | From becomes a list of the open accounts too, starting at the account on screen, so money can come in. Transfer is off while From and To are the same. A new From picks To as the account last used from there (`transfer.to.<from id>`). | In Checking, set From to Savings: To becomes Checking. Transfer 25.00: Checking goes up, Savings down. |
| W3-5 | `windows/Ledger/ReconcileStart.cs:27-28`, `ReconcileView.xaml.cs:79` | On a credit card, balances are what is owed, without a minus: show prior and ending as their negatives, and negate what is typed (also in Update Balance). The window's Cleared Balance, Statement Ending Balance and Difference too. | Reconcile a card owing 143.47: type 143.47 (no minus); Mark All brings the Difference to 0.00. |
| W3-6 | `windows/Ledger/ReconcileView.xaml(.cs)` | Under each column: "3 of 12 cleared" on the left and the ticked total on the right, lined up under Amount, updated as boxes are ticked. | Tick two payments: the line says "2 of N cleared" and their sum. |
| W3-7 | `windows/Ledger/ReconcileView.xaml.cs:150` (finish) | After Done on a credit card whose statement shows money owed, ask "Pay <card>": the Transfer Money dialog with To = the card, Amount = the statement balance, Date = today, From = the account last used to pay it (`transfer.payFrom.<card id>`), else the first checking or cash account. Main button "Record Payment" finishes the reconcile, then adds the transfer; Cancel leaves the reconcile unfinished (as Finish Later), the entries cleared, not reconciled (Chris, 2026-12-06). Don't finish the reconcile before the dialog. | Finish a card reconcile owing 143.47: the dialog shows Checking, the card, 143.47, today. Record Payment adds the transfer; next time From starts on the account used. |
| W3-8 | `windows/Ledger/ReconcileStart.cs` (Interest and Service charge rows) | Each optional row: Amount first, on the label's line at the right under the balances, so Tab from Ending balance lands on it; Category and Date (only as wide as a date) on a line under it. Ending balance shows an "Amount" placeholder (Chris, 2026-12-05). | Reconcile: Tab from Ending balance goes to Interest's Amount; Category and Date sit under it. |
| W3-9 | `windows/Ledger/EditRow.xaml.cs` | An entry has one amount, so typing in Payment empties Deposit and typing in Deposit empties Payment, in the register's edit row (the schedule editor has one Amount box already). Splits and 0.00 entries are unchanged. Before, both boxes could be filled and the difference was saved. | Type 50 in Payment, then 20 in Deposit: Payment empties; Save gives a 20.00 deposit. |
| W3-10 | core (`transfer_money`), check only | Transfer Money and Pay <card> now save the account paid as payee ("Capital One" over [Capital One]), not "Transfer Money". | In Checking, pay the card: the row shows the card's name as payee. |
| W3-11 | `windows/Ledger/MainWindow.xaml(.cs)` (account list) | Tab and Shift-Tab move down and up the account list, as the arrow keys do. | Select Dashboard, Tab twice: the second account opens; Shift-Tab goes back one. |
| W3-12 | `windows/Ledger/ReconcileView.xaml(.cs)` | Tab and Shift-Tab go from one list to the other, selecting its first entry if none is selected, so Space can tick it. | Click a payment, Tab: Deposits has the focus with its first entry selected; Space ticks it. |
| W3-13 | `windows/Ledger/SplitEditor.cs` (`TransferMoneyDialog`) | Date starts as a new register entry's (last new entry or transfer saved, else today) and takes + / − / T; a transfer sets that date for the next new entry too. From and To start as the last transfer's until the app quits. | Make a transfer dated last month, open Transfer Money again: same From, To and date. T gives today. |
| W3-14 | `windows/Ledger/Typeahead.cs` | Check: clicking the name already in the box (typed "Tech", click "Tech") closes the list. On the Mac it stayed open. | Type a full category name, click it in the list: the list closes. |
| W3-15 | any text box, check only | Mac Home and End only scrolled; now they move the cursor to the start and end of the box, Shift selecting. Windows text boxes do this already. | In the Date box press End, then Home, type 9: it lands before the date. |
| W3-16 | `windows/Ledger/DashboardView.cs` (card grid margin) | The space above the first card equals the space at its left, as in Lumenor (Mac: 20 pt both, was 4 pt on top) (Chris, 2026-12-06). | Dashboard: the gap under the title bar matches the gap beside the sidebar. |
| W3-17 | `windows/Ledger/ScheduleEditor` save (find it next to the missed-entries question) | After saving a schedule whose line's payee changed and the old name is still a payee: ask "Rename “Old” to “New” everywhere?" ("Merge “Old” into “New” everywhere?" when New is another payee, in any capitals, taking its name). Rename/Merge Everywhere calls `MergePayee(old id, new name)`; Only This Schedule closes. Lines matched by position; skip when the line count changed. Several renames: "Rename N payees everywhere?". | Make a schedule with payee Landlord Co, save; edit it to Landlord Company, save: the question appears; Rename Everywhere: Payees shows Landlord Company with the old entries. |
| W3-18 | core `IncomeExpenseByWeek` (new), `windows/Ledger/DashboardView.cs` (Income & Expense card) | Weekly bars for periods under 3 months, monthly otherwise. Last N Days: from = today − 7×ceil(N/7) + 1 (whole weeks back from today); Last 6/12 Months: from the 1st of the month N months back to the last day of last month. Other periods use their own range; weekly when it is under 92 days. Week bars labeled "Oct 11" (first day), every other label past 7 bars. Net and the totals add up the bars. Mac: `Period.barRange` in Dashboard.swift (Chris, 2026-12-06). | Last 60 Days: 9 weekly bars ending today, none empty; Last 12 Months: Dec to Nov, no partial month. |
| W3-19 | `windows/Ledger/DashboardView.cs` (Income & Expense card, value axis) | The money axis fits the bars: steps of 1, 2 or 5 × 10ⁿ starting at $0, about 4 of them. A negative bar smaller than half a step gets just its own room below $0 (bottom = 1.2 × its value) and no label under $0; a bigger one gets whole steps. Mac: `moneyScale` in Dashboard.swift (Chris, 2026-12-06). | A week with −150.00 income among 3,500.00 weeks: no "−$5K" label, the axis runs $0 to $8K and the small bar shows just under $0. |
| W3-20 | `windows/Ledger/DashboardView.cs` (Income & Expense card) | Pointing at a bar shows a small box above it: "Week of Nov 10" (weekly) or "May 2026" (monthly), then "Income $3,500.00" and "Expense −$20.00", signed as in the footer, with a faint line down the bar. It goes when the pointer leaves. Mac: `HoverAmounts` + `chartXSelection` in Dashboard.swift (Chris, 2026-12-07). | Point at a −150.00 week: the box reads Income −$150.00. |

Spec: `docs/SPEC.md` (Keyboard, Transfer Money dialog, Reconcile) has the rules, dated 2026-12-05.
