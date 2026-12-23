use chrono::NaiveDate;
use ledger_core::*;

fn d(day: u32) -> NaiveDate {
    NaiveDate::from_ymd_opt(2026, 11, day).unwrap()
}

fn setup() -> (tempfile::TempDir, Ledger, std::path::PathBuf) {
    let dir = tempfile::tempdir().unwrap();
    let mut l = Ledger::create(dir.path().join("Sam.ldg")).unwrap();
    let a = l.create_account("Checking", AccountKind::Checking).unwrap();
    l.add_transaction(&TxnInput {
        account_id: a,
        date: d(1),
        chk_no: String::new(),
        payee: "Opening".into(),
        memo: String::new(),
        cleared: Cleared::None,
        splits: vec![SplitInput { amount_cents: 10_000, ..Default::default() }],
    })
    .unwrap();
    let folder = dir.path().join("nas");
    std::fs::create_dir(&folder).unwrap();
    l.set_setting("backup.folder", Some(folder.to_str().unwrap())).unwrap();
    (dir, l, folder)
}

#[test]
fn daily_backup_due_and_not_due() {
    let (_d, mut l, folder) = setup();
    assert!(l.daily_backup_if_due(d(27)).unwrap());
    assert!(folder.join("Sam 2026-11-27.ldg").exists());
    assert!(!l.daily_backup_if_due(d(27)).unwrap(), "not due twice a day");
    assert!(l.daily_backup_if_due(d(28)).unwrap(), "due on date change");
    let s = l.backup_status(d(28)).unwrap();
    assert_eq!((s.last_success, s.days_since, s.warning), (Some(d(28)), Some(0), false));
    assert!(s.last_success_time.is_some_and(|t| t.len() == 5 && t.as_bytes()[2] == b':'), "time kept as HH:MM");
    assert_eq!((s.problem, s.kept_note.as_str()), (None, "The last 30 backups are kept"));
    assert!(s.last_success_time_text.is_some_and(|t| t.ends_with(" AM") || t.ends_with(" PM")));
    let late = l.backup_status(NaiveDate::from_ymd_opt(2026, 12, 1).unwrap()).unwrap();
    assert!(late.warning, "3 days without backup");
    assert_eq!(late.problem.as_deref(), Some("No backup for 3 days"));
    l.set_setting("backup.folder", None).unwrap();
    assert_eq!(l.backup_status(d(28)).unwrap().problem.as_deref(), Some("Backup not set up"));
}

#[test]
fn pruning_keeps_30_and_leaves_others_alone() {
    let (_d, mut l, folder) = setup();
    for i in 1..=35 {
        let day = NaiveDate::from_ymd_opt(2025, 1, 1).unwrap() + chrono::Days::new(i - 1);
        std::fs::write(folder.join(format!("Sam {day}.ldg")), b"x").unwrap();
    }
    for other in ["Sam 2025-01-01 copy.ldg", "Backup 2025-01-01.ldg", "Chris 2025-01-01.ldg", "Sam before-restore 2025-01-01 1200.ldg", "notes.txt"] {
        std::fs::write(folder.join(other), b"x").unwrap();
    }
    l.daily_backup_if_due(d(27)).unwrap();
    let names: Vec<String> = std::fs::read_dir(&folder).unwrap().map(|e| e.unwrap().file_name().to_string_lossy().into_owned()).collect();
    let ours = names.iter().filter(|n| n.starts_with("Sam 20") && n.len() == "Sam 2026-11-27.ldg".len()).count();
    assert_eq!(ours, 30);
    assert!(names.contains(&"Sam 2026-11-27.ldg".to_string()));
    assert!(!names.contains(&"Sam 2025-01-01.ldg".to_string()), "oldest pruned");
    for other in ["Sam 2025-01-01 copy.ldg", "Backup 2025-01-01.ldg", "Chris 2025-01-01.ldg", "Sam before-restore 2025-01-01 1200.ldg", "notes.txt"] {
        assert!(names.contains(&other.to_string()), "{other} kept");
    }
}

