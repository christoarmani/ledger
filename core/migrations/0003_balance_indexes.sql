-- File version 3: faster balances and register. Older Ledger refuses a version 3 file, so both apps ship it together.
-- Sums read the amount straight from the index; cleared and reconciled balances skip the other entries.
DROP INDEX splits_transaction;
CREATE INDEX splits_transaction ON splits (transaction_id, amount_cents);
CREATE INDEX transactions_account_cleared ON transactions (account_id, cleared);
