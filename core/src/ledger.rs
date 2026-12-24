//! The open `.ldg` file: create/open, migrations, the `mutate` write path and undo.

use rusqlite::types::Value;
use rusqlite::{params, Connection, OptionalExtension, Transaction, TransactionBehavior};
use std::collections::HashSet;
use std::path::{Path, PathBuf};

const MIGRATIONS: &[&str] = &[include_str!("../migrations/0001_init.sql"), include_str!("../migrations/0002_payee_transfer.sql"),
    include_str!("../migrations/0003_balance_indexes.sql"), include_str!("../migrations/0004_undo_label.sql"),
    include_str!("../migrations/0005_statement_import.sql"),
];
const UNDO_KEEP: i64 = 50;

#[derive(Debug, thiserror::Error, uniffi::Error)]
#[uniffi(flat_error)]
pub enum LedgerError {
    #[error("This file is already open")]
    AlreadyOpen,
    #[error("This file was made by a newer version of Ledger")]
    TooNew,
    #[error("This entry is reconciled. Changing it will change your reconciled balance.")]
    Reconciled,
    #[error("not found")]
    NotFound,
    #[error("This entry was deleted.")]
    EntryDeleted,
    #[error("{0}")]
    Invalid(String),
    #[error("nothing to undo")]
    NothingToUndo,
    #[error("{}", plain(.0))]
    Db(#[from] rusqlite::Error),
    #[error("file: {0}")]
    Io(#[from] std::io::Error),
}

/// The database errors people do meet, said plainly.
fn plain(e: &rusqlite::Error) -> String {
    use rusqlite::ErrorCode::*;
    match e.sqlite_error_code() {
        Some(NotADatabase) => "not a Ledger file".into(),
        Some(DatabaseCorrupt) => "The file is damaged.".into(),
        Some(ReadOnly) => "The file can’t be changed: it or its folder is read-only.".into(),
        Some(DiskFull) => "The disk is full, so nothing was saved.".into(),
        _ => format!("database: {e}"),
    }
}

/// Called `LedgerError` across the bindings (Swift already has `Error`).
pub type Error = LedgerError;
pub type Result<T> = std::result::Result<T, Error>;

pub fn invalid<T>(msg: impl Into<String>) -> Result<T> {
    Err(Error::Invalid(msg.into()))
}

/// Refuses `name` when one of the names `sql` finds is the same in other capitals ("gas" beside "Gas"): the apps look
/// names up without capitals, so one of the two would stand for both. A file that holds such a pair already keeps it:
/// the callers leave an unchanged name out of `sql`.
pub(crate) fn other_capitals(c: &Connection, sql: &str, params: impl rusqlite::Params, what: &str, name: &str) -> Result<()> {
    let mut st = c.prepare(sql)?;
    for other in st.query_map(params, |r| r.get::<_, String>(0))? {
        if other?.to_lowercase() == name.to_lowercase() {
            return invalid(format!("There’s already {what} named {name}."));
        }
    }
    Ok(())
}

/// A name the file already has, said plainly instead of as a database error.
pub(crate) fn name_taken<T>(r: Result<T>, what: &str, name: &str) -> Result<T> {
    r.map_err(|e| match e {
        Error::Db(rusqlite::Error::SqliteFailure(f, _)) if f.extended_code == rusqlite::ffi::SQLITE_CONSTRAINT_UNIQUE => {
            Error::Invalid(format!("There’s already {what} named {name}."))
        }
        e => e,
    })
}

pub struct Ledger {
    pub(crate) conn: Connection,
    pub(crate) path: PathBuf,
    /// How the daily backup went, when the file itself can't keep that (it is read-only, or was replaced on disk):
    /// the day and time it was made, or why it wasn't. Kept while the file is open.
    pub(crate) unrecorded_backup: Option<std::result::Result<(String, String), String>>,
}

/// A write in progress. Every row change goes through `before()` / `inserted()` so undo can reverse it.
pub struct Tx<'a> {
    pub(crate) tx: Transaction<'a>,
    op_id: i64,
    seq: i64,
    logged: HashSet<(&'static str, i64)>,
    label: &'static str,
}

impl Ledger {
    /// Creates a new file. Fails if the file exists.
    pub fn create(path: impl AsRef<Path>) -> Result<Ledger> {
        let path = path.as_ref();
        if path.exists() {
            return invalid("Choose a name that isn’t used yet.");
        }
        let made = Self::open_inner(path, true);
        if made.is_err() {
            let _ = std::fs::remove_file(path); // SQLite's empty file, which could be neither opened nor created again
        }
        made
    }

    pub fn open(path: impl AsRef<Path>) -> Result<Ledger> {
        let path = path.as_ref();
        if !path.exists() {
            return Err(Error::NotFound);
        }
        // An empty file isn't a new ledger: a sync or a full disk can leave one behind. (SQLite would write to it.)
        if std::fs::metadata(path)?.len() == 0 {
            return invalid("not a Ledger file");
        }
        Self::open_inner(path, false)
    }

    fn open_inner(path: &Path, create: bool) -> Result<Ledger> {
        let conn = Connection::open(path)?;
        conn.busy_timeout(std::time::Duration::ZERO)?;
        // Taking a write lock in EXCLUSIVE mode keeps it until close, so a second open gets AlreadyOpen.
        let lock = conn
            .pragma_update(None, "locking_mode", "EXCLUSIVE")
            .and_then(|_| conn.pragma_update(None, "journal_mode", "DELETE"))
            .and_then(|_| conn.execute_batch("BEGIN EXCLUSIVE; COMMIT;"));
        if let Err(e) = lock {
            if matches!(e.sqlite_error_code(), Some(rusqlite::ErrorCode::DatabaseBusy | rusqlite::ErrorCode::DatabaseLocked)) {
                return Err(Error::AlreadyOpen);
            }
            return Err(e.into());
        }
        conn.pragma_update(None, "foreign_keys", "ON")?;
        // macOS only: a save is on the disk itself, not in its cache, before it counts as done. About 12 ms a save.
        conn.pragma_update(None, "fullfsync", "ON")?;
        let version: i64 = conn.pragma_query_value(None, "user_version", |r| r.get(0))?;
        if version > MIGRATIONS.len() as i64 {
            return Err(Error::TooNew);
        }
        if !create {
            // Another app's database, whatever its version number, mustn't get our tables.
            let ours: i64 = conn.query_row(
                "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name IN ('accounts', 'transactions', 'splits', 'settings', 'undo_log')",
                [],
                |r| r.get(0),
            )?;
            if version < 1 || ours < 5 {
                return invalid("not a Ledger file");
            }
        }
        let mut l = Ledger { conn, path: path.to_path_buf(), unrecorded_backup: None };
        l.migrate()?;
        Ok(l)
    }

    fn migrate(&mut self) -> Result<()> {
        let version: i64 = self.conn.pragma_query_value(None, "user_version", |r| r.get(0))?;
        for (i, sql) in MIGRATIONS.iter().enumerate().skip(version as usize) {
            let tx = self.conn.transaction()?;
            tx.execute_batch(sql)?;
            tx.pragma_update(None, "user_version", (i + 1) as i64)?;
            tx.commit()?;
        }
        Ok(())
    }

    pub fn path(&self) -> &Path {
        &self.path
    }

    pub fn schema_version(&self) -> Result<i64> {
        Ok(self.conn.pragma_query_value(None, "user_version", |r| r.get(0))?)
    }

    /// True when another file has taken this one's name (a sync service bringing in its copy). The open one has no name
    /// any more, so whatever is saved in it is gone when Ledger closes. SQLite looks only on the first save after opening.
    /// Always false on Windows, which doesn't let an open file be replaced.
    pub(crate) fn replaced(&self) -> bool {
        let mut moved: std::os::raw::c_int = 0;
        // SAFETY: the handle is open for as long as `conn` is, and this file control writes one int.
        unsafe {
            rusqlite::ffi::sqlite3_file_control(self.conn.handle(), c"main".as_ptr(), rusqlite::ffi::SQLITE_FCNTL_HAS_MOVED, (&raw mut moved).cast());
        }
        // Only moved or renamed: the open file has a name still, and saves go there.
        moved != 0 && self.path.exists()
    }

    pub(crate) fn check_not_replaced(&self) -> Result<()> {
        if self.replaced() {
            let name = self.path.file_name().unwrap_or_default().to_string_lossy();
            return invalid(format!(
                "“{name}” was replaced by another copy while it was open, so nothing more can be saved in it. Use Back Up Now to keep what you see here, then close the file and open it again."
            ));
        }
        Ok(())
    }

    fn begin(&mut self) -> Result<Transaction<'_>> {
        self.check_not_replaced()?;
        Ok(self.conn.transaction_with_behavior(TransactionBehavior::Immediate)?)
    }

    /// Runs `f` as one SQL transaction and one undo op. Every write in the core goes through here.
    /// `label` names the change for the Edit menu ("Undo Delete Payee").
    pub fn mutate<T>(&mut self, label: &'static str, f: impl FnOnce(&mut Tx) -> Result<T>) -> Result<T> {
        let tx = self.begin()?;
        let op_id: i64 = tx.query_row("SELECT ifnull(max(op_id), 0) + 1 FROM undo_log", [], |r| r.get(0))?;
        let mut t = Tx { tx, op_id, seq: 0, logged: HashSet::new(), label };
        let out = f(&mut t)?;
        t.tx.execute("DELETE FROM undo_log WHERE op_id <= ?1", [op_id - UNDO_KEEP])?;
        t.tx.commit()?;
        Ok(out)
    }

    /// Writes that are not undoable (import, settings bookkeeping): one SQL transaction, no undo log.
    pub(crate) fn write_untracked<T>(&mut self, f: impl FnOnce(&Transaction) -> Result<T>) -> Result<T> {
        let tx = self.begin()?;
        let out = f(&tx)?;
        tx.commit()?;
        Ok(out)
    }

    pub fn can_undo(&self) -> Result<bool> {
        Ok(self.conn.query_row("SELECT EXISTS(SELECT 1 FROM undo_log)", [], |r| r.get(0))?)
    }

    /// The name of the change Undo would reverse, or None when there is none. Changes made before
    /// file version 4 have no name (an empty string), and the app shows a plain "Undo".
    pub fn undo_label(&self) -> Result<Option<String>> {
        Ok(self
            .conn
            .query_row("SELECT ifnull(label, '') FROM undo_log WHERE op_id = (SELECT max(op_id) FROM undo_log) ORDER BY seq LIMIT 1", [], |r| r.get(0))
            .optional()?)
    }

    /// Reverses the latest op as a whole.
    pub fn undo(&mut self) -> Result<()> {
        let tx = self.begin()?;
        let op: Option<i64> = tx.query_row("SELECT max(op_id) FROM undo_log", [], |r| r.get(0))?;
        let op = op.ok_or(Error::NothingToUndo)?;
        let entries: Vec<(String, i64, Option<String>)> = {
            let mut st = tx.prepare("SELECT tbl, row_id, before_json FROM undo_log WHERE op_id = ?1 ORDER BY seq")?;
            let rows = st.query_map([op], |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)))?;
            rows.collect::<rusqlite::Result<_>>()?
        };
        // Delete every touched row first, then put the before-images back, so unique columns never clash.
        for (tbl, id, _) in &entries {
            tx.execute(&format!("DELETE FROM {} WHERE rowid = ?1", table_name(tbl)?), [id])?;
        }
        for (tbl, id, before) in &entries {
            let Some(json) = before else { continue };
            let obj: serde_json::Map<String, serde_json::Value> =
                serde_json::from_str(json).map_err(|e| Error::Invalid(e.to_string()))?;
            let cols: Vec<&String> = obj.keys().collect();
            // Column names come from the file; a tampered file must not be able to inject SQL.
            if cols.iter().any(|c| c.is_empty() || !c.bytes().all(|b| b.is_ascii_lowercase() || b == b'_')) {
                return invalid("damaged undo history");
            }
            let sql = format!(
                "INSERT INTO {} (rowid, {}) VALUES (?1, {})",
                table_name(tbl)?,
                cols.iter().map(|c| format!("\"{c}\"")).collect::<Vec<_>>().join(", "),
                (0..cols.len()).map(|i| format!("?{}", i + 2)).collect::<Vec<_>>().join(", ")
            );
            let mut vals: Vec<Value> = vec![Value::Integer(*id)];
            vals.extend(obj.values().map(json_to_sql));
            tx.execute(&sql, rusqlite::params_from_iter(vals))?;
        }
        tx.execute("DELETE FROM undo_log WHERE op_id = ?1", [op])?;
        tx.commit()?;
        Ok(())
    }

    pub fn setting(&self, key: &str) -> Result<Option<String>> {
        Ok(self.conn.query_row("SELECT value FROM settings WHERE key = ?1", [key], |r| r.get(0)).optional()?)
    }

    /// Settings are bookkeeping (backup dates, preferences), not undoable.
    pub fn set_setting(&mut self, key: &str, value: Option<&str>) -> Result<()> {
        self.write_untracked(|tx| {
            match value {
                Some(v) => tx.execute(
                    "INSERT INTO settings (key, value) VALUES (?1, ?2) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                    params![key, v],
                )?,
                None => tx.execute("DELETE FROM settings WHERE key = ?1", [key])?,
            };
            Ok(())
        })
    }
}

