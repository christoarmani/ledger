# Ledger core API (what the apps call)

The apps talk to one object, `LedgerFile` (in `core/src/ffi.rs`), generated for Swift (UniFFI) and C#
(`uniffi-bindgen-cs`). A Linux app, when there is one, would call the same functions on `ledger_core::Ledger` directly. Names below are the
Rust ones; Swift and C# use their own casing (`create_account` → `createAccount` / `CreateAccount`).

Conventions:
- **Money** is integer cents (`i64`). From the account's point of view: + into the account, − out of it.
  A credit-card charge is negative; a negative card balance is money owed.
- **Dates** are `"YYYY-MM-DD"` strings. The apps show them as M/D/YYYY.
- **Errors** are `LedgerError`: `AlreadyOpen`, `TooNew`, `Reconciled`, `NotFound`, `Invalid` (with a message
  that can be shown to the user), `NothingToUndo`, `Db`, `Io`.
- Every change is one undo step; `undo()` reverses the latest one (last 50 kept). Import and restore aren't undoable. `undo_label()` names it for the Edit menu ("Delete Payee", "Reconcile"); None when there is nothing to undo, "" for a change made before file version 4.

## Files
| Call | Notes |
|---|---|
| `LedgerFile.create(path)` / `LedgerFile.open(path)` | A second open of an open file fails with `AlreadyOpen`. A file from a newer Ledger fails with `TooNew`. |
| `import_qif(qif_path, out_path, details_path?, today)` | Makes a **new** file. Returns the open file and an `ImportReport` (per-account balances, counts). |
| `path()`, `undo()`, `can_undo()`, `undo_label()`, `setting(key)`, `set_setting(key, value?)` | |

Settings keys the apps use: `backup.folder` (none: the daily backup is off), `payees.auto_delete_months` (older files may have it; nothing reads it now), `transfer.to.<from id>` (the account id Transfer Money last sent to).
Keys the core keeps for itself: `backup.last_auto_date` (cleared to make the next daily backup run at once), `backup.last_success_date`,
`backup.last_success_time`, `backup.last_error`, `reconcile.statement_day.<account id>` (the statement day `suggested_statement_date` keeps to). The apps keep their own
per-computer preferences (text size, last file) outside the `.ldg` file.

## Accounts
`accounts()` (sidebar order), `create_account(name, kind)`, `rename_account`, `set_account_kind(ids, kind)` (one undo step), `reorder_accounts(ids)`,
`set_account_closed`, `ending_balance` (includes post-dated). The cleared balance is in `reconcile_status`.
`Account.last_reconciled_on` is the sidebar's reconcile date.

## Register
- `register(account)` → rows in order (date, check number, entry order) with `balance_cents` running balance.
  Each row's `txn` has `splits`; one split with a category is a normal entry, several splits show as "--Split--",
  a split with `transfer_account_id` shows as `[Account]`.
- `register_lines(account)` → the same rows flattened for drawing (category already named: "Auto:Fuel", "[Savings]",
  "--Split--"), no split lines; about 80 ms for 30,000 rows on the Mac versus 110 ms for `register`. Fetch
  `transaction(id)` for the row being edited.
- `add_transaction(TxnInput)`, `edit_transaction(id, TxnInput, allow_reconciled)`, `delete_transaction(id, allow_reconciled)`,
  `set_void(id, is_void, allow_reconciled)`, `set_cleared(id, cleared)` (the Clr column; not synced across a transfer).
- **Reconciled guard:** amount, date or account changes, delete and void on a reconciled entry fail with
  `Reconciled`, and so does re-pointing a transfer whose other side is reconciled (that side would be deleted). Ask "This entry is reconciled. Changing it will change your reconciled balance." and retry with
  `allow_reconciled = true`.
- Transfers: put `transfer_account_id` on a split; the other side is created and kept in sync. Editing the other
  side of a split transfer can change only its amount, payee, date, Chk # and memo (otherwise `Invalid`, telling
  the user to edit the split).
- `transfer_money(from, to, amount_cents, date, memo)` for the Transfer Money dialog (amount positive).
- `next_check_number(account)`, `transaction(id)`. Search hits carry their own `register_position` for "jump to".
- `payee_defaults(name)` for autofill: `amount_cents`, `category_id` or `transfer_account_id` (a transfer payee remembers its account; schema 2), `is_split`.

