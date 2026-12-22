//! Memorized payees: the autofill list only. Transactions keep their own payee text.

use crate::ledger::{ids, invalid, Error, Ledger, Result, Tx};
use crate::register::load_txn;
use chrono::{Months, NaiveDate};
use rusqlite::{params, OptionalExtension};

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct Payee {
    pub id: i64,
    pub name: String,
    pub amount_cents: Option<i64>,
    pub category_id: Option<i64>,
    /// The account of a transfer ([Savings]); set instead of category_id.
    pub transfer_account_id: Option<i64>,
    pub is_split: bool,
    pub last_used_on: Option<NaiveDate>,
}

const COLS: &str = "id, name, memo_amount_cents, memo_category_id, memo_is_split, last_used_on, memo_transfer_account_id";

fn row(r: &rusqlite::Row) -> rusqlite::Result<Payee> {
    Ok(Payee { id: r.get(0)?, name: r.get(1)?, amount_cents: r.get(2)?, category_id: r.get(3)?, transfer_account_id: r.get(6)?, is_split: r.get(4)?, last_used_on: r.get(5)? })
}

/// Save hook: memorizes the transaction's payee and its latest amount and category (total only if split).
pub(crate) fn memorize(t: &mut Tx, txn_id: i64) -> Result<()> {
    let x = load_txn(t.conn(), txn_id)?;
    let name = x.payee.trim();
    if name.is_empty() || x.is_void {
        return Ok(());
    }
    let split = x.splits.len() > 1;
    let (cat, xfer) = if split { (None, None) } else { (x.splits[0].category_id, x.splits[0].transfer_account_id) };
    let existing: Option<(i64, Option<NaiveDate>)> =
        t.conn().query_row("SELECT id, last_used_on FROM payees WHERE name = ?1", [name], |r| Ok((r.get(0)?, r.get(1)?))).optional()?;
    match existing {
        // An older entry edited later doesn't overwrite newer defaults.
        Some((_, Some(last))) if last > x.date => Ok(()),
        Some((id, _)) => t.change(
            "payees",
            id,
            "UPDATE payees SET memo_amount_cents = ?2, memo_category_id = ?3, memo_is_split = ?4, last_used_on = ?5, memo_transfer_account_id = ?6 WHERE id = ?1",
            params![id, x.amount_cents, cat, split, x.date, xfer],
        ),
        None => t
            .insert(
                "payees",
                "INSERT INTO payees (name, memo_amount_cents, memo_category_id, memo_is_split, last_used_on, memo_transfer_account_id) VALUES (?1, ?2, ?3, ?4, ?5, ?6)",
                params![name, x.amount_cents, cat, split, x.date, xfer],
            )
            .map(|_| ()),
    }
}

impl Ledger {
    /// Register autofill: the memorized payee for a name, matched exactly, else ignoring capitals (accents too:
    /// "CAFÉ" finds "Café") (N5).
    pub fn payee_defaults(&self, name: &str) -> Result<Option<Payee>> {
        let name = name.trim();
        if let Some(p) = self.conn.query_row(&format!("SELECT {COLS} FROM payees WHERE name = ?1"), [name], row).optional()? {
            return Ok(Some(p));
        }
        let folded = name.to_lowercase();
        Ok(self.payees("")?.into_iter().find(|p| p.name.to_lowercase() == folded))
    }

    /// The memorized list, optionally filtered by a search string (case-insensitive, contains).
    pub fn payees(&self, search: &str) -> Result<Vec<Payee>> {
        let mut st = self.conn.prepare(&format!("SELECT {COLS} FROM payees WHERE instr(lower(name), lower(?1)) > 0 ORDER BY name COLLATE NOCASE"))?;
        let v = st.query_map([search.trim()], row)?.collect::<rusqlite::Result<_>>()?;
        Ok(v)
    }

    /// Edit the remembered amount and category (a category or a transfer account, not both). A payee whose last entry was split
    /// stays marked as split unless it gets one of those.
    pub fn edit_payee(&mut self, id: i64, amount_cents: Option<i64>, category_id: Option<i64>, transfer_account_id: Option<i64>) -> Result<()> {
        if category_id.is_some() && transfer_account_id.is_some() {
            return invalid("a payee remembers a category or a transfer account, not both");
        }
        self.mutate("Edit Payee", |t| {
            t.change(
                "payees",
                id,
                "UPDATE payees SET memo_amount_cents = ?2, memo_category_id = ?3, memo_is_split = (memo_is_split AND ?3 IS NULL AND ?4 IS NULL), memo_transfer_account_id = ?4 WHERE id = ?1",
                params![id, amount_cents, category_id, transfer_account_id],
            )
        })
    }

