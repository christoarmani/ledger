# Milestone 2 — Windows app (detailed plan)

Status: **approved by Chris 2026-12-01.** Step 1 (shell, file open, first run) done 2026-12-01. Step 2 (register) done 2026-12-01. Step 3 (split editor, Transfer Money) done 2026-12-02. Step 4 (reconcile) done 2026-12-02. Step 5 (Scheduled) done 2026-12-02. Look fixes (5a) done 2026-12-02. Step 6 (Payees and Categories) done 2026-12-02. Step 7 (Search) done 2026-12-02. Step 8 (Backup settings) done 2026-12-02. Step 9 (import, CSV export) done 2026-12-02. Step 10 (Velopack and release) done 2026-12-02, 0.1.0 to 0.1.3 published; installed on Chris's PC and updated there from 0.1.2 to 0.1.3, a clean user account still to be checked.
Source of truth: `docs/SPEC.md`, `docs/wireframes.html` (screen numbers below are the wireframe numbers), `docs/API.md`.
Same workflow rules as Milestone 1 (direct to `main`, one commit per step, stage files by name, the real-data rule, ponytail
for code, code-review before meaningful commits). Commit only when Chris asks.

## Before step 1 (gates from the Milestone 1 plan)

| Gate | State |
|---|---|
| C# bindings spike and step 10 C# scenario (`spikes\csharp\run.ps1`) | **Passed 2026-12-01** on this PC (`docs/BINDINGS.md`) |
| Step 6 real-data check (Chris's and Dad's exports) | Chris's export imports in the Windows app (Chris, 2026-12-02); its unmatched transfers haven't been looked at. Dad's is open: about 2026-12-09 at the earliest |
| Step 6 speed check: register query on the largest real account ≤ 100 ms, else paging first | Open — comes with step 6 |
| `v0.1.0-core` tag | Open — after step 6 and the Windows check |
| CI pushed (`gh auth refresh -h github.com -s workflow`) | Done: `ci.yml` is in the repo and passes on `main` (2026-12-02) |

