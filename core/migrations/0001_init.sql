-- 0001_init: first Ledger schema. Never edit once released; add 0002_... instead.
--
-- Money is integer cents. Dates are TEXT 'YYYY-MM-DD'. Amounts are from the account's point of view:
-- positive = money into the account, negative = money out (a credit-card charge is negative).
--
-- accounts            One per register. kind: checking | savings | credit | cash.
--                     sort_order = sidebar order; closed = hidden when "hide closed" is on;
--                     last_reconciled_on = statement date of the last finished reconcile.
-- categories          parent_id NULL = top level. Name unique per parent. Max 3 levels (enforced in code).
--                     kind: income | expense.
-- payees              The memorized list, for autofill only (matched by name). Transactions keep
--                     their own payee text, so deleting a payee here never changes a transaction.
--                     memo_amount_cents = last amount; memo_category_id only for unsplit payees;
--                     memo_is_split = 1 for split payees (total only).
-- transactions        One register entry. cleared: none | cleared | reconciled. void = 1 keeps the
--                     entry at 0.00 (split amounts are 0, originals in splits.void_original_cents).
--                     schedule_id/occurrence_date are set when a schedule created it; the UNIQUE pair
--                     stops a schedule run from entering the same occurrence twice.
-- splits              >= 1 per transaction; the transaction amount is the sum of its splits.
--                     Either category_id, or transfer_account_id, or neither (uncategorized), never both.
--                     transfer_account_id names the other account; mirror_split_id points at the split
--                     on the other side (two-way, unique, NULL for an unmatched imported side).
-- schedules           kind: bill | income | group. frequency: weekly | biweekly | monthly | quarterly |
--                     yearly. anchor_day = day of month (31 = last day in short months). next_due = next
--                     occurrence to enter.
-- schedule_lines      Each line becomes one transaction in account_id.
-- schedule_line_splits Same shape as splits, minus mirror/void columns.
-- reconcile_sessions  One open (Finish Later) reconcile per account. ticks_json = ids of transactions
--                     ticked during this session (so Cancel can untick them).
-- undo_log            Before-images (JSON) of every row a mutating call touched, grouped by op_id.
--                     before_json NULL = the row was inserted by that op (delete it on undo).
-- settings            key/value strings (backup.*, payees.auto_delete_months, ...).
--
-- No ON DELETE CASCADE: undo restores rows one by one, so code deletes children explicitly.

CREATE TABLE accounts (
    id                 INTEGER PRIMARY KEY,
    name               TEXT NOT NULL UNIQUE,
    kind               TEXT NOT NULL CHECK (kind IN ('checking','savings','credit','cash')),
    sort_order         INTEGER NOT NULL DEFAULT 0,
    closed             INTEGER NOT NULL DEFAULT 0 CHECK (closed IN (0,1)),
    last_reconciled_on TEXT
);

CREATE TABLE categories (
    id          INTEGER PRIMARY KEY,
    parent_id   INTEGER REFERENCES categories(id) DEFERRABLE INITIALLY DEFERRED,
    name        TEXT NOT NULL,
    kind        TEXT NOT NULL CHECK (kind IN ('income','expense')),
    description TEXT NOT NULL DEFAULT '',
    hidden      INTEGER NOT NULL DEFAULT 0 CHECK (hidden IN (0,1))
);
CREATE UNIQUE INDEX categories_name_per_parent ON categories (ifnull(parent_id, 0), name);

CREATE TABLE payees (
    id                INTEGER PRIMARY KEY,
    name              TEXT NOT NULL UNIQUE,
    memo_amount_cents INTEGER,
    memo_category_id  INTEGER REFERENCES categories(id) DEFERRABLE INITIALLY DEFERRED,
    memo_is_split     INTEGER NOT NULL DEFAULT 0 CHECK (memo_is_split IN (0,1)),
    last_used_on      TEXT
);

CREATE TABLE schedules (
    id         INTEGER PRIMARY KEY,
    name       TEXT NOT NULL,
    kind       TEXT NOT NULL CHECK (kind IN ('bill','income','group')),
    frequency  TEXT NOT NULL CHECK (frequency IN ('weekly','biweekly','monthly','quarterly','yearly')),
    anchor_day INTEGER NOT NULL,
    next_due   TEXT NOT NULL,
    active     INTEGER NOT NULL DEFAULT 1 CHECK (active IN (0,1))
);

