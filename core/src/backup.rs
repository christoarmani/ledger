//! Back Up Now, the daily automatic backup, backup status and restore.
//! Settings: ledger.id, backup.folder, backup.last_auto_date, backup.last_success_date, backup.last_success_time, backup.last_error.

use crate::ledger::{invalid, Error, Ledger, Result};
use chrono::{Local, NaiveDate};
use rusqlite::{backup::Backup, Connection, OpenFlags, OptionalExtension};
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
    /// The one sentence both apps show when something is wrong (N9): "Backup not set up", the last error,
    /// "No backup for 4 days" or "Not backed up yet". None when all is well.
    pub problem: Option<String>,
    /// That backup's time as both apps show it ("1:05 PM"); None when no time was kept.
    pub last_success_time_text: Option<String>,
    /// "The last 30 backups are kept"
    pub kept_note: String,
}

/// "13:05" → "1:05 PM". None for anything that isn't HH:MM.
fn time_text(hhmm: &str) -> Option<String> {
    let (h, m) = hhmm.split_once(':')?;
    let (h, m): (u32, u32) = (h.parse().ok()?, m.parse().ok()?);
    (h < 24 && m < 60).then(|| format!("{}:{m:02} {}", (h + 11) % 12 + 1, if h < 12 { "AM" } else { "PM" }))
}

impl Ledger {
    /// "Sam" from "Sam.ldg".
    pub fn owner(&self) -> String {
        self.path.file_stem().map(|s| s.to_string_lossy().into_owned()).unwrap_or_else(|| "Ledger".into())
    }

    /// True when `p` is the file that is open. Nothing may be written over it.
    pub(crate) fn is_open_file(&self, p: &Path) -> bool {
        // Compared without capitals: Windows and Mac treat sam.ldg and Sam.ldg as one file.
        let real = |p: &Path| std::fs::canonicalize(p).ok().map(|p| p.to_string_lossy().to_lowercase());
        real(p).is_some_and(|d| Some(d) == real(&self.path))
    }