#[test]
fn an_old_backup_that_cant_be_deleted_doesnt_fail_todays() {
    let (_d, mut l, folder) = setup();
    for i in 1..=31 {
        let day = NaiveDate::from_ymd_opt(2025, 1, 1).unwrap() + chrono::Days::new(i - 1);
        std::fs::write(folder.join(format!("Sam {day}.ldg")), b"x").unwrap();
    }
    // A folder can't be removed as a file, like a backup that is locked or in use.
    std::fs::create_dir(folder.join("Sam 2024-12-31.ldg")).unwrap();
    assert!(l.daily_backup_if_due(d(27)).unwrap());
    let s = l.backup_status(d(27)).unwrap();
    assert_eq!((s.last_success, s.last_error), (Some(d(27)), None));
    assert!(!folder.join("Sam 2025-01-01.ldg").exists(), "the rest are still pruned");
    assert!(!l.daily_backup_if_due(d(27)).unwrap(), "not rewritten at the next launch");
}

#[test]
fn a_damaged_backup_is_refused() {
    let (dir, mut l, folder) = setup();
    let copy = folder.join("copy.ldg");
    l.backup_to(&copy).unwrap();
    // Break the entries-by-account index: reading entries still works, only SQLite's quick check notices.
    let c = rusqlite::Connection::open(&copy).unwrap();
    let page_size: usize = c.query_row("PRAGMA page_size", [], |r| r.get(0)).unwrap();
    let root: usize = c.query_row("SELECT rootpage FROM sqlite_master WHERE name = 'transactions_account_date'", [], |r| r.get(0)).unwrap();
    drop(c);
    let mut bytes = std::fs::read(&copy).unwrap();
    bytes[(root - 1) * page_size + 3..][..2].copy_from_slice(&200u16.to_be_bytes());
    std::fs::write(&copy, bytes).unwrap();
    let before = std::fs::read(dir.path().join("Sam.ldg")).unwrap();
    assert!(l.restore(&copy).unwrap_err().to_string().contains("damaged"));
    assert_eq!(std::fs::read(dir.path().join("Sam.ldg")).unwrap(), before, "the open file is untouched");
}

#[test]
fn missing_folder_errors_retries_and_shows_in_status() {
    let (dir, mut l, _) = setup();
    l.set_setting("backup.folder", Some(dir.path().join("asleep").to_str().unwrap())).unwrap();
    assert!(l.daily_backup_if_due(d(27)).is_err());
    let s = l.backup_status(d(27)).unwrap();
    assert_eq!(s.last_error.as_deref(), Some("Backup folder not reachable"));
    assert_eq!(s.problem.as_deref(), Some("Backup folder not reachable"), "the error is the sentence");
    assert!(s.warning);
    std::fs::create_dir(dir.path().join("asleep")).unwrap();
    assert!(l.daily_backup_if_due(d(27)).unwrap(), "retried the same day");
    assert_eq!(l.backup_status(d(27)).unwrap().last_error, None);
}

#[test]
fn restore_keeps_before_restore_copy() {
    let (dir, mut l, folder) = setup();
    let backup = folder.join("manual.ldg");
    l.backup_to(&backup).unwrap();
    let acc = l.accounts().unwrap()[0].id;
    let sav = l.create_account("Savings", AccountKind::Savings).unwrap();
    l.transfer_money(acc, sav, 2_500, d(2), "").unwrap();
    assert_eq!(l.ending_balance(acc).unwrap(), 7_500);
    l.restore(&backup).unwrap();
    assert_eq!(l.ending_balance(acc).unwrap(), 10_000);
    assert_eq!(l.accounts().unwrap().len(), 1);
    let aside: Vec<_> = std::fs::read_dir(dir.path()).unwrap().filter_map(|e| e.ok()).filter(|e| e.file_name().to_string_lossy().starts_with("Sam before-restore ")).collect();
    assert_eq!(aside.len(), 1);
    drop(l);
    let old = Ledger::open(aside[0].path()).unwrap();
    assert_eq!(old.ending_balance(acc).unwrap(), 7_500, "pre-restore copy has the newer data");
}

#[test]
fn corrupt_backup_is_refused_and_original_untouched() {
    let (dir, mut l, folder) = setup();
    let bad = folder.join("bad.ldg");
    std::fs::write(&bad, b"this is not a database at all, just text pretending").unwrap();
    let path = dir.path().join("Sam.ldg");
    let before = std::fs::read(&path).unwrap();
    assert!(l.restore(&bad).is_err());
    assert_eq!(l.accounts().unwrap().len(), 1, "still open and usable");
    drop(l);
    assert_eq!(std::fs::read(&path).unwrap(), before);
}

