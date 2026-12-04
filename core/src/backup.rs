//! Back Up Now, the daily automatic backup, backup status and restore.
//! Settings: backup.folder, backup.last_auto_date, backup.last_success_date, backup.last_success_time, backup.last_error.

use crate::ledger::{invalid, Error, Ledger, Result};
use chrono::{Local, NaiveDate};
use rusqlite::{backup::Backup, Connection};
use std::path::{Path, PathBuf};
use std::time::Duration;

const KEEP: usize = 30;
const WARN_AFTER_DAYS: i64 = 3;

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct BackupStatus {
    pub last_success: Option<NaiveDate>,
    /// Local time of that backup as 24-hour "HH:MM"; None for backups made before times were kept.
    pub last_success_time: Option<String>,
    pub days_since: Option<i64>,
    pub last_error: Option<String>,
    /// True after 3 days without a successful backup (or none ever, once a folder is set).
    pub warning: bool,
}

impl Ledger {
    /// "Sam" from "Sam.ldg".
    pub fn owner(&self) -> String {
        self.path.file_stem().map(|s| s.to_string_lossy().into_owned()).unwrap_or_else(|| "Ledger".into())
    }

    /// Copies the open file to `dest` with SQLite's online backup (safe while open). Overwrites `dest`,
    /// unless that is the open file itself.
    pub fn backup_to(&self, dest: &Path) -> Result<()> {
        // After a failed restore the file may be closed; a backup of that would be empty.
        if self.conn.path().is_none_or(str::is_empty) {
            return invalid("No file is open, so there's nothing to back up.");
        }
        // Compared without capitals: Windows and Mac treat sam.ldg and Sam.ldg as one file.
        let real = |p: &Path| std::fs::canonicalize(p).ok().map(|p| p.to_string_lossy().to_lowercase());
        if real(dest).is_some_and(|d| Some(d) == real(&self.path)) {
            return invalid("That's the file you have open. A backup needs its own name or folder.");
        }
        // Write to a temp name first so a failed copy never leaves a half-written backup under the real name.
        let tmp = dest.with_extension("ldg-partial");
        let res = (|| {
            let mut out = Connection::open(&tmp)?;
            Backup::new(&self.conn, &mut out)?.run_to_completion(256, Duration::ZERO, None)?;
            quick_check(&out)?;
            drop(out);
            std::fs::rename(&tmp, dest)?;
            Ok(())
        })();
        if res.is_err() {
            let _ = std::fs::remove_file(&tmp);
        }
        res
    }

    /// Runs the daily backup if it hasn't run today. Returns Ok(true) if a backup was written.
    /// A failure (folder not reachable) is saved in backup.last_error and retried on the next call.
    pub fn daily_backup_if_due(&mut self, today: NaiveDate) -> Result<bool> {
        let Some(folder) = self.setting("backup.folder")? else { return Ok(false) };
        let today_s = today.to_string();
        if self.setting("backup.last_auto_date")?.as_deref() == Some(today_s.as_str()) {
            return Ok(false);
        }
        let folder = PathBuf::from(folder);
        let owner = self.owner();
        let res = if folder.is_dir() {
            self.backup_to(&folder.join(format!("{owner} {today_s}.ldg"))).map(|_| prune(&folder, &owner))
        } else {
            invalid("Backup folder not reachable")
        };
        match res {
            Ok(()) => {
                self.set_setting("backup.last_auto_date", Some(&today_s))?;
                self.set_setting("backup.last_success_date", Some(&today_s))?;
                self.set_setting("backup.last_success_time", Some(&Local::now().format("%H:%M").to_string()))?;
                self.set_setting("backup.last_error", None)?;
                Ok(true)
            }
            Err(e) => {
                let msg = match &e {
                    Error::Invalid(m) => m.clone(),
                    other => format!("Backup failed: {other}"),
                };
                self.set_setting("backup.last_error", Some(&msg))?;
                Err(e)
            }
        }
    }

    pub fn backup_status(&self, today: NaiveDate) -> Result<BackupStatus> {
        let last_success = self.setting("backup.last_success_date")?.and_then(|s| s.parse().ok());
        let days_since = last_success.map(|d: NaiveDate| (today - d).num_days());
        let folder_set = self.setting("backup.folder")?.is_some();
        Ok(BackupStatus {
            last_success,
            last_success_time: self.setting("backup.last_success_time")?,
            days_since,
            last_error: self.setting("backup.last_error")?,
            warning: folder_set && days_since.is_none_or(|d| d > WARN_AFTER_DAYS - 1),
        })
    }

