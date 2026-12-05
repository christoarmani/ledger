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
| W3-2 | **Reconcile leaves out future entries.** `ReconcileItems` skips entries dated after today unless they are already ticked. | Add an entry dated next month, then Reconcile: it isn't listed. Tick it first (Clr), then Reconcile: it is listed and can be unticked. |

## 1. Steps (Windows app)

| # | Where | Change | Check on the PC |
|---|---|---|---|
| W3-3 | `windows/Ledger/AccountView.xaml.cs:358` (`PayeeDone`) | After a remembered payee fills an amount, put the cursor in the box it filled (Payment or Deposit, not always Payment), with all its text selected, so typing replaces it, as the date box does. | Type a remembered payee, Tab: the filled amount is selected. Type 12: it becomes 12. A deposit payee lands in Deposit. |
| W3-4 | `windows/Ledger/SplitEditor.cs:155` (`TransferMoneyDialog`) | From becomes a list of the open accounts too, starting at the account on screen, so money can come in. Transfer is off while From and To are the same. A new From picks To as the account last used from there (`transfer.to.<from id>`). | In Checking, set From to Savings: To becomes Checking. Transfer 25.00: Checking goes up, Savings down. |
| W3-5 | `windows/Ledger/ReconcileStart.cs:27-28`, `ReconcileView.xaml.cs:79` | On a credit card, balances are what is owed, without a minus: show prior and ending as their negatives, and negate what is typed (also in Update Balance). The window's Cleared Balance, Statement Ending Balance and Difference too. | Reconcile a card owing 143.47: type 143.47 (no minus); Mark All brings the Difference to 0.00. |
| W3-6 | `windows/Ledger/ReconcileView.xaml(.cs)` | Under each column: "3 of 12 cleared" on the left and the ticked total on the right, lined up under Amount, updated as boxes are ticked. | Tick two payments: the line says "2 of N cleared" and their sum. |
| W3-7 | `windows/Ledger/ReconcileView.xaml.cs:150` (finish) | After Done on a credit card whose statement shows money owed, ask "Pay <card>": the Transfer Money dialog with To = the card, Amount = the statement balance, Date = today, From = the account last used to pay it (`transfer.payFrom.<card id>`), else the first checking or cash account. Main button "Record Payment"; Cancel skips it. | Finish a card reconcile owing 143.47: the dialog shows Checking, the card, 143.47, today. Record Payment adds the transfer; next time From starts on the account used. |
| W3-8 | `windows/Ledger/ReconcileStart.cs` (Interest and Service charge rows) | Order each optional row Category, Date, Amount, so the amount is on the right under the balances. | Reconcile: both rows read Category, Date, Amount. |

Spec: `docs/SPEC.md` (Keyboard, Transfer Money dialog, Reconcile) has the rules, dated 2026-12-05.
