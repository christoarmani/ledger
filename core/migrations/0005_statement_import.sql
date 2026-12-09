-- File version 5: card statement import. Older Ledger refuses a version 5 file, so both apps ship it together.
-- payee_links       A tidied bank name ("SHOP SMALLTOWN") → the payee it always means. One payee per bank name.
-- statement_imports One row per imported statement line (bank text as the file wrote it), so a later file
--                   that overlaps this one skips the lines already added.
CREATE TABLE payee_links (
    id        INTEGER PRIMARY KEY,
    bank_name TEXT NOT NULL UNIQUE,
    payee_id  INTEGER NOT NULL REFERENCES payees(id) DEFERRABLE INITIALLY DEFERRED
);
CREATE INDEX payee_links_payee ON payee_links (payee_id);

CREATE TABLE statement_imports (
    id           INTEGER PRIMARY KEY,
    account_id   INTEGER NOT NULL REFERENCES accounts(id) DEFERRABLE INITIALLY DEFERRED,
    date         TEXT NOT NULL,
    bank_name    TEXT NOT NULL,
    amount_cents INTEGER NOT NULL
);
CREATE INDEX statement_imports_line ON statement_imports (account_id, date, amount_cents);