    /// Replaces this file with the backup at `from`. The current file is first copied beside it as
    /// "<Owner> before-restore YYYY-MM-DD HHMMSS.ldg" so the restore can be undone.
    /// On any failure this object still holds the original file, open.
    pub fn restore(&mut self, from: &Path) -> Result<()> {
        let path = self.path.clone();
        let dir = path.parent().unwrap_or(Path::new(".")).to_path_buf();
        // 1. Validate a copy of the backup (opening may migrate it; the original backup stays untouched).
        let staged = dir.join(format!("{}.restore-tmp", self.owner()));
        let _ = std::fs::remove_file(&staged);
        std::fs::copy(from, &staged)?;
        // Opening an empty file would turn it into a new, empty ledger, so it must already be one.
        let version = Connection::open(&staged).and_then(|c| c.pragma_query_value(None, "user_version", |r| r.get::<_, i64>(0)));
        if !matches!(version, Ok(v) if v > 0) {
            let _ = std::fs::remove_file(&staged);
            return invalid("That file isn't a Ledger backup.");
        }
        // The backup's Undo history belongs to the backup: after a restore, Undo would reverse a change made before it.
        let valid = Ledger::open(&staged).and_then(|l| {
            quick_check(&l.conn)?;
            l.check_consistency()?;
            l.conn.execute("DELETE FROM undo_log", [])?;
            Ok(())
        });
        if let Err(e) = valid {
            // Nothing was closed or changed yet.
            let _ = std::fs::remove_file(&staged);
            return Err(Error::Invalid(format!("That backup can't be used: {e}")));
        }
        // 2. Close the current file (Windows can't replace an open file).
        let owner = self.owner();
        drop(std::mem::replace(&mut self.conn, Connection::open_in_memory()?));
        // 3. Keep the current file aside.
        let aside = unused(&dir, &format!("{owner} before-restore {}", Local::now().format("%Y-%m-%d %H%M%S")));
        if let Err(e) = std::fs::copy(&path, &aside) {
            let _ = std::fs::remove_file(&staged);
            let _ = std::fs::remove_file(&aside);
            return self.reopen_after(e.into(), None);
        }
        // 4. Replace and reopen.
        if let Err(e) = std::fs::rename(&staged, &path) {
            // Nothing was replaced, so the original is still there as it was: open it again, don't copy over it.
            let _ = std::fs::remove_file(&staged);
            return self.reopen_after(e.into(), Some(&aside));
        }
        match Ledger::open(&path) {
            Ok(l) => {
                *self = l;
                Ok(())
            }
            Err(e) => {
                // The backup is in place but won't open: put the original back.
                if let Err(copy) = std::fs::copy(&aside, &path) {
                    return Err(stuck(&path, Some(&aside), copy.into()));
                }
                self.reopen_after(e, Some(&aside))
            }
        }
    }

    /// After a failed restore: opens this file again and returns `err`. If even that fails, this object stays closed
    /// (no backup can be written from it) and the message says where the data is.
    fn reopen_after(&mut self, err: Error, aside: Option<&Path>) -> Result<()> {
        match Ledger::open(&self.path) {
            Ok(l) => {
                *self = l;
                Err(err)
            }
            Err(e) => Err(stuck(&self.path, aside, e)),
        }
    }
}

fn stuck(path: &Path, aside: Option<&Path>, e: Error) -> Error {
    let name = |p: &Path| p.file_name().map(|n| n.to_string_lossy().into_owned()).unwrap_or_default();
    let copy = aside.map(|a| format!(", and a copy is in \"{}\"", name(a))).unwrap_or_default();
    Error::Invalid(format!(
        "The restore didn't work, and Ledger couldn't open \"{}\" again ({e}). Your data is still in that file{copy}. Close Ledger and open the file again.",
        name(path)
    ))
}

/// "<stem>.ldg", or "<stem> (2).ldg" and so on if that exists. Never an existing file.
fn unused(dir: &Path, stem: &str) -> PathBuf {
    let mut p = dir.join(format!("{stem}.ldg"));
    let mut n = 2;
    while p.exists() {
        p = dir.join(format!("{stem} ({n}).ldg"));
        n += 1;
    }
    p
}

/// Deletes the oldest automatic backups beyond 30. Only names exactly "<Owner> YYYY-MM-DD.ldg" are touched.
/// SQLite's quick check: the file's pages are sound (the money checks can't see a damaged index).
fn quick_check(c: &Connection) -> Result<()> {
    let first: String = c.query_row("PRAGMA quick_check", [], |r| r.get(0))?;
    if first != "ok" {
        return invalid("The file is damaged.");
    }
    Ok(())
}

/// Keeps the newest 30 daily backups. Best effort: an old one that can't be deleted (in use, locked) is tried again next
/// time, and today's backup still counts as done.
fn prune(folder: &Path, owner: &str) {
    let Ok(entries) = std::fs::read_dir(folder) else { return };
    let mut ours: Vec<(NaiveDate, PathBuf)> = entries
        .filter_map(|e| e.ok())
        .filter_map(|e| {
            let name = e.file_name().to_string_lossy().into_owned();
            let date = name.strip_prefix(owner)?.strip_prefix(' ')?.strip_suffix(".ldg")?;
            let ok = date.len() == 10 && date.as_bytes().iter().enumerate().all(|(i, b)| if i == 4 || i == 7 { *b == b'-' } else { b.is_ascii_digit() });
            Some((NaiveDate::parse_from_str(date, "%Y-%m-%d").ok().filter(|_| ok)?, e.path()))
        })
        .collect();
    ours.sort();
    let extra = ours.len().saturating_sub(KEEP);
    for (_, p) in ours.into_iter().take(extra) {
        let _ = std::fs::remove_file(p);
    }
}