## Reconcile
Before starting: `suggested_statement_date(account, today)` and `statement_categories(account)` (the categories last used for
interest and service charges) fill in the details. `update_reconcile(...)` takes the same arguments as `start_reconcile` and
corrects an open session, keeping its ticks; `reconcile_session` has the current details, including both lines.
`opening_difference(account, prior)` is the statement's prior balance minus the reconciled total; when it isn't 0, offer
`add_opening_adjustment(account, prior, date)` before starting (a reconciled "Opening Balance Adjustment", one undo step).

`start_reconcile(account, statement_date, prior?, ending, service_charge?, interest?)` → `reconcile_items(account)`
(split by sign into Payments/Deposits) → `toggle_cleared(txn)` / `mark_all(account)` → `reconcile_status(account)`
(cleared, ending, difference). Finish Later = just close the window; `reconcile_session(account)` resumes it.
`cancel_reconcile(account)` undoes the session. `finish_reconcile(account, create_adjustment)` — with a non-zero
difference, offer the adjustment first, then pass `true`. `update_balance(account, date, target)` for Update Balance.

## Scheduled
`schedules()` (All tab), `create_schedule(ScheduleInput)`, `edit_schedule`, `delete_schedule`,
`run_due_schedules(today)` (call at launch and when the date changes; catches up missed ones),
`schedule_of(txn)` (the schedule that made an entry), `schedule_last_entries(id)` (what it made the last time it ran, for Go to Transaction),
`schedules_this_month(year, month)` (This Month tab with Payments/Deposits totals).
Before saving or resuming a schedule (plain functions, no file needed): `schedule_catch_up_count(s, today)` is how many entries saving it
would enter at once (each line on each due date up to today; 0 when paused), and `schedule_due_from(s, today)` its first due date on or
after today, for Resume From Today. The apps ask "Enter N missed entries?" only when more than one date is due.

## Payees, categories, search, export
`payees(search)`, `edit_payee(id, amount, category_id, transfer_account_id)` (one of the two, not both), `delete_payee`, `merge_payee(id, new_name)` (also Rename; merged into an existing payee, it keeps whichever Last used, amount and category is newer),
`delete_unused_payees(months, today)` (Delete Unused Payees…: runs once when picked, one undo step; never at launch).
`categories(search, filter)` (filter All/Income/Expense/Transfer), `create_category(parent?, name, income, description)`,
`edit_category`, `delete_category(id, replacement?)` (in use → replacement required).
`search(query, account?)` → hits with `account_name` and `register_position`.
`export_csv(path, account?, from, to)` → row count; From after To is refused with `Invalid`.

## Shared text rules (plain functions, no file needed)
So the two apps can't drift: `format_money(cents)` ("-1,234.56", any region), `parse_money(text)` → cents or none (commas only as
thousands separators, so "12,50" is none; "(12.00)" is −12.00 but "(-12.00)" is none),
`parse_date(text, today, year_first)` (see SPEC Date format), `suggestions(names, typed)` (the list under a payee or
category box, at most 12), `complete_name(names, typed, parts)` (what leaving the box makes of it),
`similar_payees(names)` → `MergeSuggestion { from, into }` (Possible Merges; keep-first order), `schedule_catch_up_count`, `schedule_due_from` (see Scheduled),
`core_version()`.

## Backup
`backup_to(path)` (Back Up Now), `daily_backup_if_due(today)` (at launch and on date change),
`backup_status(today)` (sidebar: last success, `last_success_time` as 24-hour "HH:MM" or none for older backups, days since, last error, `warning` after 3 days),
`restore(from)` (keeps "<Owner> before-restore …ldg" beside the file; on failure the file stays as it was).

## Performance
Register query on 50,000 rows crosses the Swift bindings in about 50 ms on the Mac (see BINDINGS.md). In the Mac
app, an account of 30,000 invented entries opens in 79 ms (Release, `register_lines`). Real-file
timing was measured in step 6. On an invented 60,003-entry file the core's register query for 40,001 rows takes about 25 ms.

File version 3 (`0003_balance_indexes.sql`) adds two indexes so balances read less: on an invented 50,000-entry
account the ending balance sum went from 16 to 11 ms and the cleared and reconciled sums from 14–18 to 2–5 ms.
Opening a version 2 file upgrades it; a Ledger from before version 3 refuses the file, so both apps ship it together.

File version 4 (`0004_undo_label.sql`) adds the change's name to the undo log, for `undo_label()`. It ships with version 3.
