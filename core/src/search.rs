//! Search across accounts (payee, memo, amount, Chk #) and CSV export.

use crate::categories::full_names;
use crate::ledger::{invalid, Ledger, Result};
use crate::money::Money;
use crate::register::{load_txn, Txn, REGISTER_ORDER};
use chrono::NaiveDate;
use rusqlite::params;
use std::collections::HashMap;
use std::fmt::Write as _;
use std::path::Path;

const MAX_HITS: usize = 1000;

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct SearchHit {
    pub txn: Txn,
    pub account_name: String,
    /// 0-based row in that account's register, for "jump to".
    pub register_position: i64,
}

impl Ledger {
    /// Finds entries whose payee or memo (or a split memo) contains `query`, whose Chk # equals it, or whose
    /// amount (total or a split line, either sign) equals it when it reads as money. `account` limits it to
    /// one register. At most 1000 hits, newest first.
    pub fn search(&self, query: &str, account: Option<i64>) -> Result<Vec<SearchHit>> {
        let q = query.trim();
        if q.is_empty() {
            return Ok(vec![]);
        }
        let amount = Money::parse(q).map(|m| m.0.abs());
        let mut st = self.conn.prepare(
            "SELECT DISTINCT t.id FROM transactions t JOIN splits s ON s.transaction_id = t.id
             WHERE (?2 IS NULL OR t.account_id = ?2)
               AND (instr(lower(t.payee), lower(?1)) > 0 OR instr(lower(t.memo), lower(?1)) > 0
                    OR instr(lower(s.memo), lower(?1)) > 0 OR lower(t.chk_no) = lower(?1)
                    OR (?3 IS NOT NULL AND (abs(s.amount_cents) = ?3
                        OR abs((SELECT sum(amount_cents) FROM splits WHERE transaction_id = t.id)) = ?3)))
             ORDER BY t.date DESC, t.id DESC LIMIT ?4",
        )?;
        let ids: Vec<i64> = st.query_map(params![q, account, amount, MAX_HITS as i64], |r| r.get(0))?.collect::<rusqlite::Result<_>>()?;
        let names: HashMap<i64, String> = self.accounts()?.into_iter().map(|a| (a.id, a.name)).collect();
        let mut positions: HashMap<i64, HashMap<i64, i64>> = HashMap::new();
        ids.into_iter()
            .map(|id| {
                let txn = load_txn(&self.conn, id)?;
                if let std::collections::hash_map::Entry::Vacant(e) = positions.entry(txn.account_id) {
                    let mut st = self.conn.prepare(&format!("SELECT t.id FROM transactions t WHERE t.account_id = ?1 ORDER BY {REGISTER_ORDER}"))?;
                    let order: HashMap<i64, i64> = st
                        .query_map([txn.account_id], |r| r.get::<_, i64>(0))?
                        .enumerate()
                        .map(|(i, r)| r.map(|id| (id, i as i64)))
                        .collect::<rusqlite::Result<_>>()?;
                    e.insert(order);
                }
                Ok(SearchHit {
                    register_position: positions[&txn.account_id][&txn.id],
                    account_name: names.get(&txn.account_id).cloned().unwrap_or_default(),
                    txn,
                })
            })
            .collect()
    }

    /// File → Export → CSV: one row per split line in [from, to]. Returns the number of data rows.
    pub fn export_csv(&self, path: &Path, account: Option<i64>, from: NaiveDate, to: NaiveDate) -> Result<usize> {
        if from > to {
            return invalid("The From date is after the To date.");
        }
        let cats = full_names(&self.conn)?;
        let names: HashMap<i64, String> = self.accounts()?.into_iter().map(|a| (a.id, a.name)).collect();
        let mut st = self.conn.prepare(&format!(
            "SELECT t.date, t.account_id, t.chk_no, t.payee, s.category_id, s.transfer_account_id, coalesce(nullif(s.memo, ''), t.memo), s.amount_cents, t.cleared
             FROM transactions t JOIN splits s ON s.transaction_id = t.id
             WHERE (?1 IS NULL OR t.account_id = ?1) AND t.date >= ?2 AND t.date <= ?3
             ORDER BY t.account_id, {REGISTER_ORDER}, s.id"
        ))?;
        // Starts with a UTF-8 marker, or Excel shows "Café" as garbage.
        let mut out = String::from("\u{feff}Date,Account,Chk #,Payee,Category,Memo,Amount,Clr\r\n");
        let mut n = 0;
        let mut rows = st.query(params![account, from, to])?;
        while let Some(r) = rows.next()? {
            let date: NaiveDate = r.get(0)?;
            let category = match (r.get::<_, Option<i64>>(4)?, r.get::<_, Option<i64>>(5)?) {
                (_, Some(a)) => format!("[{}]", names.get(&a).cloned().unwrap_or_default()),
                (Some(c), _) => cats.get(&c).cloned().unwrap_or_default(),
                _ => String::new(),
            };
            let cents: i64 = r.get(7)?;
            let clr = match r.get::<_, String>(8)?.as_str() {
                "cleared" => "c",
                "reconciled" => "R",
                _ => "",
            };
            let fields = [
                date.format("%-m/%-d/%Y").to_string(),
                names.get(&r.get(1)?).cloned().unwrap_or_default(),
                r.get(2)?,
                r.get(3)?,
                category,
                r.get(6)?,
                format!("{}{}.{:02}", if cents < 0 { "-" } else { "" }, cents.unsigned_abs() / 100, cents.unsigned_abs() % 100),
                clr.to_string(),
            ];
            let line: Vec<String> = fields.iter().map(|f| csv_field(f)).collect();
            let _ = write!(out, "{}\r\n", line.join(","));
            n += 1;
        }
        std::fs::write(path, out)?;
        Ok(n)
    }
}

/// RFC 4180: quote when needed, double inner quotes. A leading = + - @ is prefixed with ' so
/// Excel doesn't run it as a formula. A leading - is escaped too, except in the Amount column.
fn csv_field(s: &str) -> String {
    let s = if s.starts_with(['=', '+', '@', '-']) && Money::parse(s).is_none() { format!("'{s}") } else { s.to_string() };
    if s.contains([',', '"', '\n', '\r']) {
        format!("\"{}\"", s.replace('"', "\"\""))
    } else {
        s
    }
}