#[test]
fn backup_onto_the_open_file_is_refused() {
    let (dir, l, folder) = setup();
    for same in [dir.path().join("Sam.ldg"), folder.join("..").join("Sam.ldg")] {
        assert!(matches!(l.backup_to(&same), Err(Error::Invalid(_))), "{}", same.display());
    }
    assert!(!dir.path().join("Sam.ldg-partial").exists());
    assert_eq!(l.accounts().unwrap().len(), 1, "still open and usable");
    // The same name in another folder is fine.
    l.backup_to(&folder.join("Sam.ldg")).unwrap();
}

#[test]
fn restores_in_a_row_each_keep_their_own_copy() {
    let (dir, mut l, folder) = setup();
    let backup = folder.join("manual.ldg");
    l.backup_to(&backup).unwrap();
    for name in ["First", "Second", "Third"] {
        l.create_account(name, AccountKind::Savings).unwrap();
        l.restore(&backup).unwrap();
    }
    drop(l);
    let mut kept: Vec<String> = std::fs::read_dir(dir.path())
        .unwrap()
        .map(|e| e.unwrap().path())
        .filter(|p| p.file_name().unwrap().to_string_lossy().starts_with("Sam before-restore "))
        .map(|p| Ledger::open(p).unwrap().accounts().unwrap().last().unwrap().name.clone())
        .collect();
    kept.sort();
    assert_eq!(kept, ["First", "Second", "Third"]);
}

#[test]
fn undo_after_a_restore_changes_nothing() {
    let (_dir, mut l, folder) = setup();
    l.create_account("Savings", AccountKind::Savings).unwrap();
    let backup = folder.join("manual.ldg");
    l.backup_to(&backup).unwrap();
    l.restore(&backup).unwrap();
    assert!(!l.can_undo().unwrap(), "Undo would reach into the backup's own history");
    assert!(matches!(l.undo(), Err(Error::NothingToUndo)));
    assert_eq!(l.accounts().unwrap().len(), 2);
}

#[test]
fn an_empty_file_is_not_a_backup() {
    let (dir, mut l, folder) = setup();
    let empty = folder.join("empty.ldg");
    std::fs::write(&empty, b"").unwrap();
    assert!(matches!(l.restore(&empty), Err(Error::Invalid(m)) if m.contains("isn’t a Ledger backup")));
    assert_eq!(l.accounts().unwrap().len(), 1, "still the original, open");
    let left: Vec<_> = std::fs::read_dir(dir.path()).unwrap().map(|e| e.unwrap().file_name()).collect();
    assert!(!left.iter().any(|n| n.to_string_lossy().ends_with(".restore-tmp")), "{left:?}");
}

/// The file is made unchangeable (macOS `chflags uchg`), so the restore can't replace it.
#[cfg(target_os = "macos")]
#[test]
fn a_restore_that_cant_replace_the_file_leaves_it_alone() {
    let (dir, mut l, folder) = setup();
    let backup = folder.join("manual.ldg");
    l.backup_to(&backup).unwrap();
    l.create_account("After the backup", AccountKind::Savings).unwrap();
    let path = dir.path().join("Sam.ldg");
    let flag = |f: &str| assert!(std::process::Command::new("chflags").arg(f).arg(&path).status().unwrap().success());
    flag("uchg");
    let res = l.restore(&backup);
    let blank_backup = l.backup_to(&folder.join("after.ldg"));
    flag("nouchg");
    // The original is untouched and open again, not copied over and not a blank ledger.
    assert!(matches!(res, Err(Error::Io(_))), "{res:?}");
    assert_eq!(l.accounts().unwrap().len(), 2);
    assert!(blank_backup.is_ok(), "a backup of the real data");
    assert_eq!(Ledger::open(folder.join("after.ldg")).unwrap().accounts().unwrap().len(), 2);
    drop(l);
    assert_eq!(Ledger::open(&path).unwrap().accounts().unwrap().len(), 2, "nothing lost");
}

