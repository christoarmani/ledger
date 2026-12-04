-- Names each undo op for the Edit menu ("Undo Delete Payee"). Older ops have none.
ALTER TABLE undo_log ADD COLUMN label TEXT;
