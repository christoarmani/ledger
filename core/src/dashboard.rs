//! The figures behind the dashboard cards. Every call takes a date range (inclusive) and the accounts the card
//! follows; an empty list means every account. Spending is expense categories only, as a positive amount;
//! transfers and uncategorized lines never count as spending or income. Void entries are left out.

use crate::ledger::{Ledger, Result};
use crate::register::load_txn;
use crate::AccountKind;
use chrono::{Datelike, NaiveDate};
use rusqlite::params;
use std::collections::HashMap;

const MAX_ROWS: i64 = 200;

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct CategorySpend {
    /// Top-level category name; subcategories are added into their top level.
    pub name: String,
    /// Transactions with at least one line in it.
    pub count: i64,
    pub cents: i64,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct MonthFlow {
    /// The first day of the bar: its month, or for `income_expense_by_week` its week.
    pub month: NaiveDate,
    pub income_cents: i64,
    pub expense_cents: i64,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct BalancePoint {
    pub date: NaiveDate,
    /// Checking, savings and cash balances added up, and cards with a balance in your favor (Chris, 2026-12-24).
    pub assets_cents: i64,
    /// The other credit card balances added up (negative: owed).
    pub liabilities_cents: i64,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct PayeeSpend {
    pub payee: String,
    pub cents: i64,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct DashTxn {
    pub id: i64,
    pub account_id: i64,
    pub account_name: String,
    pub date: NaiveDate,
    pub payee: String,
    pub amount_cents: i64,
    /// As the register names it ("Auto:Fuel", "[Savings]", "--Split--", "").
    pub category: String,
}

/// `AND t.account_id IN (…)`, or nothing for every account. Ids are integers, so formatting them is safe.
pub(crate) fn in_accounts(ids: &[i64]) -> String {
    if ids.is_empty() {
        return String::new();
    }
    format!("AND t.account_id IN ({})", ids.iter().map(i64::to_string).collect::<Vec<_>>().join(","))
}

impl Ledger {
    /// Spending per top-level expense category, largest first.
    pub fn spending_by_category(&self, from: NaiveDate, to: NaiveDate, accounts: &[i64]) -> Result<Vec<CategorySpend>> {
        let parent = crate::categories::parents(&self.conn)?;
        let top = |mut id: i64| {
            for _ in 0..4 {
                match parent.get(&id) {
                    Some((Some(p), _)) => id = *p,
                    _ => break,
                }
            }
            id
        };
        let sql = format!(
            "SELECT t.id, s.category_id, s.amount_cents FROM splits s JOIN transactions t ON t.id = s.transaction_id
             JOIN categories c ON c.id = s.category_id
             WHERE c.kind = 'expense' AND t.void = 0 AND t.date BETWEEN ?1 AND ?2 {}",
            in_accounts(accounts)
        );
        let mut by_top: HashMap<i64, (std::collections::HashSet<i64>, i64)> = HashMap::new();
        let mut st = self.conn.prepare(&sql)?;
        for r in st.query_map(params![from, to], |r| Ok((r.get::<_, i64>(0)?, r.get::<_, i64>(1)?, r.get::<_, i64>(2)?)))? {
            let (txn, cat, cents) = r?;
            let e = by_top.entry(top(cat)).or_default();
            e.0.insert(txn);
            e.1 -= cents;
        }
        let mut out: Vec<CategorySpend> = by_top
            .into_iter()
            .filter(|(_, (_, cents))| *cents > 0)
            .map(|(id, (txns, cents))| CategorySpend { name: parent[&id].1.clone(), count: txns.len() as i64, cents })
            .collect();
        out.sort_by(|a, b| b.cents.cmp(&a.cents).then(a.name.cmp(&b.name)));
        Ok(out)
    }

    /// Income and spending per 7 days counted back from `to`, oldest first; the first week starts no earlier than `from`,
    /// so it can be shorter. Weeks with nothing included.
    pub fn income_expense_by_week(&self, from: NaiveDate, to: NaiveDate, accounts: &[i64]) -> Result<Vec<MonthFlow>> {
        let sql = format!(
            "SELECT t.date, c.kind, sum(s.amount_cents) FROM splits s JOIN transactions t ON t.id = s.transaction_id
             JOIN categories c ON c.id = s.category_id
             WHERE t.void = 0 AND t.date BETWEEN ?1 AND ?2 {} GROUP BY 1, 2",
            in_accounts(accounts)
        );
        let weeks = ((to - from).num_days().max(0) / 7 + 1) as usize;
        let mut out: Vec<MonthFlow> = (0..weeks)
            .rev()
            .map(|w| MonthFlow { month: (to - chrono::Days::new(7 * w as u64 + 6)).max(from), income_cents: 0, expense_cents: 0 })
            .collect();
        let mut st = self.conn.prepare(&sql)?;
        for r in st.query_map(params![from, to], |r| Ok((r.get::<_, NaiveDate>(0)?, r.get::<_, String>(1)?, r.get::<_, i64>(2)?)))? {
            let (date, kind, cents) = r?;
            let i = weeks - 1 - ((to - date).num_days() / 7) as usize;
            match kind.as_str() {
                "income" => out[i].income_cents += cents,
                "expense" => out[i].expense_cents -= cents,
                _ => {}
            }
        }
        Ok(out)
    }

    /// Income and spending per calendar month from `from`'s month to `to`'s, months with nothing included.
    pub fn income_expense_by_month(&self, from: NaiveDate, to: NaiveDate, accounts: &[i64]) -> Result<Vec<MonthFlow>> {
        let sql = format!(
            "SELECT substr(t.date, 1, 7), c.kind, sum(s.amount_cents) FROM splits s JOIN transactions t ON t.id = s.transaction_id
             JOIN categories c ON c.id = s.category_id
             WHERE t.void = 0 AND t.date BETWEEN ?1 AND ?2 {} GROUP BY 1, 2",
            in_accounts(accounts)
        );
        let mut sums: HashMap<(String, String), i64> = HashMap::new();
        let mut st = self.conn.prepare(&sql)?;
        for r in st.query_map(params![from, to], |r| Ok((r.get::<_, String>(0)?, r.get::<_, String>(1)?, r.get::<_, i64>(2)?)))? {
            let (m, k, c) = r?;
            sums.insert((m, k), c);
        }
        let mut out = vec![];
        let mut m = from.with_day(1).unwrap_or(from);
        while m <= to {
            let key = m.format("%Y-%m").to_string();
            out.push(MonthFlow {
                month: m,
                income_cents: sums.get(&(key.clone(), "income".into())).copied().unwrap_or(0),
                expense_cents: -sums.get(&(key, "expense".into())).copied().unwrap_or(0),
            });
            m = m.checked_add_months(chrono::Months::new(1)).unwrap_or(NaiveDate::MAX);
        }
        Ok(out)
    }

    /// Balances at the end of each of `dates`, in the order given. One pass over the history, not one sum per date.
    pub fn balance_history(&self, dates: &[NaiveDate], accounts: &[i64]) -> Result<Vec<BalancePoint>> {
        let Some(last) = dates.iter().max() else { return Ok(vec![]) };
        let kinds: HashMap<i64, AccountKind> = self.accounts()?.into_iter().map(|a| (a.id, a.kind)).collect();
        let sql = format!(
            "SELECT t.account_id, t.date, sum(s.amount_cents) FROM splits s JOIN transactions t ON t.id = s.transaction_id
             WHERE t.date <= ?1 {} GROUP BY 1, 2 ORDER BY 2",
            in_accounts(accounts)
        );
        let mut st = self.conn.prepare(&sql)?;
        // Running (assets, liabilities) at the end of each day that has entries, oldest first.
        let mut days: Vec<(NaiveDate, i64, i64)> = Vec::new();
        let mut cards: HashMap<i64, i64> = HashMap::new();
        for r in st.query_map([last], |r| Ok((r.get::<_, i64>(0)?, r.get::<_, NaiveDate>(1)?, r.get::<_, i64>(2)?)))? {
            let (a, day, c) = r?;
            let (mut assets, mut liabilities) = days.last().map_or((0, 0), |x| (x.1, x.2));
            if kinds.get(&a) == Some(&AccountKind::Credit) {
                // Each card counts by its own sign that day, so one can move from owed to in your favor and back.
                let card = cards.entry(a).or_default();
                let old = *card;
                *card += c;
                assets += (*card).max(0) - old.max(0);
                liabilities += (*card).min(0) - old.min(0);
            } else {
                assets += c
            }
            match days.last_mut() {
                Some(x) if x.0 == day => *x = (day, assets, liabilities),
                _ => days.push((day, assets, liabilities)),
            }
        }
        Ok(dates
            .iter()
            .map(|d| {
                let (assets_cents, liabilities_cents) = match days.partition_point(|x| x.0 <= *d) {
                    0 => (0, 0),
                    i => (days[i - 1].1, days[i - 1].2),
                };
                BalancePoint { date: *d, assets_cents, liabilities_cents }
            })
            .collect())
    }

    /// The payees with the most spending, largest first.
    pub fn top_payees(&self, from: NaiveDate, to: NaiveDate, accounts: &[i64], limit: u32) -> Result<Vec<PayeeSpend>> {
        let sql = format!(
            "SELECT t.payee, -sum(s.amount_cents) AS cents FROM splits s JOIN transactions t ON t.id = s.transaction_id
             JOIN categories c ON c.id = s.category_id
             WHERE c.kind = 'expense' AND t.void = 0 AND t.payee <> '' AND t.date BETWEEN ?1 AND ?2 {}
             GROUP BY t.payee HAVING cents > 0 ORDER BY cents DESC, t.payee LIMIT ?3",
            in_accounts(accounts)
        );
        let mut st = self.conn.prepare(&sql)?;
        let rows = st.query_map(params![from, to, limit], |r| Ok(PayeeSpend { payee: r.get(0)?, cents: r.get(1)? }))?;
        Ok(rows.collect::<rusqlite::Result<_>>()?)
    }

    /// Everything spent, added up per payee as `top_payees` does (a payee whose refunds are bigger adds nothing), spending
    /// with no payee included: the total those payees are part of, never less than they add up to.
    pub fn payees_total(&self, from: NaiveDate, to: NaiveDate, accounts: &[i64]) -> Result<i64> {
        let sql = format!(
            "SELECT ifnull(sum(cents), 0) FROM (SELECT -sum(s.amount_cents) AS cents FROM splits s JOIN transactions t ON t.id = s.transaction_id
             JOIN categories c ON c.id = s.category_id
             WHERE c.kind = 'expense' AND t.void = 0 AND t.date BETWEEN ?1 AND ?2 {}
             GROUP BY t.payee HAVING cents > 0)",
            in_accounts(accounts)
        );
        Ok(self.conn.query_row(&sql, params![from, to], |r| r.get(0))?)
    }

    /// Entries in the range, newest first, at most 200. `uncategorized_only`: entries with a line that has neither
    /// a category nor a transfer account.
    pub fn dashboard_transactions(&self, from: NaiveDate, to: NaiveDate, accounts: &[i64], uncategorized_only: bool) -> Result<Vec<DashTxn>> {
        let uncat = if uncategorized_only {
            "AND EXISTS (SELECT 1 FROM splits s WHERE s.transaction_id = t.id AND s.category_id IS NULL AND s.transfer_account_id IS NULL)"
        } else {
            ""
        };
        let sql = format!(
            "SELECT t.id FROM transactions t WHERE t.void = 0 AND t.date BETWEEN ?1 AND ?2 {} {uncat}
             ORDER BY t.date DESC, t.id DESC LIMIT ?3",
            in_accounts(accounts)
        );
        let ids = crate::ledger::ids(&self.conn, &sql, params![from, to, MAX_ROWS])?;
        let names: HashMap<i64, String> = self.accounts()?.into_iter().map(|a| (a.id, a.name)).collect();
        let label = self.category_labels()?;
        ids.into_iter()
            .map(|id| {
                let t = load_txn(&self.conn, id)?;
                Ok(DashTxn {
                    id: t.id,
                    account_id: t.account_id,
                    account_name: names.get(&t.account_id).cloned().unwrap_or_default(),
                    date: t.date,
                    category: label(&t.splits),
                    payee: t.payee,
                    amount_cents: t.amount_cents,
                })
            })
            .collect()
    }
}
