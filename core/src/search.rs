//! Search across accounts (payee, memo, Chk #, category, amount) and CSV export.

use crate::categories::full_names;
use crate::ledger::{invalid, Ledger, Result};
use crate::money::Money;
use crate::register::{load_txn, Txn, REGISTER_ORDER};
use crate::text::format_money;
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
    /// Finds what the register filter finds (N7): entries whose payee, memo (or a split memo), Chk #, category
    /// ("Auto:Fuel", "[Savings]") or amount as shown ("1,234.56", either sign) contains `query`, ignoring capitals,
    /// accented ones too ("CAFÉ" finds "Café"); also an amount that reads as the same money ("12.5" finds 12.50).
    /// `account` limits it to one register. At most 1000 hits, newest first.
    pub fn search(&self, query: &str, account: Option<i64>) -> Result<Vec<SearchHit>> {
        let q = query.trim().to_lowercase();
        if q.is_empty() {
            return Ok(vec![]);
        }
        let amount = Money::parse(&q).map(|m| m.0.abs());
        let cats = full_names(&self.conn)?;
        let accounts: HashMap<i64, String> = self.accounts()?.into_iter().map(|a| (a.id, a.name)).collect();
        let has = |s: &str| s.to_lowercase().contains(&q);
        let money = |cents: i64| amount == Some(cents.abs()) || format_money(cents.abs()).contains(&q);
        let mut st = self.conn.prepare(
            "SELECT t.id, t.payee, t.memo, t.chk_no, s.memo, s.category_id, s.transfer_account_id, s.amount_cents,
                    (SELECT sum(amount_cents) FROM splits WHERE transaction_id = t.id)
             FROM transactions t JOIN splits s ON s.transaction_id = t.id
             WHERE (?1 IS NULL OR t.account_id = ?1)
             ORDER BY t.date DESC, t.id DESC",
        )?;
        let mut rows = st.query([account])?;
        let mut ids: Vec<i64> = Vec::new();
        while let Some(r) = rows.next()? {
            let id: i64 = r.get(0)?;
            if ids.last() == Some(&id) {
                continue;
            }
            let category = match (r.get::<_, Option<i64>>(5)?, r.get::<_, Option<i64>>(6)?) {
                (_, Some(a)) => accounts.get(&a).map(|n| format!("[{n}]")),
                (Some(c), _) => cats.get(&c).cloned(),
                _ => None,
            };
            let hit = has(&r.get::<_, String>(1)?)
                || has(&r.get::<_, String>(2)?)
                || has(&r.get::<_, String>(3)?)
                || has(&r.get::<_, String>(4)?)
                || category.is_some_and(|c| has(&c))
                || money(r.get(7)?)
                || money(r.get(8)?);
            if hit {
                ids.push(id);
                if ids.len() == MAX_HITS {
                    break;
                }
            }
        }
        drop(rows);
        let names = accounts;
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
        if self.is_open_file(path) {
            return invalid("That’s the file you have open. The export needs its own name.");
        }
        let cats = full_names(&self.conn)?;
        let names: HashMap<i64, String> = self.accounts()?.into_iter().map(|a| (a.id, a.name)).collect();
        let mut st = self.conn.prepare(&format!(
            "SELECT t.date, t.account_id, t.chk_no, t.payee, s.category_id, s.transfer_account_id, coalesce(nullif(s.memo, ''), t.memo), s.amount_cents, t.cleared
             FROM transactions t JOIN splits s ON s.transaction_id = t.id
             WHERE (?1 IS NULL OR t.account_id = ?1) AND t.date >= ?2 AND t.date <= ?3
             ORDER BY t.account_id, {REGISTER_ORDER}, s.id"
        ))?;
        let mut out = vec![["Date", "Account", "Chk #", "Payee", "Category", "Memo", "Amount", "Clr"].map(String::from).to_vec()];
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
            out.push(vec![
                date.format("%-m/%-d/%Y").to_string(),
                names.get(&r.get(1)?).cloned().unwrap_or_default(),
                r.get(2)?,
                r.get(3)?,
                category,
                r.get(6)?,
                format!("{}{}.{:02}", if cents < 0 { "-" } else { "" }, cents.unsigned_abs() / 100, cents.unsigned_abs() % 100),
                clr.to_string(),
            ]);
        }
        write_csv(path, &out)?;
        Ok(out.len() - 1)
    }
}

/// Writes rows as CSV for Excel and Numbers: a UTF-8 marker first (or Excel shows "Café" as garbage), CRLF lines.
/// File > Export and a Dashboard card's Export as CSV.
pub fn write_csv(path: &Path, rows: &[Vec<String>]) -> Result<()> {
    let mut out = String::from("\u{feff}");
    for r in rows {
        let line: Vec<String> = r.iter().map(|f| csv_field(f)).collect();
        let _ = write!(out, "{}\r\n", line.join(","));
    }
    std::fs::write(path, out)?;
    Ok(())
}

/// RFC 4180: quote when needed, double inner quotes. A leading = + - @ tab or return is prefixed with ' so
/// Excel doesn't run it as a formula. A leading - is left alone on an amount.
fn csv_field(s: &str) -> String {
    let s = if s.starts_with(['=', '+', '@', '-', '\t', '\r']) && Money::parse(s).is_none() { format!("'{s}") } else { s.to_string() };
    if s.contains([',', '"', '\n', '\r']) {
        format!("\"{}\"", s.replace('"', "\"\""))
    } else {
        s
    }
}
