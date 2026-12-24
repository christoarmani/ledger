# PC handoff, round 6 (2026-12-22)

The Windows side of the release review (branch `claude/release-review-1222`). Nothing in `windows/` was built on the
Mac, and only one test line was changed there (`CoreCallTests.cs`, for W6-14): everything below comes from reading the code. Line numbers are from commit `fb1b054`. One commit per step.

## 0. First: the core changed

```
git pull
dotnet build windows/Ledger.slnx     # gen-bindings.ps1 rebuilds the core and regenerates the bindings
dotnet test windows/Ledger.Tests
cargo test --workspace --locked      # the core's own tests, on Windows
```

The file format is the same, and no existing call changed. New: `ImportLine.InRegister`, `AddStatementExcept`, `OtherLedgerIn(folder)` and `LongCatchUp(today)`, used in steps
W6-14 to W6-16. Windows gets these without code changes. Check them only:

| # | What changed in the core | Check on the PC |
|---|---|---|
| W6-1 | **An empty file, or another app's database, is refused** ("not a Ledger file"). Before, a 0-byte `.ldg` opened as a new, empty ledger. | Make an empty `Test.ldg` in Explorer, File > Open: a message, and the file stays 0 bytes. |
| W6-2 | **Amounts over 10 trillion dollars are refused**, typed or saved. Before, one such typo made every balance fail. | Type 99,999,999,999,999 as a payment and save: refused. The balances still show. |
| W6-3 | **Import Statement opens much faster on a big file** (500 lines on 60,000 entries: 1.4 s before, 0.06 s now, on the Mac). | Import a long statement: the same payees and categories are filled in as before. |
| W6-4 | **Unmark All is faster** (10,000 ticks: 0.65 s before, 0.08 s now, on the Mac). | Reconcile, Mark All, Unmark All, Cancel: every entry is as it was. |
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
| W6-14 | `StatementWindow.cs`, `LedgerKit/Statement.cs` | Chris decided 2026-12-22: a line already typed in the register is marked and left out. A checkbox at the start of every line, named for screen readers ("Add COFFEE BAR…"), on unless `line.InRegister`. An unticked line: status "Already in register" (secondary; blank for a line Chris unticked himself), Payee and Category disabled, not counted in "Add 3 Entries", not needed for Add, not entered: Add calls `AddStatementExcept(account, ticked, leftOut)` instead of `AddStatement`, where `leftOut` are the unticked lines that are `InRegister`, so they are remembered. Lines that start unticked go at the bottom with the answered ones. Ticking doesn't count as an edit for Cancel's question. The status column needs room for the new words. The Mac's `StatementImport.swift` is the model. | Type a 5.25 entry dated two days before the statement's 5.25 charge, import: that line is unticked and says Already in register. Tick it: Add counts one more. Two charges of 5.25: only the closer one is unticked. |
| W6-15 | `SettingsView.xaml.cs`, `Choose_Click` and the switch that turns the last folder back on | Chris decided 2026-12-22: before saving the folder, ask `OtherLedgerIn(folder)` (off the screen thread, a network drive can be slow). True: don't save it, show "This folder already has backups of another ledger called “Home”." / "Choose a different folder so they don’t replace each other." with Choose Another Folder… and Cancel. The daily backup already refuses by itself and shows the same words in the sidebar. | Two test files, both `Home.ldg`, in different folders. Give the first a backup folder, then pick the same one in the second: refused, and the first one's backup is unchanged. |
| W6-16 | `MainWindow.xaml.cs`, `RunDailyTasks`; `ScheduledView.xaml.cs:321, 342` | Chris decided 2026-12-22: ask `LongCatchUp(today)` first. Above 0: "Enter 1,200 scheduled entries?" / "Your computer’s date is December 22, 2126. If that’s wrong, correct it first and open Ledger again." with Not Now (the default button) and Enter Them; only Enter Them runs `RunDueSchedules`. After saving or resuming a schedule, don't ask again for entries just confirmed (Mac: `runDueSchedules(confirmed:)`). | On a test file with a monthly schedule, set the PC's date two years ahead, open it: it asks. Not Now: nothing entered. Set the date back. |

