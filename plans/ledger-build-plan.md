# Ledger — Build Plan

## Status (updated 2026-12-04)

**Milestone 1 (core + QIF import): done, except the parts below.** 118 core tests pass (`cargo test --workspace`, 2026-12-08); clippy is clean;
no floats in `core/src`. Repo: https://github.com/christoarmani/ledger

| Step | State |
|---|---|
| 0 Scaffold | Done. Hook tested. CI pushed 2026-12-02 (`5c30bb0`), green on macOS, Windows and Linux. |
| 1 Bindings spike | Done. Swift (50,000 rows in ~45 ms) and C# on Windows 2026-12-01 (50,000 rows in 14–21 ms) — see `docs/BINDINGS.md`. |
| 2 Schema, Money, open/create, undo | Done. |
| 3 Register ops, transfers, undo | Done. |
| 4 QIF parser | Done (`docs/QIF.md`). |
| 5 Importer | Done. `import_qif` is exposed through `LedgerFile`'s module in `ffi.rs` (added with step 10). |
| 6 Real-data check | CLI built. Chris's export imports in the Windows app (2026-12-02); the other user's export is still open — follow `docs/STEP6-REAL-DATA.md`. |
| 7 Backup and restore | Done; security review run. Restore test passed on the Windows PC by hand (2026-12-01) and runs on Windows CI. |
| 8 Reconcile, Update Balance | Done. |
| 9 Schedules, payees, categories, search, CSV | Done (one commit instead of 9a–9e). |
| 10 Wrap-up | Full API in `ffi.rs`, `docs/API.md`, Swift and C# scenarios verified (same output). Not tagged `v0.1.0-core` yet: tag after step 6 passes. |

Decisions made while building (no real data involved):
- Delete and void act on a whole transfer group (a split transfer and all its other sides).
- The other side of a split transfer can't be restructured; it says to edit the split instead.
- Reconcile Cancel uses a tick list stored in the session row (`ticks_json`).
- A group schedule's lines after the first store `occurrence_date` as `YYYY-MM-DD#n` so the UNIQUE pair still holds.
- QIF "Bank" accounts become Savings if the name contains "sav", otherwise Checking (Chris can fix after import).
- A category can't be deleted while it has subcategories.

**Windows check passed 2026-12-01** (`spikes\csharp\run.ps1`, details in `docs/BINDINGS.md`). Milestones 2 (Windows) and 3 (Mac)
have their own plans: `plans/milestone-2-windows.md` and `plans/milestone-3-mac.md`.

Objective: build Ledger as defined in `docs/SPEC.md` (read it first; it is the source of truth).
Created 2026-11-27, revised the same day after adversarial review, and again on 2026-11-30 after a gap review (payee text on transactions, reconciled guard, file lock, backup status, CSV export, second export check, bigger spike). Milestone 1 (core + QIF import) is planned step by step. Milestones 2–5 are outlines and get their own detailed plan when Milestone 1 is done (see "Re-plan points").

## Workflow rules (every step)

- **Direct mode:** commit straight to `main`, one commit per step (or per sub-task if large). No branches or PRs unless Chris asks.
- Commit as `christoarmani <christoarmani@users.noreply.github.com>`. Stage files by name, never `git add -A`.
- **Real financial data never enters git or the chat.**
  - Real QIF exports, `.ldg` files and import reports live only in `private/` (gitignored).
  - Agents never Read, cat, grep or open files in `private/`. They only run the dev CLI on them, which prints totals and counts. Detailed lists (payee names, amounts) go to `private/*.txt` for Chris to open himself.
  - A pre-commit hook (step 0) rejects any staged path under `private/` and any `*.qif`, `*.ldg` or `*.qdf` outside `core/tests/fixtures/`.
  - Fixtures are invented data: made-up payees and amounts, never copied or lightly edited from real exports. Chris looks over any fixture diff that was written to reproduce a real-data bug.
