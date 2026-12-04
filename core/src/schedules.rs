//! Scheduled transactions: entered automatically on the due date, catching up missed ones.

use crate::ledger::{invalid, Error, Ledger, Result, Tx};
use crate::register::{self, add_in, load_txn, Cleared, SplitInput, Txn, TxnInput};
use chrono::{Datelike, Months, NaiveDate};
use rusqlite::{params, OptionalExtension};

#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum Frequency {
    Weekly,
    Biweekly,
    Monthly,
    Quarterly,
    Yearly,
}

impl Frequency {
    pub fn as_str(self) -> &'static str {
        match self {
            Self::Weekly => "weekly",
            Self::Biweekly => "biweekly",
            Self::Monthly => "monthly",
            Self::Quarterly => "quarterly",
            Self::Yearly => "yearly",
        }
    }
    pub fn parse(s: &str) -> Result<Self> {
        Ok(match s {
            "weekly" => Self::Weekly,
            "biweekly" => Self::Biweekly,
            "monthly" => Self::Monthly,
            "quarterly" => Self::Quarterly,
            "yearly" => Self::Yearly,
            _ => return invalid(format!("bad frequency {s}")),
        })
    }
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct ScheduleLine {
    pub account_id: i64,
    pub payee: String,
    pub chk_no: String,
    pub memo: String,
    pub splits: Vec<SplitInput>,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct ScheduleInput {
    pub name: String,
    /// bill | income | group
    pub kind: String,
    pub frequency: Frequency,
    /// Day of month for monthly/quarterly/yearly (31 = last day in short months).
    pub anchor_day: u32,
    pub next_due: NaiveDate,
    pub active: bool,
    pub lines: Vec<ScheduleLine>,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct Schedule {
    pub id: i64,
    pub input: ScheduleInput,
    /// Sum of all lines.
    pub amount_cents: i64,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct MonthSchedules {
    pub transactions: Vec<Txn>,
    pub payments_cents: i64,
    pub deposits_cents: i64,
}

/// The occurrence after `d`.
pub fn advance(d: NaiveDate, f: Frequency, anchor_day: u32) -> NaiveDate {
    let months = match f {
        Frequency::Weekly => return d + chrono::Days::new(7),
        Frequency::Biweekly => return d + chrono::Days::new(14),
        Frequency::Monthly => 1,
        Frequency::Quarterly => 3,
        Frequency::Yearly => 12,
    };
    let first = NaiveDate::from_ymd_opt(d.year(), d.month(), 1).expect("valid") + Months::new(months);
    let last = (first + Months::new(1)).pred_opt().expect("valid").day();
    first.with_day(anchor_day.clamp(1, last)).expect("valid")
}

fn validate(s: &ScheduleInput) -> Result<()> {
    if !["bill", "income", "group"].contains(&s.kind.as_str()) {
        return invalid("bad schedule kind");
    }
    if s.lines.is_empty() || s.lines.iter().any(|l| l.splits.is_empty()) {
        return invalid("a schedule needs at least one line with an amount");
    }
    if !(1..=31).contains(&s.anchor_day) {
        return invalid("anchor day must be 1-31");
    }
    Ok(())
}

/// How many entries saving `s` would enter straight away: one per line for each due date up to `today`. 0 when paused.
/// The apps ask first when it is more than 1 (Chris, 2026-12-04).
#[uniffi::export]
pub fn schedule_catch_up_count(s: ScheduleInput, today: NaiveDate) -> u64 {
    let mut n = 0;
    let mut d = s.next_due;
    while s.active && d <= today {
        n += s.lines.len() as u64;
        d = advance(d, s.frequency, s.anchor_day);
    }
    n
}

/// Resume From Today: the schedule's first due date on or after `today`, on its usual day.
#[uniffi::export]
pub fn schedule_due_from(s: ScheduleInput, today: NaiveDate) -> NaiveDate {
    let mut d = s.next_due;
    while d < today {
        d = advance(d, s.frequency, s.anchor_day);
    }
    d
}

/// The entry a line makes on `d`.
fn entry(l: &ScheduleLine, d: NaiveDate) -> TxnInput {
    TxnInput { account_id: l.account_id, date: d, chk_no: l.chk_no.clone(), payee: l.payee.clone(), memo: l.memo.clone(), cleared: Cleared::None, splits: l.splits.clone() }
}

fn write_lines(t: &mut Tx, id: i64, s: &ScheduleInput) -> Result<()> {
    for l in &s.lines {
        // A line that can't be entered would stop every schedule on every launch. A paused one enters nothing, so an old bad one can be paused.
        if s.active {
            register::validate(t.conn(), &entry(l, s.next_due))?;
        }
        let lid = t.insert(
            "schedule_lines",
            "INSERT INTO schedule_lines (schedule_id, account_id, payee, chk_no, memo) VALUES (?1, ?2, ?3, ?4, ?5)",
            params![id, l.account_id, l.payee, l.chk_no, l.memo],
        )?;
        for s in &l.splits {
            t.insert(
                "schedule_line_splits",
                "INSERT INTO schedule_line_splits (schedule_line_id, category_id, transfer_account_id, amount_cents, memo) VALUES (?1, ?2, ?3, ?4, ?5)",
                params![lid, s.category_id, s.transfer_account_id, s.amount_cents, s.memo],
            )?;
        }
    }
    Ok(())
}

fn delete_lines(t: &mut Tx, id: i64) -> Result<()> {
    let lines: Vec<i64> = {
        let mut st = t.conn().prepare("SELECT id FROM schedule_lines WHERE schedule_id = ?1")?;
        let v = st.query_map([id], |r| r.get(0))?.collect::<rusqlite::Result<_>>()?;
        v
    };
    for l in lines {
        let splits: Vec<i64> = {
            let mut st = t.conn().prepare("SELECT id FROM schedule_line_splits WHERE schedule_line_id = ?1")?;
            let v = st.query_map([l], |r| r.get(0))?.collect::<rusqlite::Result<_>>()?;
            v
        };
        for s in splits {
            t.change("schedule_line_splits", s, "DELETE FROM schedule_line_splits WHERE id = ?1", [s])?;
        }
        t.change("schedule_lines", l, "DELETE FROM schedule_lines WHERE id = ?1", [l])?;
    }
    Ok(())
}

impl Ledger {
    pub fn create_schedule(&mut self, s: &ScheduleInput) -> Result<i64> {
        validate(s)?;
        self.mutate(|t| {
            let id = t.insert(
                "schedules",
                "INSERT INTO schedules (name, kind, frequency, anchor_day, next_due, active) VALUES (?1, ?2, ?3, ?4, ?5, ?6)",
                params![s.name, s.kind, s.frequency.as_str(), s.anchor_day, s.next_due, s.active],
            )?;
            write_lines(t, id, s)?;
            Ok(id)
        })
    }

    pub fn edit_schedule(&mut self, id: i64, s: &ScheduleInput) -> Result<()> {
        validate(s)?;
        self.mutate(|t| {
            t.change(
                "schedules",
                id,
                "UPDATE schedules SET name = ?2, kind = ?3, frequency = ?4, anchor_day = ?5, next_due = ?6, active = ?7 WHERE id = ?1",
                params![id, s.name, s.kind, s.frequency.as_str(), s.anchor_day, s.next_due, s.active],
            )?;
            delete_lines(t, id)?;
            write_lines(t, id, s)
        })
    }

    /// Deletes the schedule. Entries it already made stay (they just lose their link to it).
    pub fn delete_schedule(&mut self, id: i64) -> Result<()> {
        self.mutate(|t| {
            let made: Vec<i64> = {
                let mut st = t.conn().prepare("SELECT id FROM transactions WHERE schedule_id = ?1")?;
                let v = st.query_map([id], |r| r.get(0))?.collect::<rusqlite::Result<_>>()?;
                v
            };
            for x in made {
                t.change("transactions", x, "UPDATE transactions SET schedule_id = NULL, occurrence_date = NULL WHERE id = ?1", [x])?;
            }
            delete_lines(t, id)?;
            t.change("schedules", id, "DELETE FROM schedules WHERE id = ?1", [id])
        })
    }

    pub fn schedule(&self, id: i64) -> Result<Schedule> {
        let (name, kind, freq, anchor_day, next_due, active): (String, String, String, u32, NaiveDate, bool) = self
            .conn
            .query_row("SELECT name, kind, frequency, anchor_day, next_due, active FROM schedules WHERE id = ?1", [id], |r| {
                Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?, r.get(4)?, r.get(5)?))
            })
            .optional()?
            .ok_or(Error::NotFound)?;
        let mut lines = Vec::new();
        let mut st = self.conn.prepare("SELECT id, account_id, payee, chk_no, memo FROM schedule_lines WHERE schedule_id = ?1 ORDER BY id")?;
        let raw: Vec<(i64, i64, String, String, String)> = st.query_map([id], |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?, r.get(4)?)))?.collect::<rusqlite::Result<_>>()?;
        let mut sp = self.conn.prepare("SELECT category_id, transfer_account_id, amount_cents, memo FROM schedule_line_splits WHERE schedule_line_id = ?1 ORDER BY id")?;
        for (lid, account_id, payee, chk_no, memo) in raw {
            let splits = sp
                .query_map([lid], |r| Ok(SplitInput { category_id: r.get(0)?, transfer_account_id: r.get(1)?, amount_cents: r.get(2)?, memo: r.get(3)? }))?
                .collect::<rusqlite::Result<_>>()?;
            lines.push(ScheduleLine { account_id, payee, chk_no, memo, splits });
        }
        let amount_cents = lines.iter().flat_map(|l| &l.splits).map(|s| s.amount_cents).sum();
        Ok(Schedule { id, input: ScheduleInput { name, kind, frequency: Frequency::parse(&freq)?, anchor_day, next_due, active, lines }, amount_cents })
    }

    /// The "All" tab: every schedule with its next due date and amount, soonest first.
    pub fn schedules(&self) -> Result<Vec<Schedule>> {
        let ids: Vec<i64> = {
            let mut st = self.conn.prepare("SELECT id FROM schedules ORDER BY next_due, name")?;
            let v = st.query_map([], |r| r.get(0))?.collect::<rusqlite::Result<_>>()?;
            v
        };
        ids.into_iter().map(|id| self.schedule(id)).collect()
    }

    /// Enters every due occurrence (<= today) of every active schedule, catching up missed ones.
    /// One undo op. Running it again the same day does nothing. Returns how many entries were made.
    pub fn run_due_schedules(&mut self, today: NaiveDate) -> Result<usize> {
        let due: Vec<i64> = {
            let mut st = self.conn.prepare("SELECT id FROM schedules WHERE active = 1 AND next_due <= ?1")?;
            let v = st.query_map([today], |r| r.get(0))?.collect::<rusqlite::Result<_>>()?;
            v
        };
        if due.is_empty() {
            return Ok(0);
        }
        let scheds: Vec<Schedule> = due.into_iter().map(|id| self.schedule(id)).collect::<Result<_>>()?;
        self.mutate(|t| {
            let mut made = 0;
            for s in &scheds {
                let mut d = s.input.next_due;
                while d <= today {
                    for (i, l) in s.input.lines.iter().enumerate() {
                        // The UNIQUE (schedule_id, occurrence_date) pair holds one line; later lines of a
                        // group are stored with the occurrence date plus a line suffix.
                        let occ = if i == 0 { d.to_string() } else { format!("{d}#{i}") };
                        // Checked per line: one entry of a group may have been deleted.
                        let done: bool = t.conn().query_row(
                            "SELECT EXISTS(SELECT 1 FROM transactions WHERE schedule_id = ?1 AND occurrence_date = ?2)",
                            params![s.id, occ],
                            |r| r.get(0),
                        )?;
                        if done {
                            continue;
                        }
                        let id = add_in(t, &entry(l, d))?;
                        t.change("transactions", id, "UPDATE transactions SET schedule_id = ?2, occurrence_date = ?3 WHERE id = ?1", params![id, s.id, occ])?;
                        made += 1;
                    }
                    d = advance(d, s.input.frequency, s.input.anchor_day);
                }
                t.change("schedules", s.id, "UPDATE schedules SET next_due = ?2 WHERE id = ?1", params![s.id, d])?;
            }
            Ok(made)
        })
    }

    /// The schedule that made an entry, if one did.
    pub fn schedule_of(&self, txn: i64) -> Result<Option<i64>> {
        Ok(self.conn.query_row("SELECT schedule_id FROM transactions WHERE id = ?1", [txn], |r| r.get(0)).optional()?.flatten())
    }

    /// The entries a schedule made the last time it ran, in line order (several for a Group). Empty if it made none yet, or
    /// they were deleted.
    pub fn schedule_last_entries(&self, id: i64) -> Result<Vec<Txn>> {
        let ids: Vec<i64> = {
            // Later lines of a group carry a "#n" suffix after the date.
            let mut st = self.conn.prepare(
                "SELECT id FROM transactions WHERE schedule_id = ?1 AND substr(occurrence_date, 1, 10) =
                 (SELECT MAX(substr(occurrence_date, 1, 10)) FROM transactions WHERE schedule_id = ?1) ORDER BY id",
            )?;
            let v = st.query_map([id], |r| r.get(0))?.collect::<rusqlite::Result<_>>()?;
            v
        };
        ids.into_iter().map(|id| load_txn(&self.conn, id)).collect()
    }

    /// The "This Month" tab: entries schedules made in that month, with Payments and Deposits totals.
    pub fn schedules_this_month(&self, year: i32, month: u32) -> Result<MonthSchedules> {
        let first = NaiveDate::from_ymd_opt(year, month, 1).ok_or_else(|| Error::Invalid("bad month".into()))?;
        let next = first + Months::new(1);
        let ids: Vec<i64> = {
            let mut st = self.conn.prepare("SELECT id FROM transactions WHERE schedule_id IS NOT NULL AND date >= ?1 AND date < ?2 ORDER BY date, id")?;
            let v = st.query_map(params![first, next], |r| r.get(0))?.collect::<rusqlite::Result<_>>()?;
            v
        };
        let transactions: Vec<Txn> = ids.into_iter().map(|id| load_txn(&self.conn, id)).collect::<Result<_>>()?;
        let payments_cents = transactions.iter().map(|t| t.amount_cents).filter(|a| *a < 0).sum();
        let deposits_cents = transactions.iter().map(|t| t.amount_cents).filter(|a| *a > 0).sum();
        Ok(MonthSchedules { transactions, payments_cents, deposits_cents })
    }
}