    /// Removes the memorized entry only. Transactions keep their payee text.
    pub fn delete_payee(&mut self, id: i64) -> Result<()> {
        self.mutate("Delete Payee", |t| {
            crate::statement::relink(t, id, None)?;
            t.change("payees", id, "DELETE FROM payees WHERE id = ?1", [id])
        })
    }

    /// Merge/Rename: rewrites the payee text on every matching transaction and schedule line to `new_name`,
    /// then drops `id` from the list. If `new_name` isn't memorized yet, `id` is simply renamed.
    pub fn merge_payee(&mut self, id: i64, new_name: &str) -> Result<()> {
        let new_name = new_name.trim().to_string();
        if new_name.is_empty() {
            return invalid("name is empty");
        }
        self.mutate("Merge Payees", |t| {
            let old: String = t.conn().query_row("SELECT name FROM payees WHERE id = ?1", [id], |r| r.get(0)).optional()?.ok_or(Error::NotFound)?;
            if old == new_name {
                return Ok(());
            }
            for (tbl, sql) in [("transactions", "SELECT id FROM transactions WHERE payee = ?1"), ("schedule_lines", "SELECT id FROM schedule_lines WHERE payee = ?1")] {
                let ids = ids(t.conn(), sql, [&old])?;
                for rid in ids {
                    t.change(tbl, rid, &format!("UPDATE {tbl} SET payee = ?2 WHERE id = ?1"), params![rid, new_name])?;
                }
            }
            let target: Option<i64> = t.conn().query_row("SELECT id FROM payees WHERE name = ?1", [&new_name], |r| r.get(0)).optional()?;
            match target {
                Some(keep) => {
                    // The kept payee takes the merged one's defaults when those are newer.
                    t.change(
                        "payees",
                        keep,
                        "UPDATE payees SET (memo_amount_cents, memo_category_id, memo_is_split, last_used_on, memo_transfer_account_id) =
                             (SELECT memo_amount_cents, memo_category_id, memo_is_split, last_used_on, memo_transfer_account_id FROM payees WHERE id = ?2)
                         WHERE id = ?1 AND ifnull(last_used_on, '') < (SELECT ifnull(last_used_on, '') FROM payees WHERE id = ?2)",
                        params![keep, id],
                    )?;
                    crate::statement::relink(t, id, Some(keep))?;
                    t.change("payees", id, "DELETE FROM payees WHERE id = ?1", [id])
                }
                None => t.change("payees", id, "UPDATE payees SET name = ?2 WHERE id = ?1", params![id, new_name]),
            }
        })
    }

    /// Delete Unused Payees: removes memorized payees not used in the last `months` months and with no entries in that time.
    /// Runs once, when the user asks; nothing deletes payees in the background. Entries keep their payee. One undo step.
    /// Returns how many.
    pub fn delete_unused_payees(&mut self, months: u32, today: NaiveDate) -> Result<usize> {
        let cutoff = today.checked_sub_months(Months::new(months)).ok_or_else(|| Error::Invalid("bad date".into()))?;
        self.mutate("Delete Unused Payees", |t| {
            let ids = ids(
                t.conn(),
                // NOT IN reads the recent entries once; a per-payee NOT EXISTS read them once per old payee.
                "SELECT p.id FROM payees p WHERE ifnull(p.last_used_on, '') < ?1
                     AND p.name NOT IN (SELECT x.payee FROM transactions x WHERE x.date >= ?1)",
                [cutoff],
            )?;
            for id in &ids {
                crate::statement::relink(t, *id, None)?;
                t.change("payees", *id, "DELETE FROM payees WHERE id = ?1", [id])?;
            }
            Ok(ids.len())
        })
    }
}

/// What leaving Payee fills in from a memorized payee (both apps, N5).
#[derive(Debug, Clone, PartialEq, Eq, Default, uniffi::Record)]
pub struct PayeeFill {
    pub amount_cents: Option<i64>,
    pub category_id: Option<i64>,
    /// A transfer payee's account ([Savings]); never the register's own account.
    pub transfer_account_id: Option<i64>,
}

/// Fills only an entry with no amount yet (a split entry counts as having one), so an old entry is never overwritten,
/// and never replaces a category already typed. A split payee fills its total but no category.
#[uniffi::export]
pub fn payee_fill(payee: Payee, account_id: i64, has_amount: bool, has_category: bool) -> PayeeFill {
    if has_amount {
        return PayeeFill::default();
    }
    let keep = has_category || payee.is_split;
    PayeeFill {
        amount_cents: payee.amount_cents.filter(|a| *a != 0),
        category_id: payee.category_id.filter(|_| !keep),
        transfer_account_id: payee.transfer_account_id.filter(|a| !keep && *a != account_id),
    }
}