#[test]
fn back_up_now_counts_as_the_last_backup() {
    let (dir, mut l, _folder) = setup();
    assert_eq!(l.backup_status(d(27)).unwrap().last_success, None);
    l.backup_now(&dir.path().join("By hand.ldg")).unwrap();
    assert!(dir.path().join("By hand.ldg").exists());
    let today = chrono::Local::now().date_naive();
    let s = l.backup_status(today).unwrap();
    assert_eq!(s.last_success, Some(today));
    assert!(s.last_success_time.is_some());
    assert!(l.daily_backup_if_due(today).unwrap(), "the daily backup still runs: it goes to the backup folder");
}

/// Release blocker 5: two ledgers with one name replaced each other's daily backups.
#[test]
fn a_folder_with_another_ledgers_backups_is_refused() {
    let (dir, mut l, folder) = setup();
    assert!(!l.other_ledger_in(&folder).unwrap(), "empty");
    l.daily_backup_if_due(d(27)).unwrap();
    assert!(!l.other_ledger_in(&folder).unwrap(), "its own backup");
    let first = std::fs::read(folder.join("Sam 2026-11-27.ldg")).unwrap();

    let home = dir.path().join("home");
    std::fs::create_dir(&home).unwrap();
    let mut other = Ledger::create(home.join("Sam.ldg")).unwrap();
    other.set_setting("backup.folder", Some(folder.to_str().unwrap())).unwrap();
    assert!(other.other_ledger_in(&folder).unwrap(), "a new ledger, still empty");
    for day in [27, 28] {
        let e = other.daily_backup_if_due(d(day)).unwrap_err().to_string();
        assert!(e.contains("another ledger called “Sam”"), "{e}");
    }
    assert!(other.backup_status(d(28)).unwrap().problem.is_some_and(|p| p.starts_with("This folder already has backups of another ledger")));
    assert_eq!(std::fs::read(folder.join("Sam 2026-11-27.ldg")).unwrap(), first, "the first ledger's backup is untouched");
    assert!(!folder.join("Sam 2026-11-28.ldg").exists());

    // The only entry deleted since: still the same ledger.
    let t = l.register(l.accounts().unwrap()[0].id).unwrap()[0].txn.id;
    l.delete_transaction(t, true).unwrap();
    assert!(!l.other_ledger_in(&folder).unwrap());

    // The same ledger, changed since and moved to another folder, goes on.
    l.backup_to(&home.join("moved.ldg")).unwrap();
    drop(l);
    std::fs::rename(home.join("moved.ldg"), dir.path().join("Sam.ldg")).unwrap();
    let mut l = Ledger::open(dir.path().join("Sam.ldg")).unwrap();
    assert!(l.daily_backup_if_due(d(28)).unwrap());
}

fn entry(l: &mut Ledger, payee: &str) {
    let a = match l.accounts().unwrap().first() {
        Some(a) => a.id,
        None => l.create_account("Checking", AccountKind::Checking).unwrap(),
    };
    l.add_transaction(&TxnInput {
        account_id: a,
        date: d(1),
        chk_no: String::new(),
        payee: payee.into(),
        memo: String::new(),
        cleared: Cleared::None,
        splits: vec![SplitInput { amount_cents: 500, ..Default::default() }],
    })
    .unwrap();
}

/// Second review L1: "Home" and "home" are one name to a Mac or Windows folder, so one replaced the other's backup.
#[test]
fn names_that_differ_only_by_capitals_share_no_backup_folder() {
    let (dir, _l, folder) = setup();
    let (a, b) = (dir.path().join("a"), dir.path().join("b"));
    std::fs::create_dir(&a).unwrap();
    std::fs::create_dir(&b).unwrap();
    let mut first = Ledger::create(a.join("Home.ldg")).unwrap();
    entry(&mut first, "Rent");
    first.set_setting("backup.folder", Some(folder.to_str().unwrap())).unwrap();
    first.daily_backup_if_due(d(27)).unwrap();
    let kept = std::fs::read(folder.join("Home 2026-11-27.ldg")).unwrap();

    let mut second = Ledger::create(b.join("home.ldg")).unwrap();
    // Ledgers are told apart by their entries' numbers and the second they were made: not the same number here, or
    // this test's two ledgers, made in one second, would look like one.
    entry(&mut second, "Gone");
    entry(&mut second, "Groceries");
    let gone = second.register(second.accounts().unwrap()[0].id).unwrap()[0].txn.id;
    second.delete_transaction(gone, true).unwrap();
    second.set_setting("backup.folder", Some(folder.to_str().unwrap())).unwrap();
    assert!(second.other_ledger_in(&folder).unwrap());
    assert!(second.daily_backup_if_due(d(27)).is_err());
    assert_eq!(std::fs::read(folder.join("Home 2026-11-27.ldg")).unwrap(), kept, "the first ledger's backup is untouched");
    assert!(first.daily_backup_if_due(d(28)).unwrap(), "the first ledger goes on");
}

