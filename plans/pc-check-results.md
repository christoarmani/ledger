# Windows release check, 2026-12-28

Run on Chris's PC, on branch `windows/pc-check-2026-12-28` (cut from `main` at 5f0929f). Nothing is pushed.

**In one paragraph.** The Windows code that had never been built does build, and every test passes. One real build
fault was found and fixed (the build failed on a clean checkout). But Windows is far behind the notes: of the 33
round 6 and 7 steps that needed Windows code, only two are there (W6-9 and the first two reports). I did not write
the missing ones, because the brief said to fix only build and test failures. On screen, the things that are built
work. Two findings are serious: Import Statement enters a charge twice, and the app's memory grows with every screen
you visit and is never given back.

**How to read "seen".** "Seen on screen" means I did it in the running test build and looked at the result. "From
the code" means it was found by reading and not tried. Every test used copies in
`C:\Users\Chris\source\ledger-pc-check\files`. Chris's real files were never opened: all 19 files in
`C:\Users\Chris\Ledger` have the same size and modified time as before (Chris.ldg: 12/15/2026 7:43:09 AM).

**Added 2026-12-29.** After this report was written, Chris asked for the fixes to be written overnight by Opus 5.6
and then checked. Section 9 at the end lists every fix, its commit, and whether it was seen working. Sections 1 to 8
describe the app as it was before those fixes.

---

## 1. Build and tests

| Command | Result |
|---|---|
| `dotnet build windows/Ledger.slnx` | **Failed the first time** (1 error, 0 warnings): "file is being used by another process". Failed 4 of 4 times from a clean checkout. After the fix in section 6: passes 5 of 5 times, 0 warnings, 0 errors, about 13 seconds. |
| `dotnet test windows/Ledger.Tests` | Passed 130, failed 0, skipped 0. |
| `cargo test --workspace --locked` | 155 passed, 0 failed. The Mac note says 161: the 6 others are tests marked Mac or Unix only, so they don't run here. |
| The release build, as the build server makes it (`dotnet build windows/Ledger/Ledger.csproj -c Release -r win-x64 --self-contained true`) | Succeeded, 0 warnings. This is the build I ran on screen. |

What the build fault was: the solution builds the shared part (LedgerKit) twice at the same moment, once for the app
and once for the tests, and both write the same files. Nothing was wrong with the never-built Windows code itself:
it compiled without a single error.

The app's own error log (`%LOCALAPPDATA%\Ledger\errors.log`) got no new entry during the whole check.

---

## 2. Hand-off steps

The catch-up note's order: (1) build and tests, done. (2) the first two reports, built and seen. (3) round 6.
(4) round 7. (5) release 0.5.7, not done and not asked for.

### Round 6: changes that come with the shared core (check only)

| Step | What | Status |
|---|---|---|
| W6-1 | An empty file is refused | **Built and seen working.** "not a Ledger file", and the file stayed 0 bytes. [screenshot](pc-check-screens/50-empty-file-refused.png) |
| W6-2 | Amounts over 10 trillion refused | **Built and seen working.** 99,999,999,999,999 was refused and the balances still showed. The message is "Enter the amount as a number, like 12.50." [screenshot](pc-check-screens/14b-huge-amount-message-taller-window.png) |
| W6-3 | Import Statement opens faster on a big file | Built, partly seen: on the 20,000-entry file the window opened in 0.17 s, but with a 3-line statement. A long statement was not tried. |
| W6-4 | Unmark All is faster | **Built and seen working.** Mark All, Un-Mark All, Cancel: every entry was as before. 1,306 entries: 0.7 s. |
| W6-5 | Export refuses the open file's own path | Built but not seen (the note says there is nothing to see). |
| W6-6 | Edit Payee keeps the split mark | **Built and seen working.** [screenshot](pc-check-screens/59-payee-still-split.png) |
| W6-7 | Saving stops when the open file was replaced | Built but not seen. Not tried. |
| W6-10 | Quicken files in UTF-8 | Built but not seen. Not tried with a "Café" file. |
| W6-11 | An account without a name | Built but not seen (nothing to see with a normal export). |
| W6-12 | Plain messages for a read-only file | **Built and seen working** for read-only: "The file can't be changed: it or its folder is read-only." [screenshot](pc-check-screens/52-read-only-file-save-refused.png) Damaged file and full disk not tried. |
| W6-17 | Core answers "Reconciled" in more cases | Built in the core. On screen an amount change on a reconciled entry asked once, as it should. The Windows half is not done (see below). |
| W6-18 | Import refuses when the register changed under it | Built but not seen. Not tried. |
| W6-19 | "Already in register" finds more | Nothing to see until W6-14 exists. |
| W6-21 | Daily backup of a read-only ledger | Built but not seen. None of the test copies has a backup folder. |
| W6-22 | A name taken in other capitals is refused | **Built and seen working.** "There's already a category named food." [screenshot](pc-check-screens/22-new-category-name-taken.png) |
| W6-23 | Quicken import warnings for old dates | Built but not seen: Windows doesn't show the warnings yet (W6-13). |
| W6-24 | Statement Details replaces a voided interest entry | Built but not seen. Not tried. |
| W6-38 | Delete and Void refused from one side of a split transfer | **Built and seen working**, both. [screenshot](pc-check-screens/53-split-transfer-delete-refused.png) |
| W6-39 | A card with a balance in your favor counts under Assets | **Built and seen working.** Assets $7,378.71, Liabilities $0.00. [screenshot](pc-check-screens/37-dashboard-click-file.png) |
| W6-40 | "PAYMENT THANK YOU" skipped | Built but not seen. Not tried. |

### Round 6: steps that need Windows code

| Step | What | Status |
|---|---|---|
| W6-8 | Reword an out-of-date comment | Not done. A comment only; harmless. |
| W6-9 | Space on many Reconcile entries refreshes once | Built (it was already there), not seen: it needs 200 entries selected by keyboard. |
| W6-13, W6-26 | Quicken import check shows the file's warnings | **Not done: never written.** |
| W6-14 | Import Statement marks lines already typed | **Not done: never written.** This is blocker B1 below. |
| W6-15 | Ask before using a backup folder that holds another ledger | Not done: never written. The core still refuses the backup itself. |
| W6-16 | Ask before entering a long run of scheduled entries | **Not done: never written.** Seen: a schedule saved with a past date was entered at once, no question. |
| W6-17 (Windows half) | Only one "reconciled" question | Not done. From the code there are still two in one case; not reproduced. |
| W6-20 | "Most lines here are refunds. Import anyway?" | Not done: never written. |
| W6-25 | "Every line is already in your register" footer | Not done: never written. |
| W6-27 | Return and Esc move between the accounts list and the register | Not done. Seen: Tab is the only way, and it opens every account on the way. |
| W6-28 | Account menu and more Manage items | Not done. Seen: the menus are File, Edit, View, Manage, Reports, Help. |
| W6-29 | Ctrl+F in Payees and Categories | Not done: never written. |
| W6-30 | A transfer or unknown category counts as "Needs category" | Not done: never written. |
| W6-31 | Suggest the first free file name | Not done: never written. |
| W6-32 | "Unmark All" | Not done. Seen: the button still says "Un-Mark All". |
| W6-33 | Space skips a deleted entry | Not done: never written. |
| W6-34 | Ctrl+Z in an empty new row brings back a deleted entry | Was already there, **seen working**. It does more than the Mac (should-fix 5 below). |
| W6-35 | Income and expense in a new file's first month | Not done: never written. |
| W6-36 | "X of Y" on Top spending payees | Not done. Seen wrong: "$2,760.95 of $2,610.95". |
| W6-37 | Card register says Charge and Payment | Not done. Seen: Visa still says Payment and Deposit. |
| W6-41 | Card wording for the no-amount message | Not done. |
| W6-42 | Card wording in Reconcile | Not done. |
| W6-43 | Dates in messages follow the date setting | Not done. Seen: "(entry dated 2026-12-08)". |

### Round 7 (reports)

| Step | What | Status |
|---|---|---|
| W7-1 | The first two reports build | **Built and seen working** (details below). |
| W7-2 | Bindings rebuilt | Built. The new calls are in the generated file. Nothing to see on screen. |
| W7-3 | Four more report pages in the menu and sidebar | **Not done: never written.** The Reports menu has Categories and Balances only. |
| W7-4 | All Dates and Custom in the Dates menu | Not done: never written. |
| W7-5 | Shared Dates and Accounts menus | Not done: never written. |
| W7-6 to W7-10 | Transactions, Summary (with chart), Comparison, Net Worth | Not done: never written. |
| W7-11 | Landscape printing | Not done: never written. |
| W7-12, W7-13 | Wide tables and the Transactions print layout | Not done: never written. |
| W7-14 | CSV for the new pages | Categories CSV is there and **seen working**. The rest not done. |

The nine checks for W7-1 in `docs/REPORTS.md`:

1. Reports > Categories opens one window with both pages: **seen**.
2. Dates starts on Last year, Accounts on All accounts: **seen**. The "choose a category" text: not looked at.
3. A category with subcategories, totals on their own lines, entries below: **seen**, and the totals add up
   (Dining 299.93 + Groceries 767.44 = Food 1,067.37). Changing Dates: seen. Ticking one account: not tried.
4. Export as CSV: **seen**, 29 rows with Subcategory, Date, Description, Memo, Amount. Not opened in Excel.
5. Print opens the Windows dialog in portrait with a preview, title, footer and "Page 1 of 4": **seen**, three times
   in a row. Not printed to a PDF, so "no row cut in half" on paper is not verified.