- Load skills per `~/.claude/CLAUDE.md`: ponytail for code, code-review before meaningful commits, security-review for steps 0 (hook), 7 and 10.
- Invariants after every step:
  - `cargo test --workspace` passes.
  - `cargo clippy --workspace -- -D warnings` passes.
  - No floats in money code: `grep -rnE "\bf(32|64)\b" core/src` returns nothing.
  - `Ledger::check_consistency()` (step 3) passes on every test database.

## Data model decisions (fixed in step 2 — later steps rely on them)

- **Signs:** every amount is stored from the **account's point of view**. Positive means money into the account, negative means money out.
  - Checking, savings and cash: a deposit is +, a payment is −.
  - Credit card: a payment to the card is +, a charge is −. A negative balance means money owed.
  - Register columns: Payment/Charge shows the negatives, Deposit/Payment the positives. This matches QIF `!Type:CCard`, where charges are negative.
- **Splits:** every transaction has ≥ 1 split, and the transaction amount is the sum of its splits. Each split has either a category, or a transfer, or neither (uncategorized). It never has both.
- **Transfers:**
  - A transfer split stores `transfer_account_id`, which is always set and names the other account.
  - It also stores `mirror_split_id`, which is nullable, unique and two-way: A points to B and B points to A.
  - The mirror side is always one whole, unsplit transaction in the other account. A split in account A may hold transfer lines; each line's mirror is its own transaction in the target account.
  - Synced between the two sides: date, amount (negated), payee, Chk #, memo, void.
  - Not synced: **cleared state**. Each account reconciles on its own.
  - Deleting either side deletes both.
  - An unmatched imported side keeps `transfer_account_id` and has `mirror_split_id = NULL`. The consistency check reports it but doesn't fail on it.
- **Payees:** a transaction stores its own payee name as text (`transactions.payee`). The `payees` table is only the memorized list used for autofill, matched by name. Deleting or auto-deleting a memorized payee never touches a transaction. Merge/Rename rewrites the payee text on matching transactions.
- **Reconciled guard:** changing the amount, date or account of a reconciled transaction, or deleting or voiding it, fails with `Error::Reconciled` unless the caller passes `allow_reconciled = true`. The apps ask the user, then retry with the flag. Payee, category and memo edits need no flag. On a transfer the guard looks at both sides.
- **Void:** sets `void = 1`, sets every split amount to 0, and stores the original amounts in `splits.void_original_cents` so undo and un-void can restore them. On a transfer, voiding either side voids both. Balance queries need no special filter, because the amount is 0.
- **Cleared:** `none | cleared | reconciled`. A reconcile tick sets `cleared` directly; there is no separate tick list.
- **Undo:**
  - Every mutating API call runs in one SQL transaction. Before it changes anything, it writes before-images of every row it touches (as JSON) to `undo_log(op_id, seq, table, row_id, before_json)`. A newly inserted row is logged with `before_json = NULL`, meaning "delete on undo".
  - `undo()` restores the latest op as a whole.
  - Undoable: transaction add/edit/delete/void, transfer, account and category and payee edits, payee merge, reconcile Done, Update Balance, a whole schedule run (one op).
  - Not undoable: import (it makes a new file) and restore (it has its own safety copy).
  - The last 50 ops are kept.
  - The helper is `ledger.mutate(|tx| …)`. **All later steps must route every write through it.**

## Dependency graph (all serial except 4)

```
0 Scaffold ─► 1 Bindings spike ─► 2 Schema ─► 3 Register ops ─► 5 Importer ─► 6 Real-data check ─► 7 Backup ─► 8 Reconcile ─► 9 Schedules/payees/categories/search/export ─► 10 M1 wrap-up
                                    └────────► 4 QIF parser ─────┘
```

- **Parallel-safe:** step 4 only, alongside steps 1–3. It is a pure parser in its own module, `core/src/qif/`, and adds nothing to the bindings.
- **Steps 7, 8 and 9 run one after another.** They all touch the save path, `lib.rs` and the bindings, so running them in parallel would cause clashes.
- **Model tier:** the strongest model for steps 2, 3 and 5; the default for the rest.

---

## Step 0 — Scaffold repo and tooling

**Context:** Nothing exists yet except `docs/SPEC.md` and this plan in the project folder. Chris's Mac has an Apple chip and no Rust installed. `gh` is logged in as `christoarmani`.