/// Second review L6: an empty ledger's backup has no entry to tell it by. Its id does.
#[test]
fn an_empty_ledgers_backup_is_not_replaced_by_another_ledger() {
    let dir = tempfile::tempdir().unwrap();
    let (a, b, folder) = (dir.path().join("a"), dir.path().join("b"), dir.path().join("nas"));
    for p in [&a, &b, &folder] {
        std::fs::create_dir(p).unwrap();
    }
    let mut empty = Ledger::create(a.join("Sam.ldg")).unwrap();
    empty.set_setting("backup.folder", Some(folder.to_str().unwrap())).unwrap();
    assert!(empty.daily_backup_if_due(d(27)).unwrap());
    let kept = std::fs::read(folder.join("Sam 2026-11-27.ldg")).unwrap();

    let mut other = Ledger::create(b.join("Sam.ldg")).unwrap();
    entry(&mut other, "Rent");
    other.set_setting("backup.folder", Some(folder.to_str().unwrap())).unwrap();
    let e = other.daily_backup_if_due(d(27)).unwrap_err().to_string();
    assert!(e.contains("another ledger called “Sam”"), "{e}");
    assert_eq!(std::fs::read(folder.join("Sam 2026-11-27.ldg")).unwrap(), kept, "the empty ledger's backup is untouched");
    assert!(empty.daily_backup_if_due(d(28)).unwrap(), "and the empty ledger is not refused the next day");
}

/// Second review L7: a ledger that can't be written to is backed up all the same, and the status says so.
#[cfg(unix)]
#[test]
fn a_read_only_ledger_is_backed_up() {
    use std::os::unix::fs::PermissionsExt;
    let (dir, l, folder) = setup();
    drop(l);
    let path = dir.path().join("Sam.ldg");
    std::fs::set_permissions(&path, std::fs::Permissions::from_mode(0o444)).unwrap();
    let mut l = Ledger::open(&path).unwrap();
    assert!(l.daily_backup_if_due(d(27)).unwrap());
    assert!(folder.join("Sam 2026-11-27.ldg").exists());
    let s = l.backup_status(d(27)).unwrap();
    assert_eq!((s.last_success, s.problem, s.warning), (Some(d(27)), None, false));
    assert!(s.last_success_time_text.is_some());
    assert!(!l.daily_backup_if_due(d(27)).unwrap(), "once a day");
    assert!(l.daily_backup_if_due(d(28)).unwrap(), "and again the next day");
    assert!(Ledger::open(folder.join("Sam 2026-11-28.ldg")).is_ok());
    std::fs::set_permissions(&path, std::fs::Permissions::from_mode(0o644)).unwrap();
}

/// Second review L5: after a sync service replaced the open file, the daily backup stops. The status says why.
#[cfg(unix)]
#[test]
fn a_replaced_file_says_why_it_isnt_backed_up() {
    let (dir, mut l, folder) = setup();
    l.daily_backup_if_due(d(1)).unwrap();
    let path = dir.path().join("Sam.ldg");
    std::fs::copy(&path, dir.path().join("incoming")).unwrap();
    std::fs::rename(dir.path().join("incoming"), &path).unwrap();
    assert!(l.daily_backup_if_due(d(27)).is_err());
    assert!(!folder.join("Sam 2026-11-27.ldg").exists());
    let s = l.backup_status(d(27)).unwrap();
    assert!(s.problem.is_some_and(|p| p.contains("was replaced by another copy")));
}