6. Balances: today's date, groups with totals, overall total: **seen**. Another date: not tried.
7. Dark mode: the window is dark, the preview is black on white: **seen**.
8. Text Size > Large rebuilds the Reports page: not verified (I changed the size but didn't look at Reports).
9. Opening another file closes the Reports window: **seen**.

---

## 3. Bug audit (ranked)

Three read-only passes over everything under `windows/`. No code was changed. No way to crash the app or lose saved
entries was found by reading: one file can't be opened twice, backups and settings are written safely, a row being
typed is protected when you switch account or close, and dates and amounts don't depend on the PC's region.

### Blockers

**B1. Import Statement enters a charge you already typed a second time.** `StatementWindow.cs:333-346`
(this is W6-14, not built).
- What goes wrong: a charge typed by hand and then found on the card statement is added again. The card balance is
  then wrong by that amount, with no warning.
- Steps: in a card register type Coffee Bar 5.25 on 12/20. File > Import Statement with a CSV that has
  "12/22/2026, COFFEE BAR 123 SMALLTOWN MI, 5.25". The line shows as "Suggested". Fill in the others, Add 3 Entries.
- **Reproduced on screen.** [the import window](pc-check-screens/42-import-statement-window.png),
  [Coffee Bar twice in the register](pc-check-screens/44-visa-register-after-import-coffee-bar-twice.png)
- The same code is in the released 0.5.6, so the installed app very likely does it too (not checked there).

**B2. Memory grows with every screen you visit and is never given back.** Likely cause, not confirmed:
`MainWindow.xaml.cs:827` makes a new page for every visit and `Typeahead.cs:107-114` (the filter's pause timer)
keeps each old one alive.
- What goes wrong: the app starts at about 204 MB. Each account switch adds about 15 MB on the 20,000-entry file
  (5 MB on a tiny file), each filter change about 4 MB, each Dashboard or Settings visit about 3 MB. Leaving it idle
  gives nothing back. Left open and used for days, it will slow the PC and can end in a crash.
- Steps: open a file, click between two accounts 40 times, look at Ledger in Task Manager.
- **Reproduced on screen**, measured: 204 MB → 3,287 MB after ten minutes of switching and filtering (section 4).
- I rank it a blocker because stability matters most. It is not new: the same code is in 0.5.6. A normal short
  session (20 switches) costs about 100 to 300 MB, which most PCs absorb.

### Should fix

1. **A rare sequence leaves the app unable to show any question, and the window won't close.**
   `MainWindow.xaml.cs:233-239, 314-325`, `Dialogs.cs:45-52`, `ExtraWindow.cs:47-48`.
   Steps: open Manage. In the main window choose File > Open File. While the file picker is up, click the Manage
   window and press New Schedule. Go back to the picker and open a file. After that Transfer Money, Reconcile and
   Split do nothing, and the X button doesn't close the window. **Reproduced on screen.** I had to end the test
   build from outside. The test file was intact afterwards.
   [screenshot](pc-check-screens/63-stuck-transfer-money-does-not-open.png)
2. **Scheduled entries are entered without asking** (W6-16). `MainWindow.xaml.cs:436-446`,
   `ScheduledView.xaml.cs:321, 342`. Opening a two-year-old copy with active schedules enters every missed one, and
   Undo can't take them back. **Reproduced in the small form:** a new schedule saved with a date four weeks back
   was entered in the register at once. The old-file form was not tried.
   [screenshot](pc-check-screens/29-register-after-schedule-entered-without-asking.png)
3. **A row left open in the register can undo a Reconcile tick, or un-reconcile an entry.**
   `AccountView.xaml.cs:342, 471-472`; `MainWindow.xaml.cs:98, 106`. Steps: open an entry, type in Memo, don't
   save; tick that entry in Reconcile; back in the register press Enter. The tick is gone. From the code; not tried.
   The Mac fixed this in round 6.
4. **Ctrl+T in a Date box sets the date to today instead of opening Transfer Money.** `EditRow.xaml.cs:181,
   200-208`. A back-dated date is replaced without a word. **Reproduced on screen**: the date went from 12/27 back
   to 12/28. In the Payee box Ctrl+T opens Transfer Money as it should.
5. **Ctrl+Z in an empty new row undoes the last saved change, whatever it was.** `EditRow.xaml.cs:126-127,
   175-180`. **Reproduced on screen**: saved an entry with Enter, pressed Ctrl+Z, the entry was removed. There is no
   Redo. The Mac only does this after a delete.
6. **Keyboard: Tab in the accounts list opens every account in turn.** `MainWindow.xaml.cs:779-798` (W6-27 not
   built). **Seen on screen**: Tab order is Date, Chk #, Payee, Payment, Deposit, Category, Memo, Save, title bar,
   File menu, Checking, then Wallet, Savings, each one opening as it goes. Each of those also costs memory (B2).
7. **Two "this entry is reconciled" questions in a row** (W6-17). `EditRow.xaml.cs:89, 156`;
   `AccountView.xaml.cs:492-495`. Steps: Enter on a reconciled entry, Ctrl+K, Change It Anyway, Enter. From the
   code; not tried with these steps. A plain amount change asked once.
8. **A memo typed on a one-line split is thrown away.** `Entries.cs:55`. It also wipes the line memo of a Quicken
   entry when you edit it. From the code; not tried. The Mac keeps it.
9. **The Quicken import check never says why a balance is off** (W6-13, W6-26). `ImportCheck.cs:68-84`. An amount
   the file has wrong comes in as 0.00, Continue stays grey and nothing explains it. Seen in part: with a wrong
   balance typed, it said "4 of 5 match" and Continue stayed grey. The warning case was not tried.
10. **The Reports filter bar doesn't fit a narrow window.** `ReportsWindow.cs:84, 108-113, 181-183`.
    **Reproduced on screen**: at the smallest width, All accounts and Category disappear and can't be reached. At
    the default width it fits. [screenshot](pc-check-screens/36-report-categories-small-window.png)
11. **Top spending payees can say more than the total** (W6-36). `DashboardView.cs:249, 605`.
    **Seen on screen**: "$2,760.95 of $2,610.95". [screenshot](pc-check-screens/37-dashboard-click-file.png)
12. **Saving an entry holds the window still for about 0.45 s on a big file**, and an open report is rebuilt after
    every save. `MainWindow.xaml.cs:479-529, 485`. The 0.45 s is measured; the report rebuild is from the code.
13. **An Amex statement that is mostly refunds can't be imported** (W6-20). `StatementWindow.cs:180`. From the code.
14. **The window can freeze while the daily backup runs, or while a file on a sleeping network drive opens.**
    `MainWindow.xaml.cs:451-469, 148-149`. From the code; no network drive was used in the tests.

### Minor

Seen on screen:
- Payment and Deposit both filled in (5 and 7) saves a 2.00 deposit without a word.
- A long amount wraps onto two lines, the row grows, and the error message under it is cut off.
  [screenshot](pc-check-screens/14-huge-amount-refused.png)
- "Interest Earned" stays in the Payees list after Reconcile is cancelled.
- After the window is made shorter, the new-entry row is scrolled out of sight.
  [screenshot](pc-check-screens/60-main-window-small.png)
- Wording not yet changed: "Un-Mark All" (W6-32), Payment and Deposit in a card register (W6-37),
  "entry dated 2026-12-08" (W6-43).

From the code, not tried:
- A message is silently dropped when a dialog is open in another window (`Dialogs.cs:45-52`).
- A pasted date with dashes (12-05-2026) is refused in silence (`EditRow.xaml.cs:211-212`).
- A wrong but valid year is accepted: 1/5/2206 saves, 1/5/62 becomes 1962. Same on the Mac.
- Edit Account and Edit Payee can save half a change when the second half fails
  (`MainWindow.xaml.cs:930-936`, `PayeesView.xaml.cs:169-170`).
- A finished import can be thrown away without a word (`MainWindow.xaml.cs:298-305`).
- Changing text size rebuilds the Manage, Reports and Reconcile pages (`MainWindow.xaml.cs:1096-1098`).
- Printed column headings sit a little left of the entries (`ReportsWindow.cs:389-391`).
- Chart labels round oddly: $1,250 reads "$1.3K" (`Dashboard.cs:165-180`).
- Ticked accounts and the As of date are forgotten when you switch report pages (`ReportsWindow.cs:62, 68-71`).
- A category name with / \ or : becomes the suggested CSV name (`ReportsWindow.cs:160, 244`).
- Closing the file while a Reports save or print dialog is open (`ReportsWindow.cs:157-175`, `ReportPrinter.cs:42-44`).
- Space on 200 Reconcile entries makes 200 Undo steps (`ReconcileView.xaml.cs:151-156`). Same on the Mac.
- A new hidden category takes two Undo presses (`CategoriesView.xaml.cs:223-225`).

Where Windows behaves differently from the Mac for the same file: B1, should-fix 3, 5, 8 and 11 above, the card
wording (W6-37, 41, 42), four missing reports, and Delete, which asks first on the Mac and shows an Undo bar here.

---

## 4. Performance

Release build, this PC. Big file: 20,000 generated entries (Checking 12,803, Visa 6,792). Times come from a small
tool that presses the control and then photographs the window until it stops changing. "Window busy" is how long the
app could not react. "Shown" is when the new content first appears. "Finished" is when the picture stops moving.
⚠ marks anything over half a second.

| What | Window busy | Shown | Finished | Note |
|---|---|---|---|---|
| Open the file at launch | | 0.43 s | 1.07 s ⚠ | |
| Switch account (Checking, Visa, Savings, Wallet) | 0.04–0.17 s | 0.13–0.19 s | 0.85–1.49 s ⚠ | Content is readable by about 0.3 s. The rest is the stock fade-in. Same on a tiny file. |
| Dashboard | 0.25–0.32 s | | 0.55–0.62 s ⚠ | |
| Settings | 0.18 s | | 0.44 s | |
| Scroll the register top to bottom, 20 jumps | | | worst 0.20–0.54 s ⚠ | Average 0.13–0.23 s per jump. |
| Scroll the register, 40 page-downs | | | worst 0.49 s | Average 0.06–0.08 s. |
| Jump to the bottom of the register | | | 0.34–0.67 s ⚠ | |
| Type in the filter | | 0.03–0.54 s | 1.0–1.6 s ⚠ | A 0.25 s wait after each key is built in. |
| Save an entry | **0.45 s** | | 1.06 s ⚠ | The window can't react for 0.45 s. 0.25 s on a tiny file. |
| Reports: open Categories | 0.11 s | 0.21 s | 0.48 s | |
| Reports: change Dates or Category | | under 0.2 s | under 0.2 s | |
| Reports: Balances | **0.54 s** ⚠ | 0.58 s | 0.86 s ⚠ | |
| Print preview (4 pages) | 0.02 s | 0.19 s | 0.42 s | The dialog. When the page inside finished drawing was not measured. |
| Manage: open on Payees | 0.09 s | 0.17 s | 0.86 s ⚠ | |
| Manage: Categories, Scheduled, Payees | 0.02–0.13 s | 0.07–0.14 s | 0.46–0.84 s ⚠ | |
| Manage: filter payees | 0.02–0.11 s | 0.05–0.15 s | 0.15–0.98 s ⚠ | |
| Reconcile: the start box | 0.01 s | 0.04 s | 0.08 s | |
| Reconcile: the window, 1,306 entries | 0.02 s | 0.57 s ⚠ | 1.25 s ⚠ | |
| Reconcile: Mark All, Un-Mark All | 0.06–0.09 s | 0.21–0.24 s | 0.69–0.71 s ⚠ | |
| Import Statement window | | 0.17 s | | 3-line statement. |
| Resize the window, one step | | | 0.05–0.06 s | |
| Resize by dragging, 60 steps | | | 0.5 s in all | 8 ms a step, worst 32 ms. **No stutter.** |
| Transactions, Summary, Comparison, Net Worth | | | | Not on Windows yet. The core answers in 0.04, 0.03, 0.01 and 0.01 s. |

Nothing stuttered. The slow spots are the 0.45 s save and the Balances report, both real waits, and the fade-in after
every page change, which makes a 0.2 s screen take 0.9 s to settle.

**Memory.** After opening the big file: **204 MB** (196 MB with a tiny file).

| Minutes of switching account and filtering | Memory |
|---|---|
| 0 | 204 MB |
| 2 | 1,083 MB |
| 5 | 2,030 MB |
| 10 | **3,287 MB** ⚠ (311 rounds) |
| 1 more minute, idle | 3,289 MB: nothing given back |

It also got slower as it grew: 40 rounds a minute at the start, 23 at the end. See B2.

---

## 5. Click-through

All on test copies. Before every action the title bar was checked to show the test file's name. In every Open and
Save dialog the full path to the scratch folder was typed. The installed Ledger was not running.

| Area | Result | Screenshots |
|---|---|---|
| Opening a file | Works. Reopens the last file at launch; File > Open File opens another. Empty file refused. Read-only file opens and refuses to save, with a plain message. | [01](pc-check-screens/01-dashboard-empty-file.jpg) [05](pc-check-screens/05-open-file-dialog.jpg) [06](pc-check-screens/06-dashboard.jpg) [50](pc-check-screens/50-empty-file-refused.png) [51](pc-check-screens/51-read-only-file-opened.png) [52](pc-check-screens/52-read-only-file-save-refused.png) |
| Register: add | Works by mouse and by keyboard (Enter saves). Next check number is suggested. Unknown category, no amount and "12,50" are refused with a message. | [02](pc-check-screens/02-register-empty-new-entry.jpg) [03](pc-check-screens/03-register-unknown-category-message.jpg) [04](pc-check-screens/04-register-entry-saved.jpg) [07](pc-check-screens/07-register-3000-rows.jpg) [15](pc-check-screens/15-no-amount-message.png) |
| Register: edit | Works. Enter opens the row, Enter saves. Esc on a changed row asks "Save changes to this entry?". A reconciled entry asks first. | [54](pc-check-screens/54-register-row-edit-by-keyboard.png) [55](pc-check-screens/55-escape-asks-save-changes.png) [56](pc-check-screens/56-reconciled-entry-question.png) |
| Register: split | Works. Done stays grey while "Remaining" is not 0.00. | [11](pc-check-screens/11-split-editor.png) [12](pc-check-screens/12-split-editor-does-not-add-up.png) [13](pc-check-screens/13-register-split-saved.png) |
| Register: delete and undo | Works. Delete removes at once and shows a "Deleted … Undo" bar. Ctrl+Z brought the entry back, and also undid an edit and an add. | [10](pc-check-screens/10-register-row-selected.png) |
| Transfers | Works. 25.00 Checking to Savings: both sides appear, net worth unchanged. | [08](pc-check-screens/08-transfer-money.png) [09](pc-check-screens/09-register-after-transfer.png) |
| Reconcile | Works: start box, the window, ticks, Mark All, Statement Details, Cancel. Cancel put everything back, with no question. Done was not pressed. | [16](pc-check-screens/16-reconcile-start.png) [17](pc-check-screens/17-reconcile-window.png) [18](pc-check-screens/18-reconcile-mark-all.png) [19](pc-check-screens/19-statement-details.png) [20](pc-check-screens/20-after-reconcile-cancel.png) |
| Scheduled entries | A new schedule saves and lists. With a past date it is entered at once without asking (should-fix 2). | [26](pc-check-screens/26-manage-scheduled-empty.png) [27](pc-check-screens/27-new-schedule.png) [28](pc-check-screens/28-schedule-saved.png) [29](pc-check-screens/29-register-after-schedule-entered-without-asking.png) |
| Payees | List, filter, edit work. Merge was not tried. | [23](pc-check-screens/23-manage-payees.png) [24](pc-check-screens/24-payees-filtered.png) [25](pc-check-screens/25-payee-selected.png) [58](pc-check-screens/58-edit-payee.png) [59](pc-check-screens/59-payee-still-split.png) |
| Categories | List and New Category work. A taken name is refused. Rename and delete not tried. | [21](pc-check-screens/21-manage-categories.png) [22](pc-check-screens/22-new-category-name-taken.png) |
| Import from Quicken | Works with `sample.qif`: three check steps, then the new file opens. Saved into the scratch folder. | [45](pc-check-screens/45-quicken-import-save-new-file.png) [46](pc-check-screens/46-quicken-import-step1.png) [47](pc-check-screens/47-quicken-import-step2.png) [48](pc-check-screens/48-quicken-import-step3.png) [49](pc-check-screens/49-quicken-import-opened.png) |
| Import Statement | Opens and adds, but enters a typed charge twice (B1). | [40](pc-check-screens/40-visa-register-before-import.png) [41](pc-check-screens/41-import-statement-choose-file.png) [42](pc-check-screens/42-import-statement-window.png) [43](pc-check-screens/43-import-statement-ready.png) [44](pc-check-screens/44-visa-register-after-import-coffee-bar-twice.png) |
| Reports | **Two of six exist.** Categories and Balances work, with print preview and CSV. Transactions, Summary, Comparison and Net Worth are not on Windows. | [30](pc-check-screens/30-report-categories.png) [31](pc-check-screens/31-print-preview-categories.png) [32](pc-check-screens/32-export-csv-save-dialog.png) [33](pc-check-screens/33-report-balances.png) [34](pc-check-screens/34-print-preview-balances.png) [61](pc-check-screens/61-print-preview-big-file.png) |
| Settings | Opens. Text size Large and back to Medium worked. Backup, Restore and Check for Updates were not pressed. | [38](pc-check-screens/38-settings.png) [39](pc-check-screens/39-register-large-text.png) |
| Keyboard only | Tab order in the entry row is right. Enter, Esc, Delete, Ctrl+Z, Ctrl+Shift+V and Ctrl+T work, with the three faults in should-fix 4, 5 and 6. Ctrl+F and the menu keys were not tried. | |
| Resizing | No stutter. The main window stops at about 1126 × 640. Reports loses its filters when narrow (should-fix 10). | [35](pc-check-screens/35-reports-small-window.png) [36](pc-check-screens/36-report-categories-small-window.png) [60](pc-check-screens/60-main-window-small.png) |

---

## 6. What I fixed

| Commit | Hand-off step | What |
|---|---|---|
| `1b6c364` | Catch-up note, step 1 (build and tests) | `windows/Ledger.slnx`: the app now waits for the tests before it builds, so the two no longer write the same files at once. Seen working: 5 clean builds in a row pass, where 4 of 4 failed before. |

Nothing else in the repository was changed. No audit finding was fixed.

---

## 7. What is still off

Every blocker and should-fix item in section 3 is still off, with its steps and screenshot there. In short:

| # | What | Reproduced | Screenshot |
|---|---|---|---|
| B1 | Import Statement enters a typed charge twice | Yes | [44](pc-check-screens/44-visa-register-after-import-coffee-bar-twice.png) |
| B2 | Memory grows and is never given back | Yes, measured | none (Task Manager numbers in section 4) |
| 1 | No question can open and the window won't close | Yes | [63](pc-check-screens/63-stuck-transfer-money-does-not-open.png) |
| 2 | Scheduled entries entered without asking | Yes, small form | [29](pc-check-screens/29-register-after-schedule-entered-without-asking.png) |
| 4 | Ctrl+T in a Date box | Yes | none |
| 5 | Ctrl+Z in an empty row undoes the last save | Yes | none |
| 6 | Tab opens every account | Yes | none (log in `ledger-pc-check\logs\focus-tab-order.txt`) |
| 10 | Reports filters vanish in a narrow window | Yes | [36](pc-check-screens/36-report-categories-small-window.png) |
| 11 | "$2,760.95 of $2,610.95" | Yes | [37](pc-check-screens/37-dashboard-click-file.png) |
| 3, 7, 8, 9, 13, 14 | Found by reading the code | Not tried | |

Also still off: the 31 hand-off steps marked "not done" in section 2, four of the six reports among them.

Not verified, and why:
- Printing to a real PDF, and Text Size with Reports open: not tried.
- Backup, Restore, Check for Updates, Move Accounts, New Account, Export CSV of the register: not pressed.
- Reconcile's Done, payee merge, category rename and delete: not tried.
- The installed 0.5.6 was not opened, so "0.5.6 does the same" for B1 and B2 comes from the code being unchanged.
- No tool for looking inside the app's memory is installed, so the cause of B2 is a likely one, not a proven one.

Housekeeping: the test build was closed normally once and ended from outside once (because of should-fix 1).
`settings.json` was restored and is byte-for-byte the same as before. The scratch folder
`C:\Users\Chris\source\ledger-pc-check` (test files, tools, logs, screenshots) is still there.

---

## 8. Questions for Chris

1. Which audit findings should I fix, and in what order? I suggest B1, B2, then should-fix 1 to 6.
2. Should I now write the 31 Windows steps that were never built, or does the Mac side do that?
3. Is B2 (memory) a blocker for 0.5.7, given that 0.5.6 very likely has it too?
4. May I open the installed 0.5.6 on a test copy to confirm it has B1 and B2?
5. Should this report and the 63 screenshots in `plans/pc-check-screens` (5.5 MB) be committed, or the report only?
6. May I delete the scratch folder `C:\Users\Chris\source\ledger-pc-check`, or do you want to keep the test files?
7. The old branch `mac/reports` on this PC has one commit that was never pushed (93a1b8f, "make Reports internal so it builds"). Keep it or drop it?
8. The copy at `\\192.168.0.118\Data\Desktop\Software\Claude\ledger` is an older checkout (branch `win/round4`, already inside main). Did you mean it for something?
9. Payment and Deposit both filled in saves the difference without a word. Is that wanted? What does the Mac do?
10. Payment "-5" saves as a 5.00 deposit, same as the Mac. Keep?
11. Reconcile's Cancel removes the ticks and the interest entry with no question, same as the Mac. Keep?
12. Delete asks nothing and shows an Undo bar; the Mac asks first. Which one is right?
13. A wrong but valid year (1/5/2206, or 62 read as 1962) is accepted, same as the Mac. Ask first?
14. Is the fade-in after every page change wanted? It is why a 0.2 s screen takes 0.9 s to settle.

---

## 9. Fixes written overnight (2026-12-29)

Written by Opus 5.6 at high effort, one commit per finding, on the same branch. Nothing is pushed. After each batch
I rebuilt, ran the tests and tried each fix in the running release build on test copies. "Seen working" means I did
the steps on screen and looked at the result.

### Batch 1: the two blockers and the stuck questions

Build: 0 warnings, 0 errors. Tests: passed 131, failed 0 (one new test).

| Finding | Commit | Result |
|---|---|---|
| B1. Import Statement enters a typed charge twice (W6-14, W6-25) | `8f8019b` | **Seen working.** |
| B2. Memory grows and is never given back | `fcc2a1a` | **Seen working**, measured. A slow climb is left (see below). |
| Should-fix 1. No question can open, window won't close | `ba16c6e` | **Seen working.** |

**B1, what I saw.** Each statement line now starts with a tick box. The Coffee Bar line I had typed by hand shows
unticked, at the bottom, marked "Already in register", with its boxes greyed, and the button says "Add 2 Entries"
instead of 3. [screenshot](pc-check-screens/71-fix-import-already-in-register.png) Ticking it made the button say
"Add 3 Entries"; unticking put it back. After Add, the register has Coffee Bar once, plus Big Market 42.10 and
Gas & Go 31.00, balance 2.65 → −70.45. [screenshot](pc-check-screens/73-fix-visa-register-coffee-bar-once.png)
Importing the same file again says "Nothing New to Add … 3 already imported".
[screenshot](pc-check-screens/74-fix-import-again-all-skipped.png)
Not tried: two charges of the same amount, a statement where every line is already typed (the new footer sentence),
and typing a charge in the register while the import window is open. The import window's smallest width went from
920 to 970 to make room for the tick box.

**B2, what I measured.** Same 20,000-entry file, same test as before.

| | Before the fix | After the fix |
|---|---|---|
| After 40 account switches | 809 MB | 428 MB |
| Then 40 filter changes | 969 MB | 356 MB (it went down) |
| Then 40 Dashboard and Settings visits | 1,103 MB | 328 MB |
| Ten minutes of switching and filtering | **3,287 MB** (311 rounds) | **477 MB** (401 rounds) |
| Speed during those ten minutes | fell from 40 to 23 rounds a minute | steady at about 40 |

The cause was the small calendar button beside every date box: Windows never released one that had not been opened
yet, and each held on to its whole register. It is now made only when clicked. I checked the button still works:
it opens on December 2026, picking the 15th filled in 12/15/2026, and it opened a second time.
[screenshot](pc-check-screens/70-fix-calendar-button-opens.png) The filter still searches after a pause.
Still off: memory was still creeping up slowly at the end (about 310 MB at the start of the ten minutes, 477 MB at
the end, flat for the last three minutes). I can't say whether it levels off for good or keeps creeping over a long
day. The count of open "handles" (small things Windows lends the app) also rose steadily, from 2,176 to 2,865,
about two per round, so something small is still not being released. Not checked: the calendar button inside
dialogs and in Reports > Balances.

**Should-fix 1, what I saw.** Same steps as before: Manage open, File > Open File, New Schedule opened in Manage
while the picker was up, then a file chosen. The file is now not opened, the old file stays, and Manage still has
the New Schedule box with nothing lost.
[screenshot](pc-check-screens/76-fix-file-not-opened-schedule-still-there.png) After cancelling that box, Transfer
Money, Reconcile and Split all opened, File > Open File opened the other file, and the window closed normally.
Closing with a half-typed entry still asks Save / Don't Save / Cancel.
[screenshot](pc-check-screens/78-fix-close-still-asks-about-half-typed-entry.png)
Not tried: the same sequence with New File and with Import from Quicken.

### Batch 2: should-fix 2 to 7

Build: 0 warnings, 0 errors. Tests: passed 134, failed 0 (three new tests).

**How the keys were pressed.** Five of these six are keyboard fixes. Nobody was at the PC to approve taking over the
screen, so my test tool sent the keys (Enter, Esc, Delete, Ctrl+T, Ctrl+Z, Ctrl+K) to the test build as window
messages instead of through a real keyboard. The app reacted to every one of them, and the deleted-entry test below
shows Ctrl+Z reaching it. It is still worth pressing these five on the real keyboard once.
**Update, later on 2026-12-29:** with Chris at the PC, all five were pressed on the real keyboard and all five
worked. See "Pressed on the real keyboard" further down.

| Finding | Commit | Result |
|---|---|---|
| 2. Scheduled entries entered without asking (W6-16) | `1a60980` | **Seen working** for a long run. One entry due is still entered without asking, on purpose (same as the Mac). |
| 3. A row left open undoes a Reconcile tick | `39d3b69` | **Seen working.** |
| 4. Ctrl+T in a Date box | `b42c8a8` | **Seen working** (keys sent by my tool). |
| 5. Ctrl+Z in an empty new row (W6-34) | `20fefa1` | **Seen working** (keys sent by my tool). |
| 6. Accounts list and register by keyboard (W6-27) | `710ad7f` | Enter and Esc: **seen working** (keys sent by my tool). Tab still opens every account: left alone, see below. |
| 7. Two "reconciled" questions (W6-17) | `fd7466c` | **Seen working** (keys sent by my tool). |

**2, what I saw.** A test copy with a monthly schedule two years overdue now asks on opening: "Enter 26 scheduled
entries?" with Not Now and Enter Them.
[screenshot](pc-check-screens/88-fix-asks-before-a-long-run-of-scheduled-entries.png) Not Now entered nothing. Closing
and starting the app again asked again. Enter Them entered all 26. Saving a new schedule dated two years back and
choosing Enter All 26 did not ask a second time. Not changed, on purpose: a schedule with just one date due is still
entered without a question. That is what the Mac does, so the 800.00 payment I reported in section 3 would still be
entered. Not tried: the question after Restore, and when the day changes with the app open.

**3, what I saw.** I opened the City Water entry, typed a memo and did not save. I ticked that entry in the Reconcile
window. The open row's Clr box showed the tick at once.
[screenshot](pc-check-screens/81-fix-open-row-follows-the-tick.png) After Enter the entry was saved as cleared, with
the memo, and Reconcile still counted it (16 of 17). After Done it showed as reconciled.

**4, what I saw.** In the new entry's Date box I went back two days to 12/27, then Ctrl+T. Transfer Money opened
and, after Cancel, the date was still 12/27.
[screenshot](pc-check-screens/83-fix-ctrl-t-in-date-box-opens-transfer-money.png) Plain T, + and − still change the
date.

**5, what I saw.** Saved an entry with Enter, Ctrl+Z: the entry stayed. Deleted it, Ctrl+Z in the empty new row: it
came back. [screenshot](pc-check-screens/84-fix-ctrl-z-brings-back-deleted-entry.png) Deleted it again, typed a letter
in Payee, Ctrl+Z twice: only the letter went. Edit > Undo in the menu then brought the entry back.

**6, what I saw.** With the keyboard on Savings in the accounts list, Enter went to the newest entry in its register.
Enter again opened that entry with the cursor in Date. Esc put the keyboard back on that entry. Esc from the blank
new row went to the newest entry.
**Tab was not changed, and I was wrong to call it a bug.** Tab opening each account in turn is your own decision
from round 3 (W3-11, 2026-12-05: "Tab and Shift-Tab move down and up the account list, as the arrow keys do"), and
the Mac does the same. It is now question 15 below.

**7, what I saw.** Opened a reconciled entry, Ctrl+K: the R came off with no question.
[screenshot](pc-check-screens/86-fix-ctrl-k-on-reconciled-row-no-question.png) Enter: one question, "This entry is
reconciled." [screenshot](pc-check-screens/87-fix-one-reconciled-question-at-save.png) Change It Anyway saved it, and
no second question came.

### Batch 3: should-fix 8 to 14

Build: 0 warnings, 0 errors. Tests: passed 138, failed 0 (four new tests). Core tests: 155 passed, 0 failed.

| Finding | Commit | Result |
|---|---|---|
| 8. Memo on a one-line split thrown away | `ab9c7b4` | **Seen working.** |
| 9. Quicken import check never says why (W6-13, W6-26) | `45def55` | **Seen working.** |
| 10. Reports filter bar doesn't fit | `f841006` | **Seen working.** The menus now sit on their own line at the default size too. |
| 11. Top spending payees more than the total (W6-36) | `e7a128f` | **Seen working.** |
| 13. A statement that is mostly refunds (W6-20) | `1afa385` | **Seen working.** |
| 12. Save is slow, open report rebuilt every time | `1ff4316` | Report half written, partly seen. Save speed not changed, and my 0.45 s was wrong (see below). |
| 14. Freeze on a slow drive | `2ffb453` | Launch half written; a normal launch and a missing file **seen working**; a slow drive not tested. Backup half not changed. |

**8, what I saw.** New 10.00 entry, Split, one line with Food:Dining and the memo "lunch", Done, saved. Opened it
again, Split: "lunch" was there. [screenshot](pc-check-screens/91-fix-split-line-memo-kept.png) Changed only the
amount to 11.00 and saved: "lunch" was still there. Not tried: an entry imported from Quicken.

**9, what I saw.** I imported a small Quicken file with one unreadable amount and one two-digit year. The check
window now has a line "2 lines in the file to check". Opened, it reads: "Line 11: The amount "12x.50" can't be read,
so it was entered as 0." and "1 entry is dated before 1946. A date like 12/15/26 is read as 1926, as Quicken writes
it." [screenshot](pc-check-screens/92-fix-quicken-check-says-lines-to-check.png)

**10, what I saw.** At the smallest width (760) Dates, All accounts and Category are all there.
[screenshot](pc-check-screens/97-fix-reports-narrowest-window.png) To make that work the three menus moved to a line
of their own under the title, and that is also how it looks at the default size now.
[screenshot](pc-check-screens/96-fix-reports-default-width.png) They go back beside the title only in a wider
window (from about 1110, by the fixer's sums; I did not try it). Say if you would rather have the window's smallest
size raised instead.

**11, what I saw.** The test file that said "$1,930.95 of $1,780.95" now says "$1,930.95 of $1,930.95".
[screenshot](pc-check-screens/90-fix-top-spending-payees-total.png)

**13, what I saw.** A card statement of three refunds now asks "Most lines here are refunds. Import anyway?" with
Import and Cancel. [screenshot](pc-check-screens/93-fix-mostly-refunds-asks.png) After Import and filling in the
lines, the three came into the card register as 45.00, 12.50 and 8.25 in your favor.
[screenshot](pc-check-screens/95-fix-refunds-in-card-register.png) Not tried: Cancel, and a statement with a single
refund (which should not ask).

**12, a correction.** The "0.45 s" in sections 3 and 4 was measured wrong: it included my tool filling in the three
boxes before pressing Save. Timed on its own, Save on the 20,000-entry file shows the new entry after 0.14 s and
settles after 0.65 s, and the window is not held still for anything like 0.45 s. So saving was never the problem I
said it was, and nothing was changed there. What was changed: an open report is redrawn only when the change altered
it. I saw the Food report pick up a new Food entry. I could not see from outside whether it keeps its scroll place
after an unrelated save.

**14, what I saw.** Opening the last file at launch now runs off the screen's thread, with an "Opening ..." box if
it takes more than 0.3 s. A normal launch looks and times the same (window after 0.5 s, settled after 1.0 s). With
the last file missing, the welcome screen says "Couldn't find ... Open it from its new place, or create a new file."
[screenshot](pc-check-screens/99-fix-launch-missing-file-message.png) I have no slow or sleeping drive to test the
case this was written for. One limit to know: the window can't be closed while the file is opening, so with a dead
drive it stays until Windows gives up on the drive. The backup half was left alone: the fixer found it already runs off the screen's thread,
and the wait that remains needs a change in the shared core.

### Also checked after all three batches

- The calendar button inside Transfer Money and in Reports > Balances opens and fills in the date picked.
- The app's error log has no new entry.
- All 19 files in `C:\Users\Chris\Ledger` have the same size and modified time as before. `settings.json` is restored.

**Last memory test, on the final build with all 16 fixes.** The same ten minutes of switching and filtering on the
20,000-entry file: 310 MB at the start, 483 MB after ten minutes (399 rounds, steady speed), 470 MB after 30 idle
seconds. That matches the 477 MB measured after batch 1, so the later fixes did not bring the growth back. It was
still rising slowly at the end (about 17 MB a minute), and the handle count rose from 2,582 to 3,174. Before the fix
the same test reached 3,287 MB. After this test the test build was closed normally and `settings.json` restored.

### Pressed on the real keyboard (2026-12-29, Chris at the PC)

Chris approved taking over the screen, so the five keyboard fixes were done again with real key presses and real
mouse clicks, in the same Release test build, on a fresh scratch copy (`Keys.ldg`). Nothing was rebuilt in between.

| Fix | Result with real keys |
|---|---|
| 3. A row left open follows a Reconcile tick (`39d3b69`) | **Seen working.** |
| 4. Ctrl+T in a Date box (`b42c8a8`) | **Seen working.** |
| 5. Ctrl+Z in an empty new row (`20fefa1`) | **Seen working.** |
| 6. Enter and Esc between the accounts list and the register (`710ad7f`) | **Seen working.** |
| 7. One "reconciled" question, at Save (`fd7466c`) | **Seen working.** |

**3.** Opened Gas & Go 12/1 in Checking, typed " kbd" on the end of its memo, did not save. Clicked that entry's tick
box in the Reconcile window. The open row's Clr box showed the tick at once, with the memo still there.
[screenshot](pc-check-screens/104-keys-open-row-follows-the-tick.jpg) Enter saved it as cleared with the memo
"note kbd", and Reconcile still counted it (1 of 39, difference 0.00).

**4.** In the new row's Date box, pressed − twice (12/27), then Ctrl+T. Transfer Money opened.
[screenshot](pc-check-screens/101-keys-ctrl-t-in-date-box.jpg) After Esc the date was still 12/27. Plain T then set
it to today.

**5.** Typed "Key Test", 1.23, Enter. Ctrl+Z in the empty new row: the entry stayed. Esc, Delete: the "Deleted
“Key Test” Undo" bar came up. Ctrl+Z in the empty new row: the entry came back.
[screenshot](pc-check-screens/102-keys-ctrl-z-brings-back-deleted-entry.jpg) Deleted it again, typed "x" in Payee,
Ctrl+Z twice: only the x went, the entry stayed deleted.

**6.** Esc from the blank new row put the keyboard on the newest entry. Enter opened it with the cursor in Date. Esc
put the keyboard back on it. Shift+Tab back to Savings in the accounts list (already open), Enter: the keyboard went
to its entry. This is the exact case that did nothing before.
[screenshot](pc-check-screens/100-keys-enter-from-accounts-list.jpg)

**7.** Opened the reconciled City Water 11/29 entry, Ctrl+K: the tick came off with no question. Enter: one question,
"This entry is reconciled." [screenshot](pc-check-screens/103-keys-one-reconciled-question.jpg) Tab, Enter on
Change It Anyway: saved, no second question.

**New things the real keyboard showed.** None of these comes from the overnight fixes as far as the code shows (the
Home and End handling dates from 2026-12-03 and is on main), but I did not compare against the old build on screen.
Nothing here was changed.

- **Should fix: Home, End and the Down arrow throw the keyboard out of the entry being typed.** In a box of an open
  entry, End with the cursor already at the end of the text moves the keyboard to the last entry in the register.
  Home with the cursor at the start jumps to the first entry and scrolls there. Down goes to the next entry. The row
  stays open and keeps what was typed, so nothing is lost, but whatever you type next goes nowhere. Steps: open any
  entry, click in Memo, press End. `AccountView.xaml.cs:625-643` lets plain Home and End through, and the list
  takes them. Up was not tried.
  [End](pc-check-screens/105-keys-end-in-memo-leaves-the-row.jpg),
  [Home](pc-check-screens/106-keys-home-in-memo-jumps-to-first-entry.jpg),
  [Down](pc-check-screens/107-keys-down-in-memo-leaves-the-row.jpg)
- **Minor: one Tab stop shows nothing.** Going backward with Shift+Tab from the register: Reconcile, Transfer Money,
  Filter, then a stop where nothing is highlighted and Enter does nothing, then Settings, then the accounts list.
- **Minor: a stray "Ctrl+Z" tooltip** appears when the mouse rests on the list in the Reconcile window.
  [screenshot](pc-check-screens/108-keys-stray-ctrl-z-tooltip-in-reconcile.jpg)
- **Seen once, not looked into:** in the accounts list, Down from Wallet moved the highlight to Savings but the
  register still showed Wallet two seconds later. Enter then opened Savings. Tab does open each account as it goes.

Afterward: the test build was closed normally, `settings.json` was restored (same as the backup), all 19 files in
`C:\Users\Chris\Ledger` were unchanged, the error log had no new entry, and the screen was given back.

### Fixed after the keyboard test: Home, End and the arrow keys (`37dd24b`)

Chris said to fix the first finding above. One change, seven lines, in `EditRow.xaml.cs`: the entry row now stops an
arrow key, Home or End that its boxes have no use for, so the list behind it never gets the key. Stock controls only,
no file format change.

Build: 0 warnings, 0 errors. Windows tests: passed 138, failed 0 (no new test: this is key handling on screen, which
the tests can't reach). Core tests were not run again, because nothing in the core changed.

**Seen working** with real keys in a new Release test build, on a fresh scratch copy (`Keys2.ldg`):

- Opened Gas & Go 12/1, clicked in Memo, pressed End, typed " kbd": the memo read "note kbd". Then Home twice, Down,
  Up, Left, and typed "Z": the memo read "Znote kbd". The keyboard never left the box.
  [screenshot](pc-check-screens/109-fix-home-end-arrows-stay-in-memo.jpg)
- The same in the Payment box: End twice, Down, Right, then a digit landed at the end of the amount.
- Ctrl+Home and Ctrl+End from inside the row still scroll the register to the top and the end, and the next digit
  still landed in Payment. [screenshot](pc-check-screens/110-fix-ctrl-end-still-scrolls-cursor-kept.jpg)
- The payee list still takes Up and Down (Coffee Bar, Corner Market and back).
- Esc, then Don't Save, put the entry back as it was, with the keyboard on it. From there Down, Home and End still
  move between entries, Up and Down move on and off the blank new row, and Enter goes into it at Date.

Not tried: the Date, Chk # and Category boxes, Page Up and Page Down, and the Save button with the keyboard on it.
Afterward the test build was closed normally, `settings.json` was restored, all 19 files in `C:\Users\Chris\Ledger`
were unchanged and the error log had no new entry.

### What is still off after the fixes

- **Two minor things from the keyboard test:** the Tab stop that shows nothing, and the stray "Ctrl+Z" tooltip in
  Reconcile (see "Pressed on the real keyboard" above).
- **Memory still creeps a little** (see B2 above and the last test below).
- **One scheduled entry due is entered without asking**, as on the Mac (question 16).
- **Tab opens every account**, by your earlier decision (question 15).
- **The backup can still make a click wait** on a slow backup folder. Needs a core change.
- **Not tried at all:** a slow network drive, the Restore and day-change forms of the schedule question, two
  same-amount charges in Import Statement, and the stuck-questions steps with New File and Import from Quicken.
- **The 31 hand-off steps never written** (written since: see section 10) are still not written, apart from the ones these fixes covered:
  W6-13, W6-14, W6-16, W6-17, W6-20, W6-25, W6-26, W6-27, W6-36. Four of the six reports are still missing.
- **The minor findings** in section 3 were not touched.

### More questions for Chris

15. Tab in the accounts list opens each account as it goes (your W3-11 decision). Keep it, or should Tab only move and Enter open?
16. A schedule with one date due is entered without asking, as on the Mac. Keep?
17. Reports: the three menus now sit on their own line under the title at the default size. Keep, or raise the window's smallest width instead?
18. Answered 2026-12-29: Chris approved, and all five keyboard fixes worked on the real keyboard.
19. All 17 fix commits are on the branch, not pushed. Push the branch and open a pull request?
20. Answered 2026-12-29: Chris said to fix Home, End and Down leaving the entry. Fixed in `37dd24b`, seen working.
21. In the accounts list, should the Up and Down arrows open each account as they go, the way Tab does?

## 10. W6/W7 catch-up (2026-12-29)

The hand-off steps that were never written, and the four missing reports, on the branch
`claude/windows-w6-w7-catch-up-b5fda6`. Nothing is pushed or merged. It builds with no warnings and all 151 tests pass.
The nine steps written during the fixes in section 9 (W6-13, 14, 16, 17, 20, 25, 26, 27 and 36) are not repeated here.
"Seen working" means in the running Release build, on test copies.

| Step | Commit | Status | Screenshot |
|---|---|---|---|
| W6-8 | `34a89de` | Written. A comment in the code only: there is nothing to see. |  |
| W6-15 | `c47e4c9` | **Seen working.** Choosing a backup folder that holds another ledger with the same name is refused, with a button to choose another. The other ledger's backup was left alone. | [111](pc-check-screens/111-backup-folder-of-another-ledger.png) |
| W6-28 | `bb7c3d4` | **Seen working.** The new Account menu and the new Manage items follow the account, payee or category you are on. Each was pressed except Unmark All, Reopen Account and Unhide Category. (An open menu does not come out in my pictures; they show what the Manage items did.) | [112](pc-check-screens/112-manage-menu-hide-category.png), [113](pc-check-screens/113-manage-menu-merge-payee.png) |
| W6-29 | `bc646f1` | **Seen working.** Ctrl+F goes to the filter box in Payees and in Categories (key sent by my tool). | [136](pc-check-screens/136-ctrl-f-goes-to-the-filter-box.png) |
| W6-30 | `bb8bde2` | **Seen working.** A transfer or an unknown name keeps "Needs category", and Add stays off. | [114](pc-check-screens/114-unknown-category-needs-category.png) |
| W6-31 | `bb0acad` | **Seen working.** New File suggests "Chris 2", since Chris.ldg exists. (Only the bottom of the window is in the picture.) | [115](pc-check-screens/115-suggested-name-chris-2.png) |
| W6-32 | `9c98025` | **Seen working.** The button and the menu say "Unmark All". | [116](pc-check-screens/116-card-reconcile-charges-payments-unmark-all.png) |
| W6-33 | `5eee006` | **Partly seen.** Space ticks all the selected entries. An entry deleted in the meantime being skipped was not seen: I could not set that up on screen. | [117](pc-check-screens/117-space-ticks-the-selected-entries.png) |
| W6-35 | `b241810` | **Seen working.** A new file with only this month shows one bar. After an entry in November the bars run June to November. | [118](pc-check-screens/118-first-month-shows-one-bar.png), [119](pc-check-screens/119-earlier-entry-bars-end-last-month.png) |
| W6-37 | `ad19d2e` | **Seen working.** A card register says Charge and Payment; Checking still says Payment and Deposit. | [120](pc-check-screens/120-card-register-charge-payment.png) |
| W6-41 | `7f8fa17` | **Seen working.** "Enter a charge or payment amount. …" on a card. | [121](pc-check-screens/121-card-no-amount-message.png) |
| W6-42 | `578168e` | **Seen working.** Charges and Payments when reconciling a card; Checking is as before. | [116](pc-check-screens/116-card-reconcile-charges-payments-unmark-all.png), [117](pc-check-screens/117-space-ticks-the-selected-entries.png) |
| W6-43 | `1b29adc` | **Seen working.** "(entry dated 12/9/2026)". Only the M/D/YYYY setting was tried on screen; the tests cover the others. | [122](pc-check-screens/122-date-in-message.png) |
| W7-3 | `355d8b0` | **Seen working.** Six reports in the Reports menu and the window's sidebar, off when no file is open. | [125](pc-check-screens/125-report-transactions.png) |
| W7-4 | `52ecb4e` | **Seen working.** Every choice in the Dates menu was tried. Two custom days in the wrong order give the same report. | [123](pc-check-screens/123-reports-custom-dates.png) |
| W7-5 | `e392991` | **Seen working.** One, two and all accounts. | [124](pc-check-screens/124-reports-two-accounts.png) |
| W7-6 | `80b9030` | **Seen working.** **Transactions**, grouped by account, category, payee or month. | [125](pc-check-screens/125-report-transactions.png) |
| W7-7 | `b6d39a0` | **Seen working.** **Summary**, by category or payee. Scrolled sideways, the names stay. Too many columns says so. | [126](pc-check-screens/126-report-summary-scrolled-sideways.png), [135](pc-check-screens/135-report-too-many-columns.png) |
| W7-8 | `1c62d94` and `a807c59` | **Seen working.** The Expenses chart. The second commit fixes chart labels of a million or more, which broke over two lines ([137](pc-check-screens/137-chart-labels-in-millions.png)). | [127](pc-check-screens/127-report-summary-chart.png) |
| W7-9 | `ad4af3f` | **Seen working.** **Comparison**. All three choices. | [128](pc-check-screens/128-report-comparison.png) |
| W7-10 | `94df347` | **Seen working.** **Net Worth**, table and chart. | [129](pc-check-screens/129-report-net-worth.png), [137](pc-check-screens/137-chart-labels-in-millions.png), [138](pc-check-screens/138-net-worth-large-text.png) |
| W7-11 | `8f0445e` | **Seen working.** Orientation is in the print window. Summary by period and Net Worth start in landscape. Changing it there was not tried. | [130](pc-check-screens/130-print-window-landscape.png) |
| W7-12 | `643e156` | **Seen working.** Wide tables go on to more pages, with the names on each. | [131](pc-check-screens/131-print-summary-by-year-pages-1-and-4.png), [133](pc-check-screens/133-print-comparison-and-net-worth.png) |
| W7-13 | `012d247` | **Seen working.** Transactions prints. | [132](pc-check-screens/132-print-transactions-pages-1-and-3.png) |
| W7-14 | `414e80f` | **Seen working.** All four new reports saved as CSV, and the start of each file is right. |  |

### Do the reports agree?

- **November 2026, small test file:** Summary by category, Summary by payee and Transactions by category all come to
  981.80.
- **All dates, 20,000-entry file:** Summary and Transactions both come to -1,779,197.93.
- **Net Worth against Balances, small file:** both -12,584.28 for 12/29/2026.
- **One category:** Food is -1,050.70 in Itemized Categories and in Summary.
- **Against the Mac:** the figures come from the same shared core as the Mac's. I had no Mac here, so I did not compare
  the two screens.
- **Speed on the 20,000-entry file:** the menu changes I timed took under a second.

All six reports were printed to PDF and the pages checked: headings and page numbers on every page looked at, nothing
cut off, black on white. [134](pc-check-screens/134-print-categories-and-balances.png) shows the two older reports, whose print code was reorganized.

### Not checked

- The new reports in Windows' light theme: I did not change the PC's theme.
- Printing on real paper.
- A real keyboard: keys were sent by my tool.

### Questions for Chris

22. Answered 2026-12-29: Chris said all sentence case ("By month", "This month vs. last month"). Done in `c32a06f`, seen working. [139](pc-check-screens/139-report-menus-sentence-case.png) Pictures 123 to 135, 137 and 138 show the old menu wording. The names of printed reports keep their capitals ("Category Summary by Month").
23. Itemized Categories forgets its last chosen dates once, because each report now remembers its own. OK?

## 11. Two fixes after the combined test (2026-12-29)

Both were tried in the Release build on a copy of the 20,000-entry file (`FixCheck.ldg`, `FixCheck2.ldg`, `FixCheck3.ldg`). The keys and clicks were sent by the test tool, not a real keyboard. Build: 0 warnings, 0 errors. Tests: 151 passed.

| What was wrong | What it does now | Status |
|---|---|---|
| **An entry could save without its category, with no warning**, when Save or Enter came in the same instant the category went in. Found by the combined memory test; the build before the merge did the same. | The entry row takes what the Payee and Category boxes show before it saves. | Seen working: saved with no pause five times (button and Enter), category kept every time. Before the fix it was lost every time with no pause. |
| **A Group schedule changed to Bill or Income dropped its other lines at Save without asking.** The Mac asks first. Found by comparing the two apps' code. | Picking Bill or Income on a Group with more than one filled line asks "Keep only the first line?" with Keep First Line and Cancel, in the Mac's words. Cancel, Esc or clicking away leaves it a Group. After Keep First Line the other lines are only hidden until Save, so picking Group again brings them back. | Seen working: asked, cancelled with Enter and with Esc, asked again by arrow key, Keep First Line, back to Group (lines back), saved as Income with one line. [140](pc-check-screens/140-fix-group-schedule-question.png) [141](pc-check-screens/141-fix-group-question-cancelled.png) [142](pc-check-screens/142-fix-group-kept-first-line.png) [143](pc-check-screens/143-fix-group-lines-back.png) [144](pc-check-screens/144-fix-group-saved-as-income.png) [145](pc-check-screens/145-fix-group-question-by-arrow-key.png) |

- **A fault of my own, found and fixed before the commit:** the first version of the question opened the instant Type changed, and once that happened while the keyboard was moving, Ledger showed "Something went wrong" (in `errors.log` at 15:06:41 on 12/29). The question now opens a moment later. Three more rounds and the arrow keys gave no error.
- **The question is a stock WinUI flyout** beside Type, because the schedule editor is itself a dialog and Windows shows only one dialog at a time.
- **Not tried:** editing an existing saved Group schedule (only a new one), a real keyboard, the light theme.

### Mac features Windows still lacks (read from the code, not tried in either app)

- Appearance: System / Light / Dark. Windows follows Windows.
- A "Check for updates automatically" switch. Windows always checks at launch.
- File > Close File.
- View > Show Deposits in Green (Windows has it in Settings only).
- Folding subcategories in the Categories report, and folding parent categories in Manage.
- Shortcuts for Open File and Settings.
- A "No results" message when the register filter matches nothing (less certain).
- Calendar buttons start on in Windows and off on the Mac (the Mac changed on 12/16).
- Ctrl+K marks cleared only in an open entry; the Mac's Cmd+K works on a selected one.
- The Account menu has no entry commands (New, Transfer, Cleared, Void, Delete); Undo doesn't name the change; Settings is unavailable with no file open; "Restore…" and "Show Reconciled Dates in Sidebar" are worded differently.

### Questions for Chris

24. Which of the Mac features above should Windows get?
25. Ordinary (non-graphics) handles still rise about 3 per closed window (2,126 to 3,170 in ten minutes). It did not show as memory growth. Look into it?

## 12. Mac features added (2026-12-29)

Question 24 answered: Chris picked eight. Built on branch `claude/windows-mac-parity-a62ab3`, one commit each, with the Mac app as the model. Stock Windows controls only; the file format and `core/` are untouched. Build: 0 warnings, 0 errors. Tests: 151 passed (new checks were added inside existing tests). Everything was tried in the Release build on copies (`Parity.ldg`, `ParityBig.ldg`, `Cycle.ldg`), in dark and light. Clicks and keys were sent by the test tool, not a real mouse or keyboard.

| Feature | Commit | Status | Picture |
|---|---|---|---|
| **Settings > Appearance:** System, Light or Dark, in every open window at once, remembered. | `e82abab` | Seen working | [146](pc-check-screens/146-appearance-light.png) |
| **Settings > Check for updates automatically.** Off, Ledger doesn't look when it starts; the button still does. | `0cd71ee` | Seen working: a recording of two launches shows the check made with it on and not made with it off. Nothing was downloaded. | [147](pc-check-screens/147-automatic-update-check-off.png) |
| **File > Close File.** Back to the welcome screen, which the next launch shows too. Asks first about a half-typed entry or an unfinished statement import. | `c0008dd` | Seen working | [148](pc-check-screens/148-close-file-welcome.png) |
| **View > Show Deposits in Green,** in step with Settings. The register changes colour at once and keeps a half-typed entry. | `4eb610a` | Seen working | [149](pc-check-screens/149-green-deposits-menu.png) |
| **Categories report folds.** An arrow on the category and on each subcategory. Starts open. Print and CSV always have every entry, folded or not. | `d386cf0` | Seen working: CSV and print preview both had all 29 entries with everything folded | [150](pc-check-screens/150-categories-report-folded.png) |
| **Manage > Categories folds.** An arrow, or Right and Left on the row. Starts folded, as on the Mac. | `709a5ac` | Seen working, three levels deep | [151](pc-check-screens/151-manage-categories-folded.png) |
| **Register filter says "No Results for …"** when nothing matches. It showed nothing before (checked first). The blank new entry stays. | `0103a1d` | Seen working | [152](pc-check-screens/152-register-no-results.png) |
| **Calendar buttons start off.** Only where no setting was ever saved. | `d20aaa7` | Seen working: off with no saved setting, still on with a saved "on" | [153](pc-check-screens/153-calendar-buttons-off.png) |

- **Chris's calendar buttons stay on.** Ledger saves all its settings together, so his settings file already says "on", and Ledger can't tell a choice from the old starting value. The same goes for anyone who has already run the app. Only new installs start with them off.
- **Not tried:** a real mouse and keyboard (including a double-click on an arrow), high contrast, Windows itself changing theme while Ledger is open, a printed page, a screen reader.

### Found on the way, since fixed: Ledger crashed as it closed

After Manage or Reports had been opened and closed several times, Ledger crashed when it was closed.

**Correction.** This section first said a test build from before the eight features crashed the same way, with a table of "build from before" figures. Those figures were wrong: a mistake in the test script launched the new build every time. The eight features still did not cause it, as the runs below show.

**Cause.** One line added by the memory fix `dcd62aa`, which reset a window's title bar as a Manage, Reports, Reconcile or Import Statement window closed, to give back about 30 graphics handles a window. Each run opened and closed Manage and Reports 18 times each, then closed Ledger, and recorded which copy was running.

| Build | Runs | Crashed on closing |
|---|---|---|
| `cdbef81` (before any memory fix) | 3 | 0 |
| `bf1230f` | 3 | 0 |
| `ee9325c` | 4 | 0 |
| `dcd62aa` (first with the line) | 3 | 3 |
| `2a8b12d` (just before the eight features) | 3 | 3 |
| `2a8b12d` with the line removed | 3 | 0 |
| The review branch with the line removed (the fix) | 4 | 0 |

- **Fixed** by removing the line. Seen: four runs of the same steps closed with nothing in Windows' Application event log. Build 0 warnings and 0 errors, 151 tests pass.
- **What it costs.** The leak the line fixed is back: about 30 graphics handles for every one of those windows closed, until Ledger is quit. Ordinary handles ended these runs near 3,050, against about 2,320 with the line.
- **The white flash.** Chris saw the title bar flash white as these windows closed. The removed line is the likely cause. Chris watched test runs of the fixed build and saw no flash. The test tool can't capture it, so that is the only check.
- **Once it crashed while in use** (16:23:23), after about ten rounds of opening and closing both windows. Likely the same cause, not proven.
- **The public releases** do not have the line. The copy installed on this PC is 0.5.5.
- Ledger's own `errors.log` doesn't record these crashes; Windows' Application event log does. Whether anything can be lost in such a crash was not checked. An entry is saved when you press Save.

### Questions for Chris

26. Look for a safe way to give back the graphics handles of closed windows, now that the crash is fixed by leaving them?
27. Manage > Categories now starts folded each time, as on the Mac. On Windows every subcategory used to show. OK?
28. Should calendar buttons also turn off for people who already have Ledger? That would override anyone who wanted them on.
29. The Mac closes a file with Shift+Cmd+W. Add Ctrl+Shift+W in Windows?
30. Searching All Accounts for something that isn't there says only "Nothing found" at the bottom. The Mac shows the larger "No Results" message. Match it?

## 13. Performance audit (2026-12-29)

Branch `claude/windows-perf-audit-c0bbf3`, cut from this one. Not pushed. Built the way the release is built (Release, self-contained). Measured on a fresh copy of the 20,000-entry file (`Big20k.ldg`) and of a small one (`Click3.ldg`), with a tool that presses each control and counts the processor time Ledger uses until it goes quiet. Clicks and keys were sent by the tool, not a real mouse or keyboard. Every figure is a median: 3 passes before and 2 after on the large file, 2 and 2 on the small one. The full tables are in `ledger-pc-check\logs\perf-audit-baseline.txt`.

**The short answer.** One change, which cuts processor time on the common actions by about a quarter to a half. Memory did not move, and can't by much: almost all of it is Windows' own interface code, not Ledger. 100 times less is not reachable with this framework, and neither is 2 times less.

### What changed

| Commit | Change | Saving |
|---|---|---|
| `a785907` | Long lists keep one screenful of rows ready above and below the ones in view, not two. The register, Manage, Reconcile, search results and report lists. | See the table below. |

Windows' stock list builds rows it isn't showing yet, so scrolling is smooth. A trace showed about 90% of the processor time of an account switch is Windows building rows, and about 10% is Ledger's own code (reading 12,803 entries from the file takes about 0.02 s). With one screenful each way, Page Up and Page Down still land on rows that are already made.

### Before and after, 20,000-entry file

Processor time is how long one processor core worked. "Rows built" is for a register with about 20 rows in view.

| Action | Before | After | Change |
|---|---|---|---|
| Launch to a settled picture | 0.99 s | 0.96 s | same |
| Switch account (second visit on) | 0.41 s | 0.29 s | 28% less |
| Switch account (first visit, Checking) | 0.69 s | 0.55 s | 20% less |
| Dashboard | 0.38 s | 0.41 s | same |
| Settings | 0.14 s | 0.15 s | same |
| Type in the filter, per key | 0.33–0.53 s | 0.20–0.37 s | 20–40% less |
| Clear the filter | 0.36 s | 0.24 s | 33% less |
| Save an entry | 0.41–0.42 s | 0.29–0.39 s | 8–29% less |
| Open an entry (Enter) | 0.11 s | 0.14 s | same |
| Cancel an entry (Esc) | 0.09 s | 0.09 s | same |
| Scroll top to bottom in 20 jumps | 0.86 s | 0.80 s | 7% less |
| 40 Page Downs | 0.55 s | 0.66 s | 20% more |
| Reports: open on Categories | 0.22 s | 0.22 s | same |
| Reports: Balances | 0.11 s | 0.10 s | same |
| Reports: Transactions | 0.44 s | 0.33 s | 25% less |
| Reports: Transactions, change Dates to All | 0.42 s | 0.27 s | 37% less |
| Reports: Summary | 0.63 s | 0.31 s | 50% less |
| Reports: Comparison | 0.48 s | 0.49 s | same |
| Reports: Net Worth | 0.39 s | 0.41 s | same |
| Manage: open on Payees | 0.28 s | 0.27 s | same |
| Manage: Categories | 0.34 s | 0.23 s | 32% less |
| Manage: Scheduled | 0.13 s | 0.12 s | same |
| Reconcile: open the window (1,306 entries) | 1.02 s | 0.78 s | 23% less |
| Reconcile: Mark All | 0.83 s | 0.58 s | 30% less |
| Resize the main window in 60 steps | 1.19 s | 1.13 s | same |
| Idle | 0.02 s in 2 minutes | 0.02–0.03 s in 30 seconds | zero either way: one or two ticks of the clock |
| Rows built | 82 | 52 | |

On the small file the same actions were already quicker and changed less: a save went from 0.37–0.50 s to 0.24–0.35 s, and a switch to Checking from 0.40–0.52 s to 0.29–0.34 s.

"Same" means inside the spread between passes, which is about 0.05 s.

### Memory

| | Before | After |
|---|---|---|
| No file open | 147 MB | 147 MB |
| Small file just opened | 178 MB | 177 MB |
| 20,000-entry file just opened | 186 MB | 186 MB |
| Checking register (12,803 entries) | 198 MB | 203 MB |
| After one pass through every screen, small file | 298 MB | 290 MB |
| After one pass through every screen, large file | 333, 408, 383 MB | 445, 388 MB |
| Reports and Manage opened and closed 16 times each | 306 MB | 298, 300 MB |
| Handles after those 16 rounds | 2,307 | 2,309, 2,311 |
| Graphics (GDI) handles after those 16 rounds | 56 | 56 |

The spread between passes of the same build (333 to 408 MB) is larger than any difference between builds.

**What the memory is made of.**

| | Memory |
|---|---|
| An empty window made with the same Windows toolkit and nothing else | 81 MB |
| A bare window with a menu bar, sidebar, toolbar and a 40-row list, no Ledger in it | 144 MB |
| Ledger with no file open | 147 MB |
| Ledger with the 20,000-entry file open | 186 MB |
| Ledger's own data in memory with that file open and every screen visited | 3.5 MB |

- Ledger with no file is 3 MB above a bare window of the same shape. That is the floor without changing the toolkit.
- The 20,000 entries cost a few MB. A small file opens at 178 MB and the large one at 186 MB.
- The climb from 186 MB to 300–400 MB happens the first time each screen is shown and then stops: three rounds of the main pages gave 266, 262 and 262 MB. It is Windows' interface and graphics code keeping what it built, not a leak. The window-closing fixes (`ee9325c`, `dcd62aa`, `f865589`) still hold.

### Found but not changed

Ranked by what they would save.

| Finding | Measured | Why not |
|---|---|---|
| Keep half a screenful of rows ready, not one | Account switch 0.22 s (0.29 s now); Reconcile opens in 0.52 s (0.78 s now). One pass. | Page Down can land on rows not made yet and may show a gap for a moment. That is a change in looks. Question 31. |
| Build each account page once and keep it | Not measured. About 0.24 s of every switch is building the page, even for a nearly empty account. | The page holds the half-typed entry, the filter and the scroll place. Keeping pages alive is a rewrite of how the main window works, and it would hold more memory. Risk. |
| Save updates the one row, not the whole list | Not measured. A save costs 0.29–0.39 s and re-reads the register. | Running balances below the entry all change, and the code that keeps the place and the cursor after a save was hard-won. Risk. |
| The fade-in when a page changes | The page is readable at about 0.3 s and settled at 0.8 s (section 4). | Stock Windows animation; removing it changes looks. |
| Compile the program ahead of time (ReadyToRun) | Launch 0.88 s (0.99 s now). Memory 190 MB at open (186 now). Download 45 MB larger. One pass. | Small gain, bigger download, and the release build can't be tried from here. Question 32. |
| .NET cleans up more often | End of pass 351 MB (333–408 now). One pass. | Inside the spread. |
| .NET background clean-up off | End of pass 406 MB. One pass. | No gain. |
| The Mica window background | 144 MB with it, 144 MB without, in the bare window | No gain, and it changes looks. |
| Colour lookups make a Windows object each time when Light or Dark is chosen (`Look.Colours`) | Dashboard draws in 0.39 s with the fix and without, 16 draws each | No measurable gain, so left alone. |
| SQLite's cache and page settings in the core | Reading 12,803 entries takes 0.02 s | Nothing to gain. `core/` is untouched, so the Mac is not affected. |

### Not verified

- A real mouse and keyboard, including wheel and scroll-bar scrolling in the register. The tool scrolls through the accessibility interface.
- Print preview's own time. It opened in the passes but only the memory with it open was read (336 MB before, 360 MB after, inside the spread).
- Import Statement, and the Categories report with a category chosen: the tool couldn't drive them, so neither has figures.
- Sessions longer than one pass (about 5 minutes) or a 16-round soak.
- The installed build. These are builds made here in the same way.
- Light theme, high contrast, an ARM PC, a slower PC. This one has 8 fast cores.
- The crash on closing (section 12) did not happen in any of about 25 runs, three of them after 32 windows had been opened and closed. Windows' Application log was checked after each.

### Questions for Chris

31. Keep even fewer rows ready? Account switches get about a quarter faster again, but Page Down may show a gap for a moment before rows appear.
32. Compile ahead of time for a launch about 0.1 s faster and a 45 MB larger download?
