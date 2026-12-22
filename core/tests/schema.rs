use ledger_core::{AccountKind, Error, Ledger};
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
        assert_eq!(l.schema_version().unwrap(), 5);
        l.set_setting("k", Some("v")).unwrap();
    }
    let l = Ledger::open(&p).unwrap();
    assert_eq!(l.schema_version().unwrap(), 5);
    assert_eq!(l.setting("k").unwrap().as_deref(), Some("v"));
    drop(l);
    let l = Ledger::open(&p).unwrap();
    assert_eq!(l.schema_version().unwrap(), 5);
    match Ledger::create(&p) {
        Err(Error::Invalid(m)) => assert_eq!(m, "Choose a name that isn’t used yet.", "no path in the message"),
        other => panic!("create must not overwrite: {:?}", other.map(|_| ())),
    }
}

#[test]
fn core_version_follows_the_file_format() {
    let (_d, p) = tmp();
    let v = Ledger::create(&p).unwrap().schema_version().unwrap();
    assert!(ledger_core::ffi::core_version().starts_with(&format!("0.{v}.")), "a new migration bumps the core version in core/Cargo.toml (N23)");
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

/// A 0-byte file (left by a sync or a full disk) used to open as a new, empty ledger.
#[test]
fn an_empty_file_is_not_a_ledger() {
    let (_d, p) = tmp();
    std::fs::write(&p, b"").unwrap();
    assert!(matches!(Ledger::open(&p), Err(Error::Invalid(m)) if m == "not a Ledger file"));
    assert_eq!(std::fs::metadata(&p).unwrap().len(), 0, "left as it was");
}

/// Another app's database got Ledger's tables when its version number happened to fit.
#[test]
fn another_apps_database_is_refused_and_unchanged() {
    for version in [0, 1, 4, 5] {
        let (_d, p) = tmp();
        let c = Connection::open(&p).unwrap();
        c.execute_batch(&format!("CREATE TABLE photos (id INTEGER); PRAGMA user_version = {version};")).unwrap();
        drop(c);
        let before = std::fs::read(&p).unwrap();
        assert!(matches!(Ledger::open(&p), Err(Error::Invalid(m)) if m == "not a Ledger file"), "version {version}");
        assert_eq!(std::fs::read(&p).unwrap(), before, "version {version}");
    }
}

/// A sync service puts its own copy in the open file's place. Saves used to succeed and vanish when Ledger closed.
#[cfg(unix)]
#[test]
fn saving_stops_when_the_file_was_replaced() {
    let (d, p) = tmp();
    let mut l = Ledger::create(&p).unwrap();
    let copy = d.path().join("synced.ldg");
    l.backup_to(&copy).unwrap();
    l.create_account("Before", AccountKind::Checking).unwrap();
    std::fs::rename(&copy, &p).unwrap();
    for r in [l.create_account("After", AccountKind::Checking).map(|_| ()), l.set_setting("k", None), l.undo(), l.restore(&p)] {
        assert!(matches!(r, Err(Error::Invalid(m)) if m.contains("“Test.ldg” was replaced")));
    }
    let kept = d.path().join("kept.ldg");
    l.backup_now(&kept).unwrap();
    assert_eq!(Ledger::open(&kept).unwrap().accounts().unwrap().len(), 1, "what was open can still be saved elsewhere");
    drop(l);
    Ledger::open(&p).unwrap();
}

#[cfg(unix)]
#[test]
fn the_daily_backup_keeps_todays_good_copy_when_the_file_was_replaced() {
    let (d, p) = tmp();
    let mut l = Ledger::create(&p).unwrap();
    let folder = d.path().join("backups");
    std::fs::create_dir(&folder).unwrap();
    l.set_setting("backup.folder", Some(folder.to_str().unwrap())).unwrap();
    let other = d.path().join("synced.ldg");
    l.backup_to(&other).unwrap();
    std::fs::rename(&other, &p).unwrap();
    let today = folder.join("Test 2026-12-22.ldg");
    std::fs::write(&today, "made by the other copy").unwrap();
    assert!(l.daily_backup_if_due("2026-12-22".parse().unwrap()).is_err());
    assert_eq!(std::fs::read(&today).unwrap(), b"made by the other copy");
}

/// The disk filled up while the file was being made (here: its journal can't be written).
#[test]
fn a_new_file_that_failed_leaves_nothing_behind() {
    let (d, p) = tmp();
    let block = d.path().join("Test.ldg-journal");
    std::fs::create_dir(&block).unwrap();
    assert!(Ledger::create(&p).is_err());
    assert!(!p.exists());
    std::fs::remove_dir(&block).unwrap();
    Ledger::create(&p).unwrap();
}

/// Renamed in the Finder while open: the open file still has a name, so saving goes on and nothing is lost.
#[cfg(unix)]
#[test]
fn saving_goes_on_when_the_file_was_renamed() {
    let (d, p) = tmp();
    let mut l = Ledger::create(&p).unwrap();
    l.create_account("Before", AccountKind::Checking).unwrap();
    let new = d.path().join("Renamed.ldg");
    std::fs::rename(&p, &new).unwrap();
    l.create_account("After", AccountKind::Checking).unwrap();
    drop(l);
    assert_eq!(Ledger::open(&new).unwrap().accounts().unwrap().len(), 2);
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
        .mutate("New Account", |t| t.insert("accounts", "INSERT INTO accounts (name, kind) VALUES ('A', 'cash')", []))
        .unwrap();
    l.mutate("Rename Account", |t| t.change("accounts", id, "UPDATE accounts SET name = 'B' WHERE id = ?1", [id])).unwrap();
    let name = |l: &Ledger| l.accounts().unwrap().into_iter().find(|a| a.id == id).map(|a| a.name);
    assert_eq!(name(&l).as_deref(), Some("B"));
    l.undo().unwrap();
    assert_eq!(name(&l).as_deref(), Some("A"));
    l.undo().unwrap();
    assert_eq!(name(&l), None);
    assert!(matches!(l.undo(), Err(Error::NothingToUndo)));
}

#[test]
fn version_2_file_gets_the_balance_indexes() {
    let (_d, p) = tmp();
    {
        let c = Connection::open(&p).unwrap();
        c.execute_batch(include_str!("../migrations/0001_init.sql")).unwrap();
        c.execute_batch(include_str!("../migrations/0002_payee_transfer.sql")).unwrap();
        c.pragma_update(None, "user_version", 2).unwrap();
    }
    let l = Ledger::open(&p).unwrap();
    assert_eq!(l.schema_version().unwrap(), 5);
    drop(l);
    let c = Connection::open(&p).unwrap();
    let cols = |idx: &str| -> Vec<String> {
        let mut st = c.prepare(&format!("PRAGMA index_info({idx})")).unwrap();
        st.query_map([], |r| r.get(2)).unwrap().map(|x| x.unwrap()).collect()
    };
    assert_eq!(cols("splits_transaction"), ["transaction_id", "amount_cents"]);
    assert_eq!(cols("transactions_account_cleared"), ["account_id", "cleared"]);
}

#[test]
fn undo_is_named_for_the_edit_menu() {
    let (_d, p) = tmp();
    let mut l = Ledger::create(&p).unwrap();
    assert_eq!(l.undo_label().unwrap(), None);
    let id = l.create_account("Checking", AccountKind::Checking).unwrap();
    l.rename_account(id, "Main").unwrap();
    assert_eq!(l.undo_label().unwrap().as_deref(), Some("Rename Account"));
    l.undo().unwrap();
    assert_eq!(l.undo_label().unwrap().as_deref(), Some("New Account"));
    l.set_account_closed(id, true).unwrap();
    assert_eq!(l.undo_label().unwrap().as_deref(), Some("Close Account"));
    drop(l);
    // A change made before version 4 has no name.
    Connection::open(&p).unwrap().execute("UPDATE undo_log SET label = NULL", []).unwrap();
    assert_eq!(Ledger::open(&p).unwrap().undo_label().unwrap().as_deref(), Some(""));
}

/// Database errors people meet are said plainly.
#[test]
fn plain_messages_for_damaged_and_read_only_files() {
    let (_d, p) = tmp();
    std::fs::write(&p, "just some text, long enough to be looked at".repeat(40)).unwrap();
    assert_eq!(Ledger::open(&p).err().unwrap().to_string(), "not a Ledger file");
    std::fs::remove_file(&p).unwrap();
    drop(Ledger::create(&p).unwrap());
    let mut ro = std::fs::metadata(&p).unwrap().permissions();
    ro.set_readonly(true);
    std::fs::set_permissions(&p, ro).unwrap();
    let mut l = Ledger::open(&p).unwrap(); // looking is fine
    assert_eq!(l.create_account("A", AccountKind::Checking).unwrap_err().to_string(), "The file can’t be changed: it or its folder is read-only.");
}
