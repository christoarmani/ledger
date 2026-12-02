-- Payees also remember a transfer account ([Savings]) as their category, like a regular category.
ALTER TABLE payees ADD COLUMN memo_transfer_account_id INTEGER REFERENCES accounts(id) DEFERRABLE INITIALLY DEFERRED;