CREATE TABLE transactions (
    id              INTEGER PRIMARY KEY,
    account_id      INTEGER NOT NULL REFERENCES accounts(id) DEFERRABLE INITIALLY DEFERRED,
    date            TEXT NOT NULL,
    chk_no          TEXT NOT NULL DEFAULT '',
    payee           TEXT NOT NULL DEFAULT '',
    memo            TEXT NOT NULL DEFAULT '',
    cleared         TEXT NOT NULL DEFAULT 'none' CHECK (cleared IN ('none','cleared','reconciled')),
    void            INTEGER NOT NULL DEFAULT 0 CHECK (void IN (0,1)),
    schedule_id     INTEGER REFERENCES schedules(id) DEFERRABLE INITIALLY DEFERRED,
    occurrence_date TEXT,
    created_at      TEXT NOT NULL DEFAULT (datetime('now')),
    UNIQUE (schedule_id, occurrence_date)
);
CREATE INDEX transactions_account_date ON transactions (account_id, date);

CREATE TABLE splits (
    id                  INTEGER PRIMARY KEY,
    transaction_id      INTEGER NOT NULL REFERENCES transactions(id) DEFERRABLE INITIALLY DEFERRED,
    category_id         INTEGER REFERENCES categories(id) DEFERRABLE INITIALLY DEFERRED,
    transfer_account_id INTEGER REFERENCES accounts(id) DEFERRABLE INITIALLY DEFERRED,
    mirror_split_id     INTEGER UNIQUE REFERENCES splits(id) DEFERRABLE INITIALLY DEFERRED,
    amount_cents        INTEGER NOT NULL,
    void_original_cents INTEGER,
    memo                TEXT NOT NULL DEFAULT '',
    CHECK (category_id IS NULL OR transfer_account_id IS NULL)
);
CREATE INDEX splits_transaction ON splits (transaction_id);

CREATE TABLE schedule_lines (
    id          INTEGER PRIMARY KEY,
    schedule_id INTEGER NOT NULL REFERENCES schedules(id) DEFERRABLE INITIALLY DEFERRED,
    account_id  INTEGER NOT NULL REFERENCES accounts(id) DEFERRABLE INITIALLY DEFERRED,
    payee       TEXT NOT NULL DEFAULT '',
    chk_no      TEXT NOT NULL DEFAULT '',
    memo        TEXT NOT NULL DEFAULT ''
);

CREATE TABLE schedule_line_splits (
    id                  INTEGER PRIMARY KEY,
    schedule_line_id    INTEGER NOT NULL REFERENCES schedule_lines(id) DEFERRABLE INITIALLY DEFERRED,
    category_id         INTEGER REFERENCES categories(id) DEFERRABLE INITIALLY DEFERRED,
    transfer_account_id INTEGER REFERENCES accounts(id) DEFERRABLE INITIALLY DEFERRED,
    amount_cents        INTEGER NOT NULL,
    memo                TEXT NOT NULL DEFAULT '',
    CHECK (category_id IS NULL OR transfer_account_id IS NULL)
);

CREATE TABLE reconcile_sessions (
    account_id            INTEGER PRIMARY KEY REFERENCES accounts(id) DEFERRABLE INITIALLY DEFERRED,
    statement_date        TEXT NOT NULL,
    prior_balance         INTEGER NOT NULL,
    ending_balance        INTEGER NOT NULL,
    service_charge_txn_id INTEGER,
    interest_txn_id       INTEGER,
    ticks_json            TEXT NOT NULL DEFAULT '[]'
);

CREATE TABLE undo_log (
    op_id       INTEGER NOT NULL,
    seq         INTEGER NOT NULL,
    tbl         TEXT NOT NULL,
    row_id      INTEGER NOT NULL,
    before_json TEXT,
    PRIMARY KEY (op_id, seq)
);

CREATE TABLE settings (
    key   TEXT PRIMARY KEY,
    value TEXT NOT NULL
);