/// Only our own table names ever reach SQL text.
fn table_name(t: &str) -> Result<&'static str> {
    const TABLES: &[&str] = &[
        "accounts", "categories", "payees", "transactions", "splits", "schedules",
        "schedule_lines", "schedule_line_splits", "reconcile_sessions", "settings", "payee_links", "statement_imports",
    ];
    TABLES.iter().find(|x| **x == t).copied().ok_or_else(|| Error::Invalid(format!("unknown table {t}")))
}

fn json_to_sql(v: &serde_json::Value) -> Value {
    match v {
        serde_json::Value::Null => Value::Null,
        serde_json::Value::Number(n) => n.as_i64().map(Value::Integer).unwrap_or(Value::Null),
        serde_json::Value::String(s) => Value::Text(s.clone()),
        other => Value::Text(other.to_string()),
    }
}

/// The first column of every row: the "SELECT id FROM …" queries.
pub(crate) fn ids(c: &rusqlite::Connection, sql: &str, p: impl rusqlite::Params) -> Result<Vec<i64>> {
    let mut st = c.prepare_cached(sql)?;
    let v = st.query_map(p, |r| r.get(0))?.collect::<rusqlite::Result<_>>()?;
    Ok(v)
}

impl Tx<'_> {
    pub fn conn(&self) -> &Transaction<'_> {
        &self.tx
    }

    /// Call before updating or deleting a row.
    pub fn before(&mut self, tbl: &'static str, id: i64) -> Result<()> {
        if !self.logged.insert((tbl, id)) {
            return Ok(());
        }
        let t = table_name(tbl)?;
        let mut st = self.tx.prepare(&format!("SELECT * FROM {t} WHERE rowid = ?1"))?;
        let names: Vec<String> = st.column_names().iter().map(|s| s.to_string()).collect();
        let json = st
            .query_row([id], |r| {
                let mut m = serde_json::Map::new();
                for (i, n) in names.iter().enumerate() {
                    let v = match r.get::<_, Value>(i)? {
                        Value::Null => serde_json::Value::Null,
                        Value::Integer(x) => x.into(),
                        Value::Text(s) => s.into(),
                        // The schema has no REAL or BLOB columns.
                        Value::Real(_) | Value::Blob(_) => serde_json::Value::Null,
                    };
                    m.insert(n.clone(), v);
                }
                Ok(serde_json::Value::Object(m).to_string())
            })
            .optional()?;
        drop(st);
        let Some(json) = json else { return Err(Error::NotFound) };
        self.log(tbl, id, Some(json))
    }

    /// Call right after inserting a row.
    pub fn inserted(&mut self, tbl: &'static str, id: i64) -> Result<()> {
        if !self.logged.insert((tbl, id)) {
            return Ok(());
        }
        self.log(tbl, id, None)
    }

    fn log(&mut self, tbl: &str, id: i64, json: Option<String>) -> Result<()> {
        self.seq += 1;
        self.tx.execute(
            "INSERT INTO undo_log (op_id, seq, tbl, row_id, before_json, label) VALUES (?1, ?2, ?3, ?4, ?5, ?6)",
            params![self.op_id, self.seq, tbl, id, json, self.label],
        )?;
        Ok(())
    }

    /// INSERT and log it. `sql` must be an INSERT into `tbl`.
    pub fn insert(&mut self, tbl: &'static str, sql: &str, p: impl rusqlite::Params) -> Result<i64> {
        self.tx.execute(sql, p)?;
        let id = self.tx.last_insert_rowid();
        self.inserted(tbl, id)?;
        Ok(id)
    }

    /// Log, then run an UPDATE/DELETE on one row.
    pub fn change(&mut self, tbl: &'static str, id: i64, sql: &str, p: impl rusqlite::Params) -> Result<()> {
        self.before(tbl, id)?;
        self.tx.execute(sql, p)?;
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    #[test]
    fn a_save_waits_for_the_disk_itself() {
        let dir = tempfile::tempdir().unwrap();
        let l = super::Ledger::create(dir.path().join("t.ldg")).unwrap();
        let on = |p: &str| l.conn.pragma_query_value(None, p, |r| r.get::<_, i64>(0)).unwrap();
        assert_eq!((on("fullfsync"), on("synchronous")), (1, 2));
    }
}