**Tasks**
1. Install Rust with `brew install rustup`, then `rustup-init -y`. Ask Chris before installing.
2. Run `git init` and set the local user.name and email (see Workflow rules).
3. Write `.gitignore` with: `private/`, `target/`, `*.ldg`, `*.qif`, `*.QIF`, `*.qdf`, `*.QDF`, then `!core/tests/fixtures/*.qif` (fixture `.ldg` files are never committed; tests build them), plus `.DS_Store` and the Xcode and Visual Studio build folders.
4. Write the pre-commit hook in `scripts/pre-commit` and install it with `scripts/install-hooks.sh` into `.git/hooks/`. It rejects the staged paths described in Workflow rules. Test it: staging `private/x.qif` (with `git add -f`) or `foo.ldg` must fail.
5. Create a Cargo workspace at the root with member `core`: crate `ledger_core`, a lib. Dependencies: `rusqlite` (feature `bundled`), `thiserror`, `chrono`, and `encoding_rs` for Windows-1252 QIF.
6. Write `README.md`: one paragraph, the real-data rule, and "run `scripts/install-hooks.sh` after cloning".
7. Add a GitHub Actions `ci.yml` that runs `cargo test` and `clippy` on `macos-latest`, `windows-latest` and `ubuntu-latest`.
8. **Ask Chris** before creating the public GitHub repo (`gh repo create christoarmani/ledger --public`) and pushing. Publishing is his call.

**Verify:** `cargo test` passes. The hook rejects the two test paths. `git check-ignore private/x.qif` prints the path.
**Exit:** CI is green on all three systems, if the repo was approved. The security-review skill has been run on the hook.
**Rollback:** delete `.git`.

## Step 1 — Bindings spike (de-risk before building on it)

**Context:** The core must be callable from Swift on the Mac and from C# on Windows.
- Swift: supported by Mozilla's UniFFI.
- C#: uses a third-party generator, NordSecurity `uniffi-bindgen-cs`, whose supported UniFFI version lags behind upstream. **Read its current README and pin UniFFI to the version it supports.**
- Linux: calls Rust directly, so there's nothing to test.

**Tasks**
1. Add `uniffi` at the pinned version to `core`, with `crate-type = ["lib", "cdylib", "staticlib"]`. The bindings surface lives in `core/src/ffi.rs` only.
2. Expose `core_version() -> String`, one object with a method that returns a record (`Money { cents: i64 }`), and one error enum. Also expose the shapes the real API will need: a method returning a list of 50,000 records, and a record with an optional field (`Option<String>`). Both spikes print how long the list call takes.
3. Mac: generate Swift bindings and call them from a throwaway Swift package in `spikes/swift/`. Run it.
4. Windows, on Chris's Windows PC:
   1. Install Rust (rustup, MSVC toolchain), the Visual Studio Build Tools with the C++ workload, the .NET 8 SDK, git and Claude Code.
   2. Clone the repo and run `scripts/install-hooks.sh`.
   3. Check the PC's chip (`echo %PROCESSOR_ARCHITECTURE%`) and build `ledger_core.dll` for `x86_64-pc-windows-msvc` or `aarch64-pc-windows-msvc` to match.
   4. Generate C# bindings and call them from a throwaway .NET console app in `spikes/csharp/`.
5. Write `docs/BINDINGS.md` with the exact versions and commands that worked on each machine.

**Verify:** both spikes print the version and the record, catch the error, read the optional field both set and empty, and receive all 50,000 list records. Record the list timing in BINDINGS.md.
**Exit:** BINDINGS.md is committed. **If the C# bindings fail, stop and report to Chris.** The fallback is a hand-written C ABI layer (`extern "C"` plus JSON strings); decide with him before continuing.
**Rollback:** the spikes are throwaway. They're reused in step 10, then deleted.

## Step 2 — Schema, money type, open/create file

**Context:** One SQLite file per person (`.ldg`). Implement every rule in **Data model decisions** above.

