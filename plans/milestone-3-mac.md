# Milestone 3 — Mac app (detailed plan)

Written 2026-12-01, after the register prototype (`mac/RegisterPrototype/FINDINGS.md`). Replaces the outline in
`ledger-build-plan.md`. The workflow rules in that plan apply to every step here (direct to `main`, commit as
christoarmani, stage by name, no real data in git or chat, invariants).

Mac-specific rules for every step:
- Load `ponytail:ponytail` for non-visual code; `swiftui-native-check`, `swiftui-reuse-and-match` and
  `native-first-swiftui` for every UI change. `code-review` before each step's commit; `security-review` for M3.1
  (file opening), M3.9 (backup/restore) and M3.10 (export, updates).
- **Anything not on the "approved bespoke" list below stops for Chris's OK first**, with the closest native option.
- A step is done only when it is seen working in the running app, with screenshots of each screen it adds (light
  and dark), on an invented file — never Chris's real file.
- Wireframe numbers refer to `docs/wireframes.html`. Windows-only screens (2) are skipped.

## Approved bespoke (so far)
- Register: AppKit `NSTableView` in an `NSViewRepresentable`, SwiftUI rows in `NSHostingView` (Chris, 2026-12-01,
  after the List failed to open at the bottom: 6 s at 6,000 rows).
- Register row: hand-built two-line row, plain text, only the edited row swaps to fields (Chris, "Custom List row").
- Date field keys + / − / T (SPEC).

## Needs Chris's OK when reached (native option in brackets)
- ~~Text Size~~ — system text styles callout/body/title3 + `.controlSize`; register widths/heights scale with the style (Chris, 2026-12-02).
- ~~Clr column~~ — stock `Picker` menu in the edit row (Chris, 2026-12-01).
- ~~Payee suggestions~~ — inline completion in a stock `TextField`: leaving Payee completes to the first memorized match and fills amount + category (Chris, 2026-12-01).
- ~~Reconcile tick columns~~ — two stock `Table`s side by side, ticking window opened from the register (Chris, 2026-12-01). One Mark All for both columns (the core marks all at once).
- ~~Backup warning~~ — stock `Label` in the sidebar's bottom `.safeAreaInset`, only when there's a problem; no StatusDot (Chris, 2026-12-02).

## Steps

### M3.0 Project and bindings
- Xcode project `mac/Ledger.xcodeproj`, app target `Ledger`, macOS 14, bundle id `com.christoarmani.ledger`,
  team 4Z4N8C379F, hardened runtime, App Sandbox off for now (user-picked files anywhere, NAS backups); revisit
  before release.
- `mac/build-core.sh`: `cargo build --release` for `aarch64-apple-darwin` and `x86_64-apple-darwin`, `lipo` into
  one static lib, run `uniffi-bindgen` to `mac/Generated/` (Swift + header + modulemap). A Run Script build phase
  calls it; `Generated/` is gitignored.
- Verify: the app launches and shows `core_version()`; a Release build runs on both architectures (`lipo -info`).

### M3.1 Open, create, first run (wireframe 13)
- `LedgerFile` is owned by one `@Observable @MainActor AppModel`; core calls run on a background actor
  (`swift-concurrency-6-2`), results published on the main actor.
- First run: Import from Quicken / Create new file / Open existing file. Default folder `~/Ledger`; warn when inside
  iCloud Drive, OneDrive or Dropbox. Last file remembered in `UserDefaults` (per computer, not in the `.ldg`).
- `AlreadyOpen` and `TooNew` shown as alerts with the core's message.
- Single window (`Window` scene, not `WindowGroup`) so a second window can't open the same file.
- Verify: create, quit, relaunch reopens it; open the same file from a second copy of the app → "already open".

### M3.2 Main window shell (wireframe 1)
- `NavigationSplitView`: sidebar `List(.sidebar)` grouped Spending / Savings / Credit, ending balance and last
  reconcile date per row, drag to reorder (`reorder_accounts`), Show Closed toggle. New Account sheet.