    /// Copies the open file to `dest` with SQLite's online backup (safe while open). Overwrites `dest`,
    /// unless that is the open file itself.
    pub fn backup_to(&self, dest: &Path) -> Result<()> {
        // After a failed restore the file may be closed; a backup of that would be empty.
        if self.conn.path().is_none_or(str::is_empty) {
            return invalid("No file is open, so there’s nothing to back up.");
        }
        if self.is_open_file(dest) {
            return invalid("That’s the file you have open. A backup needs its own name or folder.");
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

    /// Back Up Now: a copy to a place the user chose, which counts as the last backup too (Chris, 2026-12-05).
    pub fn backup_now(&mut self, dest: &Path) -> Result<()> {
        self.backup_to(dest)?;
        if self.replaced() {
            return Ok(()); // the copy is made; there is no file left to record it in
        }
        self.record_backup(&Local::now().date_naive().to_string())
    }

    fn record_backup(&mut self, day: &str) -> Result<()> {
        self.set_setting("backup.last_success_date", Some(day))?;
        self.set_setting("backup.last_success_time", Some(&Local::now().format("%H:%M").to_string()))
    }

    /// True when the daily backups in `folder` under this file's name are another ledger's: this one's would replace them.
    /// Asked when a folder is chosen; the daily backup checks it again. Only the newest one that can be read is looked at.
    pub fn other_ledger_in(&self, folder: &Path) -> Result<bool> {
        for (_, p) in dailies(folder, &self.owner()).into_iter().rev() {
            if let Some(other) = self.is_other_ledger(&p)? {
                return Ok(other);
            }
        }
        Ok(false)
    }

    /// Whether the ledger at `path` isn't this one, or an older or newer copy of it: neither its id (kept in
    /// the file from its first daily backup on) nor any entry is the same, by its number and the second it was made. None if `path` can't be read or has no entries to tell by.
    fn is_other_ledger(&self, path: &Path) -> Result<Option<bool>> {
        let mut mine = self.conn.prepare("SELECT 1 FROM transactions WHERE id = ?1 AND created_at = ?2")?;
        let my_id = self.setting("ledger.id")?;
        // The other file's errors only mean it can't be told apart; this file's are returned.
        let read = (|| {
            let c = Connection::open_with_flags(path, OpenFlags::SQLITE_OPEN_READ_ONLY | OpenFlags::SQLITE_OPEN_NO_MUTEX)?;
            let id: Option<String> = c.query_row("SELECT value FROM settings WHERE key = 'ledger.id'", [], |r| r.get(0)).optional()?;
            if id.is_some() && id == my_id {
                return Ok(Ok(Some(false)));
            }
            let mut st = c.prepare("SELECT id, created_at FROM transactions ORDER BY id")?;
            let mut rows = st.query([])?;
            let mut other = None;
            while let Some(r) = rows.next()? {
                let same = mine.query_row((r.get::<_, i64>(0)?, r.get::<_, String>(1)?), |_| Ok(())).optional();
                match same {
                    Ok(None) => other = Some(true),
                    Ok(Some(())) => return Ok(Ok(Some(false))),
                    Err(e) => return Ok(Err(e.into())),
                }
            }
            // No entry to tell by (an empty ledger): two different ids are two ledgers.
            Ok::<_, rusqlite::Error>(Ok(other.or((id.is_some() && my_id.is_some()).then_some(true))))
        })();
        read.unwrap_or(Ok(None))
    }

    /// Runs the daily backup if it hasn't run today. Returns Ok(true) if a backup was written.
    /// A failure (folder not reachable) is saved in backup.last_error and retried on the next call.
    pub fn daily_backup_if_due(&mut self, today: NaiveDate) -> Result<bool> {
        let Some(folder) = self.setting("backup.folder")? else { return Ok(false) };
        let today_s = today.to_string();
        if self.setting("backup.last_auto_date")?.as_deref() == Some(today_s.as_str()) {
            return Ok(false);
        }
        if matches!(&self.unrecorded_backup, Some(Ok((day, _))) if *day == today_s) {
            return Ok(false);
        }
        // Or an old copy would take the place of today's good backup. Nothing can be saved in a replaced file, so
        // the reason is kept here for the status line: the backups would otherwise just stop without a word.
        if let Err(e) = self.check_not_replaced() {
            self.unrecorded_backup = Some(Err(e.to_string()));
            return Err(e);
        }
        if self.setting("ledger.id")?.is_none() {
            let id: String = self.conn.query_row("SELECT lower(hex(randomblob(16)))", [], |r| r.get(0))?;
            // A read-only file can't keep an id. Its backup is made all the same, told apart by its entries.
            let _ = self.set_setting("ledger.id", Some(&id));
        }
        let folder = PathBuf::from(folder);
        let owner = self.owner();
        let res = if folder.is_dir() {
            self.other_ledger_in(&folder).and_then(|other| {
                if other {
                    return invalid(format!("This folder already has backups of another ledger called “{owner}”. Choose a different folder so they don’t replace each other."));
                }
                self.backup_to(&folder.join(format!("{owner} {today_s}.ldg")))?;
                self.prune(&folder, &owner);
                Ok(())
            })
        } else {
            invalid("Backup folder not reachable")
        };
        match res {
            Ok(()) => {
                let time = Local::now().format("%H:%M").to_string();
                let kept = self
                    .set_setting("backup.last_auto_date", Some(&today_s))
                    .and_then(|_| self.record_backup(&today_s))
                    .and_then(|_| self.set_setting("backup.last_error", None));
                // A read-only file can't remember its backup: this does, until the file is closed.
                self.unrecorded_backup = kept.is_err().then_some(Ok((today_s, time)));
                Ok(true)
            }
            Err(e) => {
                let msg = match &e {
                    Error::Invalid(m) => m.clone(),
                    other => format!("Backup failed: {other}"),
                };
                if self.set_setting("backup.last_error", Some(&msg)).is_err() {
                    self.unrecorded_backup = Some(Err(msg));
                }
                Err(e)
            }
        }
    }

    pub fn backup_status(&self, today: NaiveDate) -> Result<BackupStatus> {
        // What the file couldn't keep itself comes first: it is the newest.
        let (made, failed) = match &self.unrecorded_backup {
            Some(Ok(made)) => (Some(made.clone()), None),
            Some(Err(why)) => (None, Some(why.clone())),
            None => (None, None),
        };
        let unrecorded = made.is_some();
        let (day, time) = match made {
            Some((day, time)) => (Some(day), Some(time)),
            None => (self.setting("backup.last_success_date")?, self.setting("backup.last_success_time")?),
        };
        let last_success = day.and_then(|s| s.parse().ok());
        let days_since = last_success.map(|d: NaiveDate| (today - d).num_days());
        let folder_set = self.setting("backup.folder")?.is_some();
        let last_error = if unrecorded { None } else { failed.or(self.setting("backup.last_error")?) };
        let warning = folder_set && days_since.is_none_or(|d| d > WARN_AFTER_DAYS - 1);
        let problem = if !folder_set {
            Some("Backup not set up".to_string())
        } else if let Some(e) = &last_error {
            Some(e.clone())
        } else if warning {
            Some(days_since.map_or("Not backed up yet".to_string(), |n| format!("No backup for {n} days")))
        } else {
            None
        };
        let last_success_time = time;
        Ok(BackupStatus {
            last_success,
            last_success_time_text: last_success_time.as_deref().and_then(time_text),
            last_success_time,
            days_since,
            last_error,
            warning,
            problem,
            kept_note: format!("The last {KEEP} backups are kept"),
        })
    }

    /// Replaces this file with the backup at `from`. The current file is first copied beside it as
    /// "<Owner> before-restore YYYY-MM-DD HHMMSS.ldg" so the restore can be undone.
    /// On any failure this object still holds the original file, open.
    pub fn restore(&mut self, from: &Path) -> Result<()> {
        self.check_not_replaced()?; // the copy kept aside would be the other file, not this one
        let path = self.path.clone();
        let dir = path.parent().unwrap_or(Path::new(".")).to_path_buf();
        // 1. Validate a copy of the backup (opening may migrate it; the original backup stays untouched).
        let staged = dir.join(format!("{}.restore-tmp", self.owner()));
        let _ = std::fs::remove_file(&staged);
        if let Err(e) = std::fs::copy(from, &staged) {
            let _ = std::fs::remove_file(&staged); // a full disk can leave part of it
            return Err(e.into());
        }
        // Opening an empty file would turn it into a new, empty ledger, so it must already be one.
        let version = Connection::open(&staged).and_then(|c| c.pragma_query_value(None, "user_version", |r| r.get::<_, i64>(0)));
        if !matches!(version, Ok(v) if v > 0) {
            let _ = std::fs::remove_file(&staged);
            return invalid("That file isn’t a Ledger backup.");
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
            return Err(Error::Invalid(format!("That backup can’t be used: {e}")));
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

    /// Keeps the newest 30 daily backups; another ledger's are left alone. Best effort: an old one that can't be deleted (in use,
    /// locked) is tried again next time, and today's backup still counts as done.
    fn prune(&self, folder: &Path, owner: &str) {
        let ours = dailies(folder, owner);
        let extra = ours.len().saturating_sub(KEEP);
        for (_, p) in ours.into_iter().take(extra) {
            if !matches!(self.is_other_ledger(&p), Ok(Some(true))) {
                let _ = std::fs::remove_file(p);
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
        "The restore didn’t work, and Ledger couldn’t open \"{}\" again ({e}). Your data is still in that file{copy}. Close Ledger and open the file again.",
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

/// SQLite's quick check: the file's pages are sound (the money checks can't see a damaged index).
fn quick_check(c: &Connection) -> Result<()> {
    let first: String = c.query_row("PRAGMA quick_check", [], |r| r.get(0))?;
    if first != "ok" {
        return invalid("The file is damaged.");
    }
    Ok(())
}

/// The daily backups in `folder`, oldest first: only names exactly "<Owner> YYYY-MM-DD.ldg".
/// The owner is compared without capitals: Windows and Mac treat "home 2026-12-01.ldg" and "Home 2026-12-01.ldg" as one file.
fn dailies(folder: &Path, owner: &str) -> Vec<(NaiveDate, PathBuf)> {
    let owner = &owner.to_lowercase();
    let Ok(entries) = std::fs::read_dir(folder) else { return vec![] };
    let mut ours: Vec<(NaiveDate, PathBuf)> = entries
        .filter_map(|e| e.ok())
        .filter_map(|e| {
            let name = e.file_name().to_string_lossy().to_lowercase();
            let date = name.strip_prefix(owner.as_str())?.strip_prefix(' ')?.strip_suffix(".ldg")?;
            let ok = date.len() == 10 && date.as_bytes().iter().enumerate().all(|(i, b)| if i == 4 || i == 7 { *b == b'-' } else { b.is_ascii_digit() });
            Some((NaiveDate::parse_from_str(date, "%Y-%m-%d").ok().filter(|_| ok)?, e.path()))
        })
        .collect();
    ours.sort();
    ours
}

#[cfg(test)]
mod tests {
    #[test]
    fn time_text() {
        for (t, s) in [("00:05", "12:05 AM"), ("09:30", "9:30 AM"), ("12:00", "12:00 PM"), ("23:59", "11:59 PM")] {
            assert_eq!(super::time_text(t).as_deref(), Some(s), "{t}");
        }
        assert_eq!(super::time_text("noon"), None);
        assert_eq!(super::time_text("25:00"), None);
    }
}