**Tasks**
1. A `Money(i64)` newtype with parse and format (`"-1,145.48"`, `"(12.00)"`), add and subtract, and no floats.
2. Migrations as numbered SQL files in `core/migrations/`, applied in order, with the version kept in `PRAGMA user_version`. Never edit an applied migration; later steps add `0002_…` and onward.
3. `0001_init.sql`, with a comment header documenting every table:
   - `accounts`: id, name unique, kind (checking, savings, credit or cash), sort_order, closed, last_reconciled_on.
   - `categories`: id, parent_id, name, kind (income or expense), description, hidden. Name is unique per parent, and nesting is at most 3 levels, enforced in code.
   - `payees`: id, name unique, memo_amount_cents, memo_category_id, memo_is_split, last_used_on.
   - `transactions`: id, account_id, date, chk_no text, payee text, memo, cleared, void, schedule_id null, occurrence_date null, created_at. UNIQUE(schedule_id, occurrence_date).
   - `splits`: id, transaction_id, category_id null, transfer_account_id null, mirror_split_id null unique, amount_cents, void_original_cents null, memo. CHECK: category_id and transfer_account_id are not both set.
   - `schedules`: id, name, kind (bill, income or group), frequency (weekly, biweekly, monthly, quarterly or yearly), anchor_day, next_due, active.
   - `schedule_lines`: id, schedule_id, account_id, payee text, chk_no, memo, plus a `schedule_line_splits` table with the same shape as `splits` minus the mirror and void columns. Each line becomes one transaction.
   - `reconcile_sessions`: account_id primary key, statement_date, prior_balance, ending_balance, service_charge_txn_id null, interest_txn_id null.
   - `undo_log` as described in Data model decisions, plus `settings` (key, value).