- Toolbar: Reconcile, Transfer Money, Scheduled, Search. Menus in the system menu bar: File (New, Open, Import,
  Back Up Now, Restore, Export CSV), Edit (Undo bound to `undo()`/`can_undo()`), View (Text Size).
- Verify: accounts from the sample fixture import show with the fixture's balances (docs/QIF.md).

### M3.3 Register (wireframe 1)
- Move the prototype's `RegisterTable` + rows into the app, fed by `register(account)`; the prototype stays as is
  for reference and is deleted at the end of M3.
- Edit row: Date · Chk # · Payee · Payment · Deposit · Category · Memo, Tab order per SPEC, Enter saves and opens
  a new row, Esc cancels. Payee pick fills `payee_defaults` and jumps to Payment. Chk # suggests
  `next_check_number`. Category field accepts `[Account]` for transfers.
- Reconciled guard: on `Reconciled`, confirmation dialog with the core's text, retry with `allow_reconciled`.
- Void and Delete from the row's context menu; in-register filter via `.searchable`.
- Fix from the prototype: Date column 84 → about 90 pt in edit mode.
- Verify: the prototype checks again on the real app (open at the bottom < 100 ms at 30,000 rows, Tab/Enter/Esc,
  +/−/T now checked too), plus add/edit/transfer/void/undo round trips.

### M3.4 Split editor (3) and Transfer Money (4)
- Sheets (`SheetWidth.large` / `.small`). Split: `Table` of Category · Memo · Amount, Remaining, Done only at 0.00.
- Verify: a 3-line split with a transfer line shows in both registers; Cancel leaves it unchanged.

### M3.5 Reconcile (5, 6)
- Step 1 sheet (grouped `Form`); step 2 window with the tick columns, Mark All, Finish Later, totals; adjustment
  offer on Done with a difference; Update Balance.
- Verify: reconcile the fixture's checking account to zero; Finish Later then resume; Cancel restores ticks.

### M3.6 Scheduled (7, 8, 9) — done 2026-12-01
- Built: Scheduled row in the sidebar; This Month shows each entry's payee in Name (entries don't carry the schedule name); double-click opens that entry's account (not scrolled to the row); a schedule saved with a past due date is entered right away.
- This Month / All tabs (`Picker(.segmented)`), month arrows, schedule editor sheet incl. Group lines.
- `run_due_schedules` at launch and on `NSCalendarDayChanged`.
- Verify: a monthly schedule dated last month is entered at launch; the day-change path with a faked date.

### M3.7 Payees (10) and Categories (11) — done 2026-12-02
- Built: Payees and Categories rows in the sidebar; categories as a stock outline `Table` (children) instead of indented rows; delete asks for a replacement only after the core says the category is in use.
- `Table` + `.searchable`; Edit/Delete/Merge sheets; auto-delete setting; category type filter, 3-level limit,
  delete with replacement.
- Verify: merge two payees; delete an in-use category with a replacement.

### M3.8 Search across accounts (12) — done 2026-12-02
- Built: the register's search field has This Account / All Accounts scopes (stock `.searchScopes`); All Accounts swaps the register for a results `Table`; double-click opens the account with the entry selected.
- `search(query, nil)` results in a `Table`; double-click jumps via `register_position`.

### M3.9 Import check (14), Backup settings (15), Restore — done 2026-12-02
- Built: Import from first run; balance check before the file is kept (Cancel deletes the new file); Settings pane; File > Back Up Now / Restore from Backup. Sidebar backup warning built in M3.10.
- Import balances are a Grid of fields, not a Table: one click, Tab moves down (2026-12-02).
- Import: pick a QIF, show the per-account table with a box to type Quicken's balance; Done only when all match.
- Backup: `Settings {}` scene page (folder picker, last backup, status); `daily_backup_if_due` at launch and on day
  change; Back Up Now save panel; Restore with a confirmation.
- Verify on the invented fixture only: import matches docs/QIF.md; backup to a folder, unplug (missing folder) →
  warning after 3 days (faked date); restore and undo the restore via the before-restore copy.