## 2. Bug-fix round (2026-12-22, evening): more core changes

Nothing in `windows/` was changed. No call was added or changed that night, so the bindings only need the usual rebuild (section 3 adds a field). All of it is tested in the core on the Mac (`cargo test --workspace --locked`: run it on the PC too).

| # | What changed in the core | On the PC |
|---|---|---|
| W6-17 | **`EditTransaction` now answers `Reconciled` when the save would take an entry out of Reconciled** (`allow` false), not only for a new amount, date or account. A row left open while Reconcile finished could save its entry as not reconciled, unasked. | **Chris decided 2026-12-23: one question, not two.** `EditRow.xaml.cs:89, 156` ask "reconciled?" when the R is taken off in the edit row, and `AccountView.xaml.cs` `Attempt` will now ask again at save. Drop the question from the edit row: the save asks. Check: take the R off in an open row and save: one question, not two. Then: open a row, change its payee, reconcile that entry from Reconcile, save the row: a question, and Cancel keeps it reconciled. |
| W6-18 | **`AddStatement` and `AddStatementExcept` refuse when the register changed under the open import window**: "The register changed while this window was open. Close this window and import the statement again." (an entry typed for one of the lines meanwhile, or the entry of a left-out line deleted). | `StatementWindow.cs:346` shows the core's message already; check the wording fits the dialog. Try: open Import Statement, type one of its charges in the register, click Add: the message, nothing added. |
| W6-19 | **"Already in register" finds more**: a run of equal charges typed a day before the bank posted them (four coffees) is recognized whole, and an entry right at the edge of the statement's dates goes to the right line. | Nothing to do until W6-14 shows the mark. |
| W6-20 | **A "Date, Description, Amount" file with three or more lines, most of them credits, may be another bank's** (charges as minus there, so every amount comes in backwards). `PreviewStatement` refuses it. Chris decided 2026-12-23 to ask instead: `PreviewStatementAsking` (new) returns the lines with `MostlyRefunds` set. | `StatementWindow.cs:180`: call `PreviewStatementAsking`, and only together with the question: when `MostlyRefunds` and there are lines, a ContentDialog "Most lines here are refunds. Import anyway?" with Import and Cancel. Cancel closes the window and adds nothing. Mac: `StatementImport.swift`, `asksRefunds`. Try a made-up file with three negative charges, and one with a single refund (no question). |
| W6-21 | **Daily backup**: a read-only ledger is backed up all the same (before: never, and only "Not backed up yet"); the status then comes from memory until the file is closed. A ledger whose name differs only by capitals from another one's ("home", "Home") no longer shares a backup folder with it. An empty ledger's backup is told apart by its id. | Set `Test.ldg` read-only, open it with a backup folder set: a backup appears, and Settings shows today's date. |
| W6-22 | **A new or renamed account or category whose name is taken in other capitals is refused** ("There’s already a category named gas."). Files that hold such a pair keep working. | Manage > Categories: add "food" beside "Food": the message. |
| W6-23 | **Quicken import**: an account record without its type line is no longer left out (its entries' `!Type:` header decides). Entries dated more than 80 years back add a line to the report's `Warnings` ("3 entries are dated before 1946. A date like 12/15/26 is read as 1926, as Quicken writes it."). | Shown once W6-13 shows the warnings. |
| W6-24 | **Statement Details**: an interest or service charge entry that was voided in the register is replaced when the line is entered again; before, the register kept both. | Reconcile with interest 1.25, void that entry in the register, change the interest to 1.30 in Statement Details: one interest entry. |

Mac-only this round (look for the same on Windows, nothing is known to be wrong there): the open register row now follows a tick or Reconcile's Done in its Clr while it is being typed in (`mac/Ledger/RegisterState.swift`, `load`); Space in Reconcile carries on past an entry that can't be ticked (`ReconcileView.xaml.cs:147`, see W6-9); choosing or switching back on a backup folder wakes a sleeping network drive off the screen thread first (W6-15 already asks for that).

## 3. Chris's decisions of 2026-12-23

The bindings need a rebuild: `StatementPreview` has a new field, `MostlyRefunds`, and there is a new call, `PreviewStatementAsking`.

| # | Where | What | Check |
|---|---|---|---|
| W6-25 | Import Statement (`StatementWindow.cs`) | LE2. When every line is already in the register and none is ticked, Add stays dimmed and the footer says "Every line is already in your register, so there’s nothing to add." before the skipped counts, in the same secondary text. No Done button, and the lines aren't remembered. Needs W6-14 first. Mac: `allInRegister`. | Import a statement whose charges are all typed already: the line shows, Add is dimmed. Tick one: the line goes, Add counts 1. |
| W6-26 | The import's check window (W6-13) | W-LE. The core's lines are now in plain English, for example "Line 11: The amount “12x.50” can’t be read, so it was entered as 0." Show them as they are; the heading stays "3 lines in the file to check". | The QIF of W6-13. |
| W6-27 | The accounts list and the register | L1, L2. Return in the accounts list goes to the register, on the selected entry or else the newest; an open entry gets the cursor in its date. Esc from an open entry puts the keyboard back on that row; from a new entry, on the newest. Check first what Windows does now. Mac: `RegisterState.takeKeyboard`. | Return, arrows, Return, Esc, arrows: never a dead key. |
| W6-28 | The menus | L3, L4, as far as Windows has a menu for them. Account: Edit Account…, Close or Reopen Account, and while Reconcile is open Mark All, Statement Details…, Finish Reconcile Later, Cancel Reconcile. Manage: Merge/Rename Payee…, Hide or Unhide Category for the selected row. Right-click menus stay. On Windows, Tab may reach these buttons already: then skip the Reconcile ones. | Each does the same as its button or right-click item. |
| W6-29 | Manage | L5. Ctrl+F puts the cursor in the filter box of Payees and Categories (it did nothing on the Mac). | Ctrl+F on both pages, with the list focused. |
| W6-30 | Import Statement (`LedgerKit/Statement.cs`, `Status` and `CanAdd`; `StatementWindow.cs:319, 327, 336`) | LX2. A transfer ("[Checking]") or an unknown name typed as the category counts as filled in, and Add then refuses it. A line can't be a transfer (payments are handled at Reconcile). Status and Add should ask what `Add()` asks: is there a category by that name (`Names.Parse`, no `[`)? If not: "Needs category" and Add stays off; the message Add gave is the tooltip. Mac: `category(_:)`. | Type `[Checking]`, then "Nope", then "food": only the last turns Add on. |
| W6-31 | `MainWindow.xaml.cs:251`, `PickNewFile` | LX1. The suggested name can be a ledger that is there already ("Sam" with Sam.ldg in the folder). Suggest the first free one: "Sam", "Sam 2", "Sam 3". The message for an existing file stays. Mac: `AppModel.freeName`. | With Sam.ldg in the folder, Create New File suggests "Sam 2". |

## 4. Chris's approvals of 2026-12-24

The bindings need a rebuild: there is a new call, `PayeesTotal`, and a new error, `EntryDeleted` ("This entry was deleted.").
Where the core said "not found" for an entry it now gives that one; accounts, payees and schedules still give `NotFound`.

| # | Where | What | Check |
|---|---|---|---|
| W6-32 | `ReconcileView.xaml.cs:126, 163, 225` | AW-L1. The button says "Unmark All" instead of "Un-Mark All" (also the comment). The error title "Couldn't un-mark all" follows: "Couldn't unmark all". | Reconcile, Mark All: the button says Unmark All. |
| W6-33 | `ReconcileView.xaml.cs:147` | LC-3, with W6-9. Space skips an entry that was deleted meanwhile without a word (`catch (LedgerException.EntryDeleted)` inside the loop) and ticks the rest; another error is shown after the rest. Mac: `Reconcile.swift`. | Select three entries in Reconcile, delete one of them in the register, Space: the other two are ticked, no message. |
| W6-34 | `MainWindow.xaml.cs:941`, `Undo_Click`, and the Ctrl+Z key | LC-4. Check first what Windows does: with an empty new row open, delete another entry, then press Ctrl+Z without typing. It should bring the entry back. Once something is typed in the row, Ctrl+Z undoes the typing and stops there, as before. The new row opens as it does now. Mac: `AppModel.undoesTyping`. | As described, then again with a letter typed first. |
| W6-35 | `DashboardView.cs:477` | LC-5. Income & Expense with Last 6 or 12 Months: when every bar is 0 and there is no entry before this month (`DashboardTransactions("1900-01-01", last day of last month, accounts, false)` is empty), show this month as the only bar. From the first earlier entry on, the bars end last month as before. Mac: `Period.incomeBars` in `Format.swift`, tested in `Checks/main.swift`. | A new test file with entries in this month only: one bar. Add an entry dated last month: bars up to last month. |
| W6-36 | `DashboardView.cs:249` | LC-6. "X of Y" on Top Spending Payees: use `File.PayeesTotal(f, t, a)` instead of the sum of `SpendingByCategory`. Refunds are left out of it, so X is never above Y. | A payee with a refund bigger than its spending: X is at most Y. |
| W6-37 | `AccountView.xaml:76, 78`; `EditRow.xaml:24, 28` | LC-7. In a credit card account the column "Payment" is called "Charge" and "Deposit" is called "Payment": the heads, the edit row's placeholders and `AutomationProperties.Name`, and any other name a screen reader gives the amounts. Bank accounts and Scheduled stay. No amount moves. The Quicken import's "1 category" is right on Windows already (`ImportCheck.cs:73`). Mac: `AmountNames`. | Open a card, then Checking. |
| W6-41 | `LedgerKit/Entries.cs:50` and its test, `Ledger.Tests/EntriesTests.cs:45` | AB-1, with W6-37. In a credit card account: "Enter a charge or payment amount. Use 0.00 for an entry with no amount." Bank accounts keep "Enter a payment or deposit amount. …". `Entries` has to be told which it is. Mac: `RegisterState.input`. | The test, for a card too. On a card, type only a payee and press Enter. |
| W6-42 | `ReconcileView.xaml:56` and the heading of the other list | AB-2. In a credit card account the lists are called "Charges" and "Payments"; bank accounts keep "Payments and Checks" and "Deposits". Also in what a screen reader gives the lists. Mac: `Reconcile.swift`. | Reconcile a card, then Checking. |
| W6-43 | Where a `LedgerException`'s message is shown (`AccountView.xaml.cs:496`, `Dialogs.cs:182, 229`, `SplitEditor.cs:247`) | AB-3, with W6-38. The split transfer message comes from the core with the date as 2026-12-08. Show it in the format chosen in Settings: "(entry dated 12/8/2026)". The rest stays. One function for all of these places: replace the date in `(entry dated YYYY-MM-DD)`. Mac: `AppModel.message`, tested in `Checks/main.swift`. | In Savings, delete one side of a split transfer, with each of the three date formats. |

Windows gets these from the shared core. Check them only:

| # | What changed in the core | Check on the PC |
|---|---|---|
| W6-38 | LE1. **Delete and Void are refused from one side of a split transfer**: "This is part of a split transfer. Edit it from the split in the other account (entry dated 2026-12-08)." It comes before the question about a reconciled entry. Unvoid still works from either side. | A split entry in Checking with a line to Savings: in Savings, Delete and Void both show the message and change nothing. From Checking both work. |
| W6-39 | LC-6. **A credit card with a balance in your favor counts under Assets**, not Liabilities, while it lasts. Net Worth is the same. | A card with a payment bigger than its charges: green, Liabilities doesn't show it. |
| W6-40 | ID-1. **Import Statement also skips "PAYMENT THANK YOU"** without the dash, when it is money in (a store's charge with that name stays). | A statement with that line: "1 payment skipped". |

Not steps yet: anything in the plan page marked **PC** under "Needs your call".
