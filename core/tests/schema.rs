use ledger_core::{Error, Ledger};
use rusqlite::Connection;

fn tmp() -> (tempfile::TempDir, std::path::PathBuf) {
    let d = tempfile::tempdir().unwrap();
    let p = d.path().join("Test.ldg");
    (d, p)
}

#[test]
fn create_open_roundtrip_and_migration_idempotent() {
    let (_d, p) = tmp();
    {
        let mut l = Ledger::create(&p).unwrap();
        assert_eq!(l.schema_version().unwrap(), 1);
        l.set_setting("k", Some("v")).unwrap();
    }
    let l = Ledger::open(&p).unwrap();
    assert_eq!(l.schema_version().unwrap(), 1);
    assert_eq!(l.setting("k").unwrap().as_deref(), Some("v"));
    drop(l);
    let l = Ledger::open(&p).unwrap();
    assert_eq!(l.schema_version().unwrap(), 1);
    assert!(Ledger::create(&p).is_err(), "create must not overwrite");
}

#[test]
fn second_open_is_already_open() {
    let (_d, p) = tmp();
    let _l = Ledger::create(&p).unwrap();
    assert!(matches!(Ledger::open(&p), Err(Error::AlreadyOpen)));
}

#[test]
fn newer_file_is_refused() {
    let (_d, p) = tmp();
    drop(Ledger::create(&p).unwrap());
    Connection::open(&p).unwrap().pragma_update(None, "user_version", 99).unwrap();
    assert!(matches!(Ledger::open(&p), Err(Error::TooNew)));
}

#[test]
fn check_constraints() {
    let (_d, p) = tmp();
    drop(Ledger::create(&p).unwrap());
    let c = Connection::open(&p).unwrap();
    c.execute_batch(
        "INSERT INTO accounts (id, name, kind) VALUES (1, 'Checking', 'checking');
         INSERT INTO categories (id, name, kind) VALUES (1, 'Food', 'expense');
         INSERT INTO transactions (id, account_id, date) VALUES (1, 1, '2026-01-01');",
    )
    .unwrap();
    assert!(c.execute("INSERT INTO accounts (name, kind) VALUES ('X', 'loan')", []).is_err());
    assert!(c.execute("INSERT INTO accounts (name, kind) VALUES ('Checking', 'cash')", []).is_err());
    assert!(c
        .execute("INSERT INTO splits (transaction_id, category_id, transfer_account_id, amount_cents) VALUES (1, 1, 1, 5)", [])
        .is_err());
    assert!(c.execute("UPDATE transactions SET cleared = 'maybe' WHERE id = 1", []).is_err());
    assert!(c.execute("INSERT INTO categories (name, kind) VALUES ('Food', 'expense')", []).is_err());
}

#[test]
fn mutate_and_undo() {
    let (_d, p) = tmp();
    let mut l = Ledger::create(&p).unwrap();
    let id = l
        .mutate(|t| t.insert("accounts", "INSERT INTO accounts (name, kind) VALUES ('A', 'cash')", []))
        .unwrap();
    l.mutate(|t| t.change("accounts", id, "UPDATE accounts SET name = 'B' WHERE id = ?1", [id])).unwrap();
    let name = |l: &Ledger| l.accounts().unwrap().into_iter().find(|a| a.id == id).map(|a| a.name);
    assert_eq!(name(&l).as_deref(), Some("B"));
    l.undo().unwrap();
    assert_eq!(name(&l).as_deref(), Some("A"));
    l.undo().unwrap();
    assert_eq!(name(&l), None);
    assert!(matches!(l.undo(), Err(Error::NothingToUndo)));
}