### M3.10 Export CSV (16), Text Size, updates, release
- Done 2026-12-02: Export CSV, Text Size, sidebar backup warning, Sparkle 2.10.1 ("Check for Updates…", check on every launch), release workflow `.github/workflows/mac-release.yml`.
- Releases are **un-notarized** (ad-hoc signed, hardened runtime off in CI) until there's a paid Apple account, which is on hold (Chris, 2026-12-02). First download needs Open Anyway. Sparkle's EdDSA key verifies updates.
- The appcast is an asset of the fixed release `mac-appcast`, so Windows releases can't displace it.
- Verified with a throwaway key and local feed: an ad-hoc 0.1.0 found, installed and relaunched into 0.1.1. Release workflow dry run passed on GitHub 2026-12-02 (run 46884951085, `xcode-27` runner with Xcode 27.2; Xcode 26.6's compiler crashes on the Release build). Open: the first real `mac-v*` tag (ask Chris first), which also creates the feed, and notarization.
- Export sheet: account or all, date range, save panel → `export_csv`.
- Sparkle 2 via SPM, appcast on GitHub Releases, EdDSA key kept out of git (Keychain + GitHub secret).
- GitHub Actions workflow for a `mac-v*` tag: build, sign, notarize, zip, appcast. The `workflow` token
  scope is in place; Developer ID secrets are on hold (no paid account yet).
- Verify: a notarized build installs, launches, and finds a test update.

### M3.11 Reconcile changes from Windows — to do
Chris asked for these while using the Windows app (2026-12-02). They are built there (`c639076`) and the rules are in the
shared core, so the Mac needs only its side in `mac/Ledger/Reconcile.swift`. `windows/Ledger/ReconcileStart.cs` and
`ReconcileView.xaml.cs` show the finished behavior.
- [ ] Build first: the Mac app hasn't been built with this core yet. `ReconcileSession` has two new fields, `serviceCharge` and
  `interest`.
- [ ] **Interest earned above Service charge** in the details sheet. Interest is the one he usually has.
- [ ] **Suggested statement date:** start from `suggestedStatementDate(accountId:today:)`, not today. Update Balance… goes back
  to today if the date wasn't changed.
- [ ] **Interest and service charge dates follow the statement date:** an empty date shows the statement date as its prompt and
  means that date (the Mac already treats empty that way; only the prompt is new). When reopening, leave the date empty if it
  equals the statement date, so it follows a correction.
- [ ] **Remembered categories:** fill both Category fields from `statementCategories(accountId:)`. With no amount they are ignored.
- [ ] **Statement Details… button** beside Mark All in the ticking window: reopens the details sheet filled from
  `reconcileSession`, with Save and Cancel and no Update Balance…, and saves with `updateReconcile`. Ticks are kept.
- [ ] Look at the tick tables' Date column: Windows now right-aligns it so the years line up. The Mac already has equal-width
  digits (`.monospacedDigit()`). Ask Chris if he wants the alignment here too.
- Not needed on the Mac: the main button on the right in dialogs (already so), narrower tick columns (already so), and the
  Windows sidebar button and minimum window size.
- Verify: reconcile an invented account with interest, correct the date and ending balance midway (ticks stay, the interest
  entry moves), finish, then start again: next month's date and the same category are filled in.
- When done, remove "the Mac is still to do" from the Reconcile section of `docs/SPEC.md`.

### M3.12 Scheduled changes from Windows — to do
Chris asked for these while using the Windows app (2026-12-02). `windows/Ledger/ScheduledView.xaml.cs` and
`ScheduleEditor.cs` show the finished behavior; the Mac side is `mac/Ledger/Scheduled.swift`.
- [ ] Open on All. Double-click on This Month edits the schedule that made the entry (`scheduleOf(txn:)`); it jumped to the register before.
- [ ] Right-click on both tabs: Edit and Go to Transaction. On All it uses `scheduleLastEntries(id:)` (a Group lists its entries; off when
  there are none).
- [ ] Right-click on All also has Delete, which asks like the editor's. New Schedule is the main button.
- [ ] All has Status (Active or Paused; Next Due always shows the date), Pay To/Receive From (`PayeeOf`) and Method, and Payment and Deposit in place of the signed Amount (a Group by its total). Dates on both tabs are right-aligned.
- [ ] Paused schedules are greyed out on All, like reconciled entries in the register.
- [ ] This Month has Status (Received for a deposit, else Paid), Pay To/Receive From (was Name), Type and Method, in the Windows column order.
- [ ] The month between the arrows opens a picker: year arrows and twelve months; picking one goes there.
- [ ] Editor: one label per field, with 0.00 as the only prompt (Amount).
- [ ] Editor: Pay To/Receive From (was Payee) and the category arrow.
- [ ] Every category and payee box, the schedule dialog's payee included, completes like Quicken (SPEC, "Category and payee boxes complete"): list order and rules in `LedgerKit/Suggestions.cs`, the box in `Typeahead.cs`. Enter completes a category before it saves. Merge/Rename only lists.
- When done, remove "the Mac is still to do" from the Scheduled section of `docs/SPEC.md`.

### M3.13 Closing a changed entry, from Windows — to do
Chris asked for this while using the Windows app (2026-12-02). See `MayClose` in `windows/Ledger/AccountView.xaml.cs`.
- [ ] Esc, or double-clicking another entry, closes the one being edited. If it was changed (or the new row is half-typed), ask
  Save / Don't Save / Cancel first.
- [ ] Check that tabbing through Payee on a saved entry never replaces a payee that wasn't retyped.
- When done, remove "the Mac is still to do" from the keyboard line of `docs/SPEC.md`.

### M3.14 Categories and Payees right-click, from Windows — to do
Chris asked for this while using the Windows app (2026-12-02). The Mac side is `CategoriesView` and `PayeesView` in `mac/Ledger/PayeesCategories.swift`.
- [ ] Right-click a category: Edit and Delete (the same dialogs as the buttons).
- [ ] Then no Edit or Delete button at the top, only search and New Category (the main button).
- [ ] Hidden categories are greyed out, all but the tick box.
- [ ] Payees: Last Used is right-aligned.
- [ ] Right-click a payee: Edit, Merge/Rename and Delete. Then only search at the top.
- [ ] Merge/Rename: the box suggests other payees, and the note and button say Merge or Rename (`Merge` in
  `windows/Ledger/PayeesView.xaml.cs`). Another payee's name in other capitals merges too.
- [ ] Possible Merges at the top lists payees that look alike (rules and tests: `windows/LedgerKit/PayeeMatch.cs`); picking a pair
  opens Merge/Rename filled in.
- [ ] Category in the register, the Reconcile details and Edit payee: typed, or picked from a drop-down without hidden categories,
  closed accounts or the register's own account. No transfers in Reconcile (`windows/Ledger/CategoryArrow.cs`).
- When done, remove "the Mac is still to do" from the Categories and Memorized payees sections of `docs/SPEC.md`.

### M3.15 Date format, from Windows — to do
Chris asked for this while using the Windows app (2026-12-02). See `Format` in `windows/LedgerKit/Format.cs` and `DateFormat_Click` in `windows/Ledger/MainWindow.xaml.cs`.
- [ ] View → Date Format: M/D/YYYY (default), MM/DD/YYYY, YYYY/MM/DD; saved per computer. Every shown date and the "Enter the date as" messages follow it.
- [ ] Date fields take all three (SPEC, "Date format"). The last new entry's date is kept as a date, not as text.
- When done, remove "the Mac is still to do" from the Date format section of `docs/SPEC.md`.

## Open questions for Chris (ask when the step is reached, not before)
- ~~M3.0: App Sandbox off~~ — yes, keep it off (Chris, 2026-12-01).
- M3.3: each item in "Needs Chris's OK" above.
- ~~M3.10: Sparkle key~~ — Chris generates it on his Mac and adds the GitHub secret (2026-12-02).