Steps 1–3 below use invented data only, so they can start before step 6 closes. Step 9 (import wizard) and step 11 (Dad's PC)
must wait for step 6. If step 6 changes the core API, the app follows; the binding layer is regenerated, never hand-edited.

## Tech choices (fixed here)

- **WinUI 3 / Windows App SDK 2.7, .NET 10, C#** (.NET 10 instead of 8: .NET 8 support ended 10 Nov 2026; Chris chose 10 on 2026-12-01), unpackaged (`WindowsPackageType=None`, self-contained Windows App SDK)
  so Velopack can install it per user with no MSIX/Store. x64 build; add arm64 only if Dad's PC needs it.
- **Bindings:** `uniffi-bindgen-cs` (pinned in `docs/BINDINGS.md`) run by a script `windows/gen-bindings.ps1` that builds
  `ledger_core.dll` and writes the generated `.cs` into `windows/LedgerKit/Generated/` (gitignored, regenerated on
  every build so it can never drift from the core). `LedgerKit.csproj` runs it before each build and copies the DLL.
- **Structure:** `windows/Ledger.slnx` with `LedgerKit/` (class library: generated bindings plus UI-free logic such as
  `Format`, `Prefs`, `SyncedFolders`), `Ledger/` (the WinUI app) and `Ledger.Tests/` (xUnit against `LedgerKit` and a
  temp `.ldg`). The generated types are `internal`, so `LedgerKit` grants `InternalsVisibleTo` to the app and the tests.
  Step 1's shell is plain code-behind; `CommunityToolkit.Mvvm` is added only if the register (step 2) needs it.
  No DI container: `MainWindow` owns the open `LedgerFile`.
- **Money and dates in the UI:** one small `Format` class: cents ↔ `"1,234.56"` / `"(12.00)"` parsing that matches the core's
  rules, and `"YYYY-MM-DD"` ↔ M/D/YYYY. No `double`/`decimal` money anywhere in the app; amounts stay `long` cents.
- **Errors:** one `ErrorPresenter` turns `LedgerException` into ContentDialogs: `Invalid` shows its message,
  `Reconciled` shows the SPEC wording and retries with `allowReconciled: true` on OK, `AlreadyOpen` shows
  "This file is already open", `TooNew`, `Db`, `Io` show a plain message.
- **Per-computer preferences** (last file, text size, window size) in `%LOCALAPPDATA%\Ledger\settings.json`, not in the
  `.ldg`. File-level settings (backup folder, payee auto-delete) use `setting`/`set_setting`.

## Steps

Each step ends with: it builds, `dotnet test windows` passes, Chris has seen it run on this PC, then one commit.

### 1. Shell, file open, first run (screens 2, 13)
- `MainWindow`: title bar "Ledger — Dad.ldg", `MenuBar` (File: New, Open, Import from Quicken, Back Up Now, Restore,
  Export CSV, Exit; Edit: Undo; View: Text Size; Help: About), `NavigationView` left pane with Settings at the bottom.
- Sidebar: accounts grouped Spending (checking, cash) / Savings / Credit with ending balance, "Reconciled M/D/YYYY"
  under each, then Scheduled, Payees, Categories, then the backup line. Drag to reorder (`reorder_accounts`), context
  menu Rename / Close account / New account, "Show closed accounts" toggle.
- First run (13) when there is no last file; otherwise reopen it. Missing last file → first run with a note.
- New files default to `%USERPROFILE%\Ledger\`. Synced-folder warning when the chosen path is under OneDrive
  (`%OneDrive%`, `%OneDriveConsumer%`, `%OneDriveCommercial%`), iCloud Drive or Dropbox (`%USERPROFILE%\Dropbox`, or
  Dropbox's `info.json`).
- Single instance: `AppInstance.FindOrRegisterForKey`; a second launch activates the first window. `AlreadyOpen` from
  the core (another user or app) shows the message.
- At launch and when the date changes (a 1-minute `DispatcherTimer` comparing `DateOnly.Today`):
  `run_due_schedules`, `daily_backup_if_due`, `apply_payee_auto_delete`, then refresh.
- Edit → Undo (`Ctrl+Z` outside text fields) calls `undo()` and refreshes; disabled when `can_undo()` is false.
**Verify:** create, close, reopen a file; second launch activates the first; OneDrive path warns; undo after a rename.

### 2. Register (screen 2) — the biggest step
- Stock `ListView` with a two-line `DataTemplate` (line 1: Date · Chk # · Payee · Payment · Clr · Deposit · Balance;
  line 2: Category or `--Split--` or `[Account]` · Memo). UI virtualization on; opens scrolled to the bottom on a blank row.
- Only the row being edited swaps to an edit template (TextBoxes, an `AutoSuggestBox` for payee and for category, Save
  button). Tab / Shift-Tab order Date → Chk # → Payee → Payment → Deposit → Category → Memo; Enter saves and opens a
  new blank row; Esc cancels. Date field: `+` / `-` one day, `T` today. Chk # suggests `next_check_number`.
- Picking a payee fills memorized amount and category (`payee_defaults`) and jumps to Payment.
- Clr click cycles blank → c → R via `set_cleared` (R asks first).
- Context menu: Delete, Void/Un-void, Go to other side (transfers). Reconciled guard through `ErrorPresenter`.
- In-register filter from the toolbar Search box (client-side filter on the loaded rows).
- View → Text Size (Small / Medium / Large) as a resource scale on the register and lists; saved per computer.
- **Performance check first:** before building the editing, load an invented 50,000-row file (made by a test helper)
  and measure open-to-bottom time and scroll smoothness. If it is poor, stop and tell Chris (options: paging in the
  core, or `ItemsRepeater`).
**Verify:** keyboard walk-through on invented data; void shows 0.00 VOID; edit of a reconciled amount asks; xUnit tests
for `Format` parsing and the row view model.

**Done (2026-12-01).** Follows the Mac register (`mac/Ledger/Register.swift`): stock `ListView`, read rows as plain
text, one edit row swapped in place, a blank new row at the bottom, Enter saves and opens the next blank row (the
register returns to the bottom after a save, as on the Mac), Esc cancels. Amounts use the core's `parse_money`.
- 50,000-row check (`windows/tools/make-demo.cs`, invented data): the core's `register()` takes 125–146 ms on this
  PC (over the 100 ms line, but real files are smaller; step 6 measures them). Open to the bottom with the list
  built: 452 ms in a Debug build. Scrolling is smooth. Not a blocker.
- Ctrl+Z inside a text field is the field's own undo, except on the blank new row with nothing typed, where it is
  Edit → Undo (the blank row has the cursor most of the time).
- A void shows "VOID" before the payee with both amount columns empty, as on the Mac.
- Text Size scales the register's fonts and column widths and rebuilds it.
- Tests cover date parsing and `parse_money`; the row logic lives in `AccountView` and was checked by hand.

### 3. Split editor and Transfer Money (screens 3, 4)
- Split editor as a ContentDialog: Category · Memo · Amount lines, `[Account]` allowed, Total and Remaining, Done only
  at 0.00, Cancel leaves the row unchanged.
- Transfer Money dialog: From (defaults to the account on screen), To, Amount, Date, Memo → `transfer_money`.
**Verify:** split with a transfer line creates the other side; editing the other side of a split transfer shows the
core's `Invalid` message.

**Done (2026-12-02).** Follows `mac/Ledger/SplitEditor.swift`: a Split… button on the edit row's second line opens the
editor; lines are typed in the entry's direction, a blank line is always added at the end, Done is enabled only at
Remaining 0.00, Cancel leaves the row unchanged. Several lines make the row `--Split--` with its amount and category
locked; one line makes it a normal entry again. Transfer Money is the register toolbar button (enabled with two or more
open accounts); From defaults to the account on screen, Date to today.
- The register now loads the core's `register_lines` (flat rows, as on the Mac) and fetches the full entry only for the
  row being edited.
- The core lets the other side of a split transfer change its own amount, date, payee and memo (the split line follows).
  It refuses (`Invalid`, "This is part of a split transfer…") only a change to another category or account, or a split.
  Checked in the app and in `CoreTests.SplitsAndTransfers`.
- Fixed in passing: positive balances were invisible (a null `Foreground`); step 2's demo account was all negative.
- "Go to other side" (step 2's context menu) is not built; the Mac doesn't have it either.

### 4. Reconcile (screens 5, 6)
- Details dialog → `start_reconcile`; prior balance prefilled; optional service charge / interest with date and
  category. Update Balance… → `update_balance`.
- Ticking page replaces the register: two columns from `reconcile_items`, Mark All, live Cleared / Statement / Difference
  from `reconcile_status`, Cancel (`cancel_reconcile`), Finish Later (just leave), Done (`finish_reconcile`, offering the
  adjustment when the difference isn't 0.00). Resume via `reconcile_session` when Reconcile is pressed again.
**Verify:** reconcile to zero, Finish Later and resume, Cancel, adjustment, credit card.

**Done (2026-12-02).** Follows `mac/Ledger/Reconcile.swift`. The register toolbar's Reconcile button opens the details
dialog (prior balance prefilled from the reconciled entries; service charge / interest with date, defaulting to the
statement date, and category; Update Balance… switches the same dialog to Date + Balance). Continue replaces the register
with the ticking page; Cancel, Finish Later and Done put the register back. The Mac opens the ticking page in its own
window instead; the behaviour is the same.
- Checked in the app on invented entries: Wallet reconciled to zero with a 1.00 service charge, after a Finish Later and
  resume; a second reconcile finished with a −3.75 Balance Adjustment; Visa (credit card) ticked, cancelled (the tick
  came off), then reconciled to zero; Update Balance added a 5.00 adjustment. `CoreTests.Reconcile` covers the same calls.
- The ticking list shows every unreconciled entry, including ones after the statement date (as on the Mac); Mark All
  ticks only up to the statement date. The service charge / interest entries start ticked; Cancel removes them.
- Debug builds now log unhandled exceptions to `%TEMP%\ledger-debug.log`.

### 5. Scheduled (screens 7, 8, 9)
- This Month with month arrows and totals; All with New Schedule; editor ContentDialog (Bill / Income one line,
  Group several). Double-click jumps to the register entry (`register_position`).
**Verify:** create a monthly group of 13 transfers, run, see them in This Month and in both registers.

**Done (2026-12-02).** Follows `mac/Ledger/Scheduled.swift`. This Month lists every entry of a group on its own row, as
the Mac and the core do (the wireframe shows one "Monthly transfers (13)" row). Double-click on This Month opens the
register at that entry; the register loads whole and the entry is found by id, so `register_position` isn't needed.
A closed account is listed in the sidebar after a jump to it. Double-click on All opens the editor. A schedule due today
or earlier is entered as soon as it is saved. Editing keeps each line's check number and memos, and the day of the month
the schedule is anchored to unless Next due changes. The footers were made opaque here,
because a half-scrolled last row could draw over the totals; 5a replaced that with a clip.

**Changed (Chris, 2026-12-02):** the page opens on All. On both tabs double-click edits the schedule and right-click has Go to
Transaction (on All, the entry it made last).

### 5a. Look fixes (asked for by Chris before step 6)
- Zebra striping in the register, Reconcile and Scheduled lists.
- Mica like Windows Settings, showing through the title bar, menu bar and sidebar.
- Title bar that follows the app theme.

**Done (2026-12-02).** The white strip was the standard title bar, which stays light unless the app says otherwise. The
window now has the stock `MicaBackdrop` and `TitleBar` control. `Rows.Setup` (`RegisterItems.cs`) sets each list's text
size and stripes. The stripe (`RowStripeBrush` in `App.xaml`, none in high contrast) is painted on the row template's
root, because the stock `ListViewItem` never paints its own Background. `Rows.Setup` also clips each list at its wrapper
Grid, which keeps rows off the footers, so the footers have no fill. New lists (steps 6 and 7) should use `Rows.Setup`.

### 6. Payees and Categories (screens 10, 11)
- Payees: search, Edit, Merge/Rename, Delete, auto-delete Off/12/18/24 (`payees.auto_delete_months`).
- Categories: tree shown by indent, search, All/Income/Expense filter, New Category, edit, Hide, Delete asking for a
  replacement when in use.

Built 2026-12-02: both pages follow the Mac (M3.7, M3.8) and use the 5a look. Differences from the plan and wireframes:
- Auto-delete runs only when a time is picked on the Payees page, as on the Mac. The step 1 launch job was removed.
  Decided 2026-12-04: keep it one-time, as a "Delete Unused Payees…" action with a period (built on the Mac; Windows to follow).
- The auto-delete choice is a menu button, not segments. Edit and Delete are toolbar buttons on Categories too.
- The category outline can't be collapsed (the Mac's can).

Matches core schema 2 (`e2f8b10`): a payee can remember an `[Account]`, and register autofill fills it in.

### 7. Search (screen 12)
- Toolbar Search with This account / All accounts; All shows the results list in the main area; double-click jumps.

Built 2026-12-02: follows the Mac (M3.8). This Account / All Accounts shows beside the register's search box while it has
text. All Accounts swaps the register for the results (newest first, at most 1,000); double-click or Enter opens the entry
in its register. The two match differently, as on the Mac: This Account also looks at categories and at parts of amounts
and check numbers; All Accounts (the core's `search`) needs the whole amount or Chk #, and also looks at split memos.
About 50 ms on the demo file.

### 8. Backup settings (screen 15) and the backup indicator
- Settings page: daily switch, folder picker, Back Up Now (save dialog), Restore… (explains the before-restore copy).
- Sidebar warning from `backup_status`, only when backups need attention (see SPEC).

Built 2026-12-02 (`SettingsView`, File menu): follows the Mac (M3.9), plus the wireframe's daily switch. The core backs up daily
whenever `backup.folder` is set, so off clears the folder; turning it on again on the same visit uses that folder, otherwise it
asks for one. A newly set folder is backed up to at once, even if another folder had today's backup (the app clears
`backup.last_auto_date`), so a problem shows straight away. The page is laid out in cards like Windows 11 Settings (Chris, 2026-12-02); 10a added the other groups. It says Last automatic backup, because the core doesn't record
Back Up Now. The sidebar warning shows the last date and the reason. After a restore, due schedules are entered again.

### 9. Import wizard and CSV export (screens 14, 16) — after step 6
- Import: pick QIF, pick the new `.ldg` path (synced-folder warning), run `import_qif`, then the balance check table;
  Done only when every account matches to the cent; accounts not imported listed below. Then the closed-accounts tick list.
- Export CSV dialog → system save dialog → `export_csv`.
**Verify:** with Chris's real export from `private/` — the agent only runs the app; Chris reads the screen.

Built 2026-12-02 (`ImportCheck.cs`, `MainWindow`): File menu and first run. The import runs behind a progress dialog; the new file
replaces the open one only after the balance check. Cancel deletes the new file, and asks first once a balance has been typed.
The window can't be closed during an import. The closed-accounts list can be skipped. Export CSV starts with this year and all
accounts; cancelling the save dialog or a failed save goes back to the form. Checked on the invented fixture, and Chris
has imported his real QIF export with it (confirmed 2026-12-02).

### 10. Velopack and release
- `vpk pack` in a GitHub Actions workflow on tag `win-v*`, publishing to GitHub Releases; the app checks for updates at
  launch (`UpdateManager` with `GithubSource`) and offers to restart. Unsigned ("unknown publisher" accepted per SPEC).
- Needs the CI `workflow` permission from Milestone 1.

Built 2026-12-02 (`Program.cs`, `MainWindow`, `.github/workflows/windows-release.yml`): a bar under the menu says a new version is
ready, with Restart Now, which asks about a half-typed entry first. Closing the bar leaves it for the next launch; updates are
never applied without the click. Only a copy made by the installer checks. The pack id is `LedgerApp`, because Velopack owns and
deletes `%LOCALAPPDATA%\<id>` and the preferences are in `%LOCALAPPDATA%\Ledger`. The workflow packs the build output, because
`dotnet publish` leaves out the `.xbf` and `.pri` files. Checked on Chris's PC with a separately named test build and a local
feed: install 0.0.1, update to 0.0.2, uninstall.

Help → Check for Updates… (2026-12-02, first in 0.1.2) checks by hand; since 10a the result is in Settings → About. It says when there's nothing newer, when the check
failed, and when the copy wasn't installed. Checked with the same separately named test build.

**Released (2026-12-02):** `win-v0.1.0` (commit `b758e11`), after a dry run of the workflow. `win-v0.1.1` has the same Windows code and is
for testing the update. The hand-copied install is deleted. Claude ran the published installer from the Claude desktop app, and
Windows redirected it into that app's private storage (`AppData\Local\Packages\Claude_…\LocalCache`), so it doesn't count as an
install. Restart Now did take that copy from 0.1.0 to 0.1.1 from GitHub. `win-v0.1.2` adds Check for Updates; Chris installed it
from a browser download and it is in the real `%LOCALAPPDATA%\LedgerApp`, with the Start menu and desktop shortcuts pointing there. Windows showed
the expected unknown-publisher warning.

`win-v0.1.3` (2026-12-03, commit `4d1ac2a`): step 10a, one line above Scheduled, the register's scroll bar, Page Up, Page Down,
Ctrl+Home and Ctrl+End from the entry row, and an installer set to make only a Start menu shortcut. Chris updated the real install
to it from inside the app (confirmed 2026-12-03), so the 0.1.3 Setup.exe hasn't been run. Still to check: a clean user account,
and there that Setup.exe leaves no desktop icon.
Best done before step 11, where Dad will probably see the same warning.

### 10a. Settings page and messages (asked for by Chris)
Built 2026-12-03 on `ui/settings-and-feedback`; the rules are in SPEC (Settings, Messages). The sidebar is unchanged.
- `SettingsView` has Display, Lists, Backup, This file and About. It calls the same `MainWindow` methods as the menus.
- `Notice` in `Dialogs.cs` is the bar, and the only one for messages (the update bar is separate). `Notice.Deleted` must come after the page's refresh, because any refresh takes an Undo away.
- Deleting a category asks only when it is in use. Delete Schedule works the same in the editor and on the page: at once, with Undo.
- `Dialogs.Error` takes a title that says what failed. New Account and Rename Account now show mistakes in the form.
- Column headings changed to sentence case ("Last used", "Next due", "Pay to/receive from").

### 10b. Review steps 5 and 6
**Step 5 (2026-12-03):** every way of leaving a half-typed entry asks first, through `MayClose` (`MayLeave` in the window, `MayReload` in
the register). The split editor counts as half-typed while it is open. Not covered: Windows sign-out or restart, which the app agrees
to without asking.

**Step 6 (2026-12-03):** `App.xaml.cs` handles unexpected errors in every build (`ErrorLog` and `ErrorGate` in `LedgerKit`), instead of
the Debug-only log from step 4. Async handlers' errors never reach `UnhandledException`, so `UiContext` in `Program.cs` catches them.
An error thrown straight into a `DispatcherQueue` callback or timer, before the window is up, on another thread, or inside Windows' own code still closes the app.

### 11. Dad's PC
- Install alongside Quicken, import Dad's export (step 6 already passed on it), enter the ~12 schedules, run side by side
  for a few weeks, compare balances account by account, then retire Quicken. No second import.

## Risks
- `ListView` editing with a two-line template and full keyboard control is the hardest part; step 2 starts with the
  50,000-row check and a keyboard prototype before the rest of the register.
- Unpackaged WinUI 3 plus Velopack: confirm in step 1 that an unpackaged self-contained build runs on a clean user
  account, so step 10 has no surprises.
- Core API changes from step 6 regenerate the bindings; any name changes surface as build errors, which is the intent.
- When `windows/` exists, `spikes/` is deleted (Milestone 1 step 10). Done 2026-12-04.
