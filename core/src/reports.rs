//! Year-end itemized category report (docs/REPORTS.md): one category, its subcategories with totals, and every
//! line in the date range. Void entries are left out; an empty `accounts` means every account, closed ones included.

use crate::ledger::{Ledger, Result};
use chrono::NaiveDate;
use rusqlite::params;
use std::collections::{BTreeMap, HashMap};

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct ReportLine {
    pub txn_id: i64,
    pub date: NaiveDate,
    pub payee: String,
    /// The split's memo, or the entry's when the split has none.
    pub memo: String,
    pub amount_cents: i64,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct ReportGroup {
    /// The subcategory's name below the report's category ("Electric", "Car:Fuel"); the category's own name for
    /// lines filed on the category itself.
    pub name: String,
    pub total_cents: i64,
    pub lines: Vec<ReportLine>,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct CategoryReport {
    pub name: String,
    pub total_cents: i64,
    /// Lines on the category itself first, then subcategories by name. Groups with no lines are left out.
    pub groups: Vec<ReportGroup>,
}

impl Ledger {
    pub fn category_report(&self, category_id: i64, from: NaiveDate, to: NaiveDate, accounts: &[i64]) -> Result<CategoryReport> {
        let parent = crate::categories::parents(&self.conn)?;
        let name = parent.get(&category_id).map(|p| p.1.clone()).ok_or(crate::Error::NotFound)?;
        // Path below `category_id`, or None when the category isn't under it.
        let below = |mut id: i64| -> Option<Vec<&str>> {
            let mut parts = vec![];
            for _ in 0..4 {
                if id == category_id {
                    parts.reverse();
                    return Some(parts);
                }
                let (p, n) = parent.get(&id)?;
                parts.push(n.as_str());
                id = (*p)?;
            }
            None
        };
        let sql = format!(
            "SELECT t.id, t.date, t.payee, CASE WHEN s.memo <> '' THEN s.memo ELSE t.memo END, s.amount_cents, s.category_id
             FROM splits s JOIN transactions t ON t.id = s.transaction_id
             WHERE s.category_id IS NOT NULL AND t.void = 0 AND t.date BETWEEN ?1 AND ?2 {}
             ORDER BY t.date, t.id, s.id",
            crate::dashboard::in_accounts(accounts)
        );
        // "" sorts first, so lines on the category itself lead.
        let mut groups: BTreeMap<String, ReportGroup> = BTreeMap::new();
        let mut cache: HashMap<i64, Option<String>> = HashMap::new();
        let mut st = self.conn.prepare(&sql)?;
        let rows = st.query_map(params![from, to], |r| {
            Ok((ReportLine { txn_id: r.get(0)?, date: r.get(1)?, payee: r.get(2)?, memo: r.get(3)?, amount_cents: r.get(4)? }, r.get::<_, i64>(5)?))
        })?;
        for row in rows {
            let (line, cat) = row?;
            let Some(key) = cache.entry(cat).or_insert_with(|| below(cat).map(|p| p.join(":"))).clone() else { continue };
            let g = groups.entry(key.clone()).or_insert_with(|| ReportGroup {
                name: if key.is_empty() { name.clone() } else { key },
                total_cents: 0,
                lines: vec![],
            });
            g.total_cents += line.amount_cents;
            g.lines.push(line);
        }
        let groups: Vec<ReportGroup> = groups.into_values().collect();
        Ok(CategoryReport { name, total_cents: groups.iter().map(|g| g.total_cents).sum(), groups })
    }
}