4. `Ledger::create(path)` and `Ledger::open(path)`, with journal mode DELETE (not WAL: a single file that's safe to copy) and foreign keys on. Refuse to open a file with a newer `user_version`. Open with `PRAGMA locking_mode = EXCLUSIVE` and take the lock straight away, so a second open of the same file fails with `Error::AlreadyOpen`.
5. The `ledger.mutate(|tx| …)` helper, with undo logging (see Data model decisions).
6. Tests: create and open round-trip, migration idempotence, Money edge cases (`"1,234.5"`, `"-0.01"`, `"(12.00)"`), the CHECK constraints, and a second open of an open file failing with `AlreadyOpen`.

**Verify:** `cargo test -p ledger_core`.
**Exit:** the schema header comment matches the tables.
**Rollback:** the schema can be rewritten freely until step 6 imports real data.

## Step 3 — Register operations and undo

**Context:** SPEC sections "Register" and "Transfers", plus **Data model decisions**. Every write goes through `mutate`.

**Tasks**
1. Account create, rename, reorder and close.
2. Transaction add, edit, delete and void/un-void, with splits. Apply the reconciled guard (see Data model decisions).
3. Transfers, following the sync rules exactly: creating, editing or deleting a transfer split creates, updates or deletes its mirror. Editing the mirror side updates the source split.
4. Register query: sorted by date, then chk_no, then id, with a running balance. Ending balance and cleared balance per account. `register_position(txn_id)` for search's "jump to".
5. Next check number: the highest numeric chk_no in the account plus 1. Non-numeric values are ignored.
6. Transfer Money: a helper that creates a transfer pair.
7. **Save hooks:** a single `after_transaction_saved(tx, txn_id)` function, empty for now, called by every add and edit. Step 9 fills it in (payee memorize). No other step changes the save path.
8. `undo()`, and `check_consistency()`: every mirror is two-way; a mirror side is unsplit with the opposite amount; void flags match on both sides; each transaction's amount equals the sum of its splits.

**Verify:** tests for:
- Transfer sync: editing the amount on either side, deleting either side, voiding either side, a split containing two transfer lines.
- Cleared state not syncing.
- Reconciled guard: amount, date, delete and void are refused without the flag and work with it; a memo edit needs no flag; a transfer whose other side is reconciled is refused.
- Running balance, credit card sign and balance.
- Next check number with TXFR and EFT present.
- Undo of every op type.

**Exit:** all of the above pass, and `check_consistency()` passes after every test.

## Step 4 — QIF parser (pure, parallel-safe)

**Context:** Quicken for Windows exports QIF. The parser turns text into plain Rust structs in `core/src/qif/` and does **not** touch the database. It uses only invented fixtures in `core/tests/fixtures/`.

**Tasks**
1. Look up a QIF format reference and record it in `docs/QIF.md`. Cover:
   - Headers: `!Option:AutoSwitch`, `!Account` lists, `!Clear:AutoSwitch`.
   - Record types: `!Type:Bank|CCard|Cash|Oth A|Oth L|Invst`, `!Type:Cat`, `!Type:Memorized`.
   - Fields: `D T U P N M L C S E $ ^`, plus the memorized `K` codes (`KC`, `KD`, `KP`) with splits.
2. Decode the file as Windows-1252, using `encoding_rs`.
3. Dates: `11/27'26` (an apostrophe means 2000 or later), `11/27/26` and `11/ 7/96` (a slash means 1900s), and `11/27/2026`.
4. Amounts: commas, negatives, and `T` versus `U` (use `T`; warn if they differ).
5. Categories: strip the `/Class` suffix from `L` and `S`. A `[Account]` value is a transfer.
6. Voids: a payee starting with `**VOID**` gets the prefix stripped and `void = true`.
7. Splits: if the `$` lines sum to less than `T`, add an uncategorized remainder split.
8. Unknown record types and fields (including `!Type:Invst`) are counted and reported, never fatal.
9. Invented fixtures, mirroring the structure of Chris's file:
   - Checking, two savings accounts, a credit card and a cash wallet.
   - Nested categories, including one 3 levels deep, and a category with a class.
   - An opening balance as `L[Same Account]`.
   - The same transfer exported from both sides, and three identical same-day transfers.
   - A split with two transfer lines.
   - A void, a split that sums short, a pre-2000 date, a non-ASCII payee (é), memorized payees including a split one, and a transfer to an account missing from the export.

**Verify:** the fixture parses with exact expected counts. Unknown sections are counted, not fatal.
**Exit:** `docs/QIF.md` lists every field handled and every field ignored.

## Step 5 — Importer (parser → new .ldg file)

**Context:** Depends on steps 3 and 4. Import always creates a **new** file and never imports into an existing one. Writes go through the step 3 functions where practical, so the transfer rules hold.

**Tasks**
1. Import accounts and their kinds. `Oth A` and `Oth L` are not supported account kinds: list them in the report and leave them and their own transactions out. A transfer to one from a supported account is handled exactly like a transfer to an account missing from the export (task 4): a closed placeholder account with that name, and the side is imported with `mirror_split_id = NULL`. The report counts these separately from other unmatched transfers.
2. Import categories (`Parent:Child:Grandchild` becomes nested) and payees.
3. Opening balance: the first transaction whose `L` is `[Same Account]` becomes a normal transaction categorized "Opening Balance". It is not a transfer and not paired.
4. **Transfer pairing:**
   - Each exported transfer split line (`L[Acct]` or `S[Acct]`) is one candidate side. For a split line, the partner is a whole transaction in the other account.
   - Group candidates by (unordered account pair, date, absolute amount). Within each group, pair one-to-one between the two accounts, using payee and then memo to break ties.
   - Chk # is not a match key.
   - A matched pair keeps one side as written and links the other as its mirror, so there are no duplicates.
   - Unmatched sides are imported with `mirror_split_id = NULL`.
   - A transfer to an account that isn't in the export creates a closed placeholder account named the same, and is listed in the report.
5. Cleared state: `*` or `c` becomes cleared, `X` or `R` becomes reconciled. `last_reconciled_on` is the latest reconciled date in the account.
6. Memorized payees: set `memo_amount_cents`, plus `memo_category_id` for unsplit payees. Split payees get `memo_is_split` and the total only. Payees used in transactions but not memorized get the same fields from their most recent use.
7. Closed accounts aren't marked in QIF, so the import report lists all accounts for Chris to tick the closed ones afterwards.
8. The `ImportReport` gives, for each account: ending balance, balance as of today, transaction count and unmatched transfer count. It also gives totals for distinct payees, memorized payees and categories, and the ignored-field counts. It never lists individual payees or amounts. A detailed list goes to a file path the caller supplies.
9. Expose the import and the report in `ffi.rs`.

**Verify:** a fixture import produces:
- Per-account balances equal to values computed by hand and written into the test.
- An exact pair count, with the three identical same-day transfers making three pairs.
- Placeholder account creation for the missing account, and for a transfer to an `Oth A` account (add one to the fixture).
- `check_consistency()` passing.

Importing the same fixture twice produces identical register query results for every account.
**Exit:** all of the above pass.

## Step 6 — Real-data check (Chris's actual export)

**Context:** Chris exports QIF from Quicken on Windows into `private/` on the Mac. Agents follow the real-data rule: no reading `private/`, only the CLI's totals in chat.

**Tasks**
1. Ask Chris to export with File → Export → QIF File: all accounts, with transactions, the account list, the category list and memorized payees, over the full date range. Then copy it to `private/`.
2. Build a dev CLI, `ledger-cli import <qif> <out.ldg> --details private/import-details.txt`, in `core/src/bin/`. It prints only the report's totals and counts.
3. Chris reads Quicken's Account List **ending** balances (not "current", which differs because of post-dated entries) and the memorized payee count ("879 payees found"), and types them into a CLI prompt or a `private/expected.txt` that the CLI reads.
4. Compare: each balance must match to the cent; memorized payees against Quicken's count; categories against Quicken's Category List count.
5. For every mismatch, Chris opens `private/import-details.txt` and describes the pattern. The agent writes an **invented** fixture reproducing it, Chris looks over the fixture diff, and the agent fixes the importer.
6. **The other user's export.** Repeat tasks 1–5 with their QIF export, copied to `private/` under the same rule. They (or Chris with them) read the expected balances from their Quicken. Their file is the one that will be used daily, so it must pass here, not first in the import wizard.
7. **Speed check.** The CLI prints, for each real file, the transaction count of the largest account and how long the full register query takes. If it is over 100 ms, add paging to the register query before Milestone 2 and note it in `docs/API.md`.

**Verify:** for both files, every account matches to the cent, and unmatched transfers are 0 or each one is explained by its owner.
**Exit:** Chris confirms the numbers. **If a mismatch can't be fixed,** Chris decides whether to accept it (with an adjustment transaction after import) or to block. Record the decision in `docs/IMPORT-NOTES.md` with no real amounts or payees.

## Step 7 — Backup and restore

**Context:** SPEC "Backup". Settings keys: `backup.folder`, `backup.last_auto_date`, `backup.last_success_date` and `backup.last_error`. The owner name is the file stem (for example `Sam` from `Sam.ldg`).

**Tasks**
1. `backup_to(path)`, using SQLite's online backup API, which is safe while the file is open.
2. `daily_backup_if_due(today)`:
   - If `backup.last_auto_date` isn't today, write `<folder>/<Owner> YYYY-MM-DD.ldg`.
   - Then delete the oldest files beyond 30 that **exactly match** `<Owner> \d{4}-\d{2}-\d{2}\.ldg`.
   - An unreachable folder (a NAS asleep) returns an error; it never blocks or crashes. On failure, `backup.last_auto_date` is left alone so the next call tries again, and the reason is saved in `backup.last_error`. On success, `backup.last_success_date` is set and the error cleared.
   - `backup_status(today)` returns the last success date, the days since, and the last error, for the sidebar indicator (warning after 3 days).
3. `restore(from) -> Ledger`:
   1. Validate that the backup opens and passes `check_consistency()`.
   2. **Close the current connection** (Windows locks open files).
   3. Copy the current file to `<Owner> before-restore YYYY-MM-DD HHMM.ldg` beside it.
   4. Replace the current file, reopen it and return it.
   5. On any failure, put the original back.

**Verify:** tests with temporary folders:
- Due and not-due.
- Pruning keeps 30 and leaves non-matching files alone.
- Restore keeps the pre-restore copy.
- A corrupt backup is refused and the original is untouched.
- A missing folder gives an error, is retried on the next call the same day, and shows in `backup_status`.

The restore test runs on Windows CI too.
**Exit:** the security-review skill has been run.

## Step 8 — Reconcile and Update Balance

**Context:** SPEC "Reconcile" and the Data model decisions (a tick sets cleared). Writes go through `mutate`.

**Tasks**
1. `start_reconcile(account, statement_date, prior, ending, service_charge?, interest?)`:
   - Creates the `reconcile_sessions` row.
   - Creates the service-charge and interest transactions, already marked cleared.
   - `prior` defaults to the sum of reconciled transactions.
2. `toggle_cleared(txn)` and `mark_all(account)`; the reconcile view lists every non-reconciled transaction.
3. `reconcile_status`: cleared balance (reconciled + cleared), statement ending balance, difference.
4. Finish Later leaves the session row and the cleared marks as they are. Reopening resumes.
5. Cancel deletes the created charge and interest transactions and the session row, and sets cleared marks made during the session back to `none`. That means storing the session's own tick history in the session, or using an undo op covering the session; pick one and document it.
6. `finish_reconcile(create_adjustment: bool)`:
   - Every cleared transaction becomes reconciled, and `last_reconciled_on` is set to the statement date.
   - A non-zero difference with `create_adjustment` adds an "Balance Adjustment" transaction.
   - Deletes the session. This is one undo op.
7. `update_balance(account, date, target)` adds an adjustment transaction to reach the target balance.
8. Credit cards follow the same flow, using the sign rules.

**Verify:** tests for a full reconcile to zero, Finish Later and resume, Cancel cleanup, an adjustment, a credit card reconcile, and undoing a finished reconcile.

## Step 9 — Schedules, memorized payees, categories, search, CSV export

**Context:** The SPEC sections with the same names. The schema already exists from `0001`. Split into 9a–9e commits.

**Tasks**
- **9a Schedules:**
  - Create, edit and delete schedules with lines.
  - `run_due_schedules(today)` enters each line as a transaction, with `schedule_id` and `occurrence_date`, for every occurrence ≤ today (catching up). The UNIQUE pair makes a second call do nothing.
  - Advances `next_due`, and is one undo op.
  - Month-end rule: an anchor of 31 in a short month falls on the month's last day.
  - "This Month" query: the transactions with `schedule_id` in that month, plus Payments and Deposits totals.
  - "All" query: every schedule with its next due date and amount.
- **9b Payees:**
  - Fill in `after_transaction_saved`. It looks the transaction's payee text up in the memorized list by name, creates the payee if new, and sets `last_used_on`, `memo_amount_cents` and the category or `memo_is_split` (per SPEC).
  - `payee_defaults(name)` for the register autofill.
  - Merge/Rename rewrites the payee text on every matching transaction and schedule line, then deletes the source from the memorized list.
  - Delete removes the memorized entry only; transactions keep their payee text.
  - Delete Unused Payees (12, 18 or 24 months), `delete_unused_payees(months, today)`, run once when picked on the Payees page, never at launch (Chris, 2026-12-04; this replaced an auto-delete setting). It removes only memorized payees with `last_used_on` older than the window **and** no transactions in the window. Transactions are never changed.
- **9c Categories:**
  - Create and rename, with a 3-level nesting limit, and hide.
  - Delete is **only allowed with a replacement category**: the caller must pass one when the category is in use, and every split is re-pointed.
  - List with search and an income/expense/transfer filter.
- **9d Search:** filter within an account, and search all accounts on payee, memo, amount and chk_no. Results include the account and `register_position`.
- **9e CSV export:** `export_csv(path, account?, from, to)` writes one row per split line: date, account, Chk #, payee, category (or `[Account]`), memo, amount, Clr. Amounts as plain decimals (`-48.20`), dates as M/D/YYYY, fields quoted per RFC 4180. Read-only, so it doesn't go through `mutate`.

**Verify:**
- Catch-up across a missed month, and a second run doing nothing.
- Jan 31 monthly landing on Feb 28 or 29.
- A group schedule creating 13 transfers with mirrors.
- Merge keeping transaction counts.
- Auto-delete never removing a payee used within the window, and old transactions still showing their payee name after their memorized payee is deleted.
- CSV export: row count equals the split count, the amounts sum to the account balance, and a payee containing a comma and a quote round-trips.
- Deleting a category with a replacement.
- Search finding a transfer and returning the right register position.

## Step 10 — Milestone 1 wrap-up

- Expose the full API in `ffi.rs`. Regenerate the Swift and C# bindings.
- Extend both spike apps to: create a file, add a transfer, run a reconcile, run a schedule, back up, restore, and print the balances. Run them on the Mac and on the Windows PC; the output must match.
- Write `docs/API.md`, describing the surface the apps use.
- Run the security-review skill over the whole core.
- Tag `v0.1.0-core`. Delete `spikes/` once Milestone 2 has its own app (done 2026-12-04). Re-plan Milestone 2 in detail.

---

## Milestone 2 — Windows app (outline; detailed plan at M1 end)

WinUI 3 and C# in `windows/`, built and tested on Chris's Windows PC.
**Read `docs/wireframes.html` before building any screen** (open it in a browser, or read the HTML: the labels, field order and column order in it are agreed with Chris). Each screen there is numbered; the numbers are used below.1. Shell and sidebar. First-run screen (Import from Quicken / Create new file / Open existing file), reopen the last file, single-instance app, "already open" message, and the synced-folder warning (OneDrive, iCloud Drive, Dropbox).
2. Two-line register with the full keyboard behaviour, the reconciled-entry confirmation, and View → Text Size (Small / Medium / Large).
3. Transfer dialog.
4. Reconcile (details plus two columns).
5. Scheduled (This Month and All).
6. Payees and Categories.
7. Search.
8. Backup settings, with the daily backup and the schedule run at launch **and whenever the date changes while the app is open** (a timer that checks the date). Last-backup indicator at the bottom of the sidebar, turning into a warning after 3 days.
9. Import wizard with the balance check. File → Export → CSV.
10. Velopack updates, and a GitHub Actions release on each tag.
11. Install on the other user's PC alongside Quicken, and run both side by side for a few weeks before switching. The imported file is the real file from day one: they enter everything in both apps, the schedules are entered once, and at the switch the balances are compared account by account. No second import (it would lose the schedules and settings).

## Milestone 3 — Mac app (outline)
Detailed plan: `plans/milestone-3-mac.md`. SwiftUI in `mac/`, with the same screens as `docs/wireframes.html` (screen 1 is the Mac main window). **First task: a throwaway register prototype** on the stock List with a hand-built two-line row (see SPEC "Mac register"), filled with an invented history sized from step 6's real transaction counts. Check scrolling speed, opening scrolled to the bottom, and Tab/Enter/Esc focus. If it fails, ask Chris before falling back to a wrapped AppKit table. Follows Chris's native-first rules (swiftui-native-check and the others). Sparkle updates. Signed with team 4Z4N8C379F.

## Milestone 4 — Linux app (outline)
GTK4 and libadwaita in Rust (`linux/`, using gtk4-rs and libadwaita-rs), calling `ledger_core` directly. Released as an AppImage or Flatpak.

## Milestone 5 — Later
- Reports: Account Balances (printable), Year-end Itemized Categories, and Itemized Payees (checking only, Chk # = TXFR).
- The PDF statement modal, working on the computer only.

## Re-plan points
- After step 1, if the C# bindings fail.
- After step 6, if the real data shows QIF quirks that change the schema.
- At the end of M1: the detailed plan for M2.

## Open risks
- Quicken QIF quirks beyond those listed in step 4. Step 6 is the safeguard.
- The memorized-payee export may lack fields. The fallback is the last-used values from history (step 5.6).
- `uniffi-bindgen-cs` lagging behind UniFFI. Step 1 is the safeguard.
- The second export may have quirks Chris's doesn't. Step 6 task 6 is the safeguard.
- The Mac register on a stock List may be too slow or fiddly with 10+ years of history. The prototype at the start of Milestone 3 is the safeguard.
