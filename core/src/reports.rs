//! The Reports window's figures (docs/REPORTS.md). `category_report` is the year-end itemized one: one category, its
//! subcategories with totals, and every line in the date range. The others are Transactions, Summary, Comparison and Net
//! Worth: grouping, totals, columns and differences are worked out here, so the apps only draw rows.
//! Void entries are left out; an empty `accounts` means every account, closed ones included.

use crate::ledger::{Ledger, Result};
use crate::AccountKind;
use chrono::{Datelike, Days, Months, NaiveDate};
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

#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum TransactionsBy {
    Account,
    Category,
    Payee,
    Month,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct TransactionLine {
    pub txn_id: i64,
    pub date: NaiveDate,
    pub account: String,
    /// "No Payee" when the entry has none.
    pub payee: String,
    /// "Auto:Fuel", or "Uncategorized".
    pub category: String,
    /// The split's memo, or the entry's when the split has none.
    pub memo: String,
    pub amount_cents: i64,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct TransactionGroup {
    /// The account, the category's full name, the payee, or "December 2026".
    pub name: String,
    pub total_cents: i64,
    /// Oldest first.
    pub lines: Vec<TransactionLine>,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct TransactionsReport {
    pub total_cents: i64,
    /// By name; months in date order.
    pub groups: Vec<TransactionGroup>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum SummaryBy {
    Category,
    Payee,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum ReportInterval {
    /// The whole range as one column.
    Total,
    Month,
    Quarter,
    Year,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum ReportCompare {
    /// All of last month, then this month up to today.
    MonthToLastMonth,
    /// January 1 to the same day last year, then this year up to today.
    YearToDateToLastYear,
    /// The year before last, then last year.
    LastYearToYearBefore,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct ReportColumn {
    pub from: NaiveDate,
    pub to: NaiveDate,
    /// "Dec 2026", "Q4 2026", "2026", "Amount" (the only column) or "Total" (the sum of the others). Empty in a
    /// Comparison, whose columns are headed by their dates; Net Worth's are headed by `to`.
    pub label: String,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum ReportTableRowKind {
    /// A name with no amounts: "Income", "Bank Accounts".
    Heading,
    Entry,
    /// "Total Income".
    Subtotal,
    /// The last row: "Total" or "Net Worth".
    Total,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct ReportChange {
    /// Second column minus first: above 0 is good for the wallet (more income, less spending), below 0 is not.
    pub cents: i64,
    /// How much bigger or smaller the income or the spending got, "41.7%" or "-37.8%"; "–" when the first is 0.
    pub percent: String,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct ReportTableRow {
    pub kind: ReportTableRowKind,
    pub name: String,
    /// The name on its own, for a CSV: "Auto:Fuel" where `name` is "Fuel" under "Auto".
    pub full_name: String,
    /// How far the name is indented: 0, 1, 2, …
    pub depth: u8,
    /// One per column; empty on a heading.
    pub cents: Vec<i64>,
    /// Comparison only.
    pub change: Option<ReportChange>,
}

/// Summary, Comparison and Net Worth.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct ReportTable {
    pub columns: Vec<ReportColumn>,
    /// Empty when there is nothing to list.
    pub rows: Vec<ReportTableRow>,
    /// The chart's value per column, the Total column left out: spending as a positive amount, or net worth.
    pub chart_cents: Vec<i64>,
}

/// A row's place in the order: its name without capitals, the name, and an id that keeps a category somebody named
/// "Uncategorized" apart from the lines without one.
type Key = (String, String, Option<i64>);

fn key(name: &str, id: Option<i64>) -> Key {
    (name.to_lowercase(), name.to_string(), id)
}

fn payee_key(payee: &str) -> Key {
    if payee.is_empty() { key("No Payee", None) } else { key(payee, Some(0)) }
}

/// A line that isn't a transfer, in an entry that isn't void.
struct Line {
    txn_id: i64,
    date: NaiveDate,
    account_id: i64,
    payee: String,
    memo: String,
    cents: i64,
    category_id: Option<i64>,
}

/// The apps draw no more columns than this ("Too Many Columns"), so a table past it comes back without rows: a mistyped
/// year (0202) is thousands of months, and working them out froze the window.
const MAX_COLUMNS: usize = 241;

/// The range cut at each month, quarter or year; the first and last can be shorter.
fn columns(from: NaiveDate, to: NaiveDate, interval: ReportInterval) -> Vec<ReportColumn> {
    let mut out = vec![];
    let mut start = from;
    while start <= to {
        let (y, m) = (start.year(), start.month());
        let (label, first, months) = match interval {
            ReportInterval::Total => {
                out.push(ReportColumn { from, to, label: "Amount".into() });
                break;
            }
            ReportInterval::Month => (start.format("%b %Y").to_string(), m, 1),
            ReportInterval::Quarter => (format!("Q{} {y}", (m - 1) / 3 + 1), (m - 1) / 3 * 3 + 1, 3),
            ReportInterval::Year => (y.to_string(), 1, 12),
        };
        let next = NaiveDate::from_ymd_opt(y, first, 1).and_then(|d| d.checked_add_months(Months::new(months))).unwrap_or(NaiveDate::MAX);
        out.push(ReportColumn { from: start, to: (next - Days::new(1)).min(to), label });
        start = next;
    }
    out
}

fn compare_columns(compare: ReportCompare, today: NaiveDate) -> [ReportColumn; 2] {
    let first_of = |y: i32, m: u32| NaiveDate::from_ymd_opt(y, m, 1).unwrap_or(today);
    let y = today.year();
    let col = |from, to| ReportColumn { from, to, label: String::new() };
    match compare {
        ReportCompare::MonthToLastMonth => {
            let this = first_of(y, today.month());
            [col(this - Months::new(1), this - Days::new(1)), col(this, today)]
        }
        // February 29 becomes February 28.
        ReportCompare::YearToDateToLastYear => [col(first_of(y - 1, 1), today - Months::new(12)), col(first_of(y, 1), today)],
        ReportCompare::LastYearToYearBefore => {
            [col(first_of(y - 2, 1), first_of(y - 1, 1) - Days::new(1)), col(first_of(y - 1, 1), first_of(y, 1) - Days::new(1))]
        }
    }
}

/// `growth`: 1 where a bigger amount is more (income), -1 where it is less (spending is below 0).
fn change(first: i64, second: i64, growth: i64) -> ReportChange {
    let cents = second - first;
    let percent = if first == 0 { "–".to_string() } else {
        // Rounded in whole tenths, so 0.0% never shows as -0.0%.
        let (n, d) = (cents as i128 * growth as i128 * 1000, first.unsigned_abs() as i128);
        let tenths = (n.abs() + d / 2) / d;
        format!("{}{}.{}%", if n < 0 && tenths > 0 { "-" } else { "" }, tenths / 10, tenths % 10)
    };
    ReportChange { cents, percent }
}

fn add(sums: &mut [i64], more: &[i64]) {
    for (a, b) in sums.iter_mut().zip(more) {
        *a += b;
    }
}

fn row(kind: ReportTableRowKind, name: impl Into<String>, depth: u8, cents: Vec<i64>) -> ReportTableRow {
    let name = name.into();
    ReportTableRow { kind, full_name: name.clone(), name, depth, cents, change: None }
}

impl Ledger {
    /// From the first entry to today, or to the last entry when that is later: the Dates menu's All Dates.
    pub fn all_dates(&self, today: NaiveDate) -> Result<ReportColumn> {
        let (first, last): (Option<NaiveDate>, Option<NaiveDate>) =
            self.conn.query_row("SELECT min(date), max(date) FROM transactions WHERE void = 0", [], |r| Ok((r.get(0)?, r.get(1)?)))?;
        Ok(ReportColumn { from: first.unwrap_or(today).min(today), to: last.unwrap_or(today).max(today), label: String::new() })
    }

    fn report_lines(&self, from: NaiveDate, to: NaiveDate, accounts: &[i64]) -> Result<Vec<Line>> {
        let sql = format!(
            "SELECT t.id, t.date, t.account_id, t.payee, CASE WHEN s.memo <> '' THEN s.memo ELSE t.memo END, s.amount_cents, s.category_id
             FROM splits s JOIN transactions t ON t.id = s.transaction_id
             WHERE s.transfer_account_id IS NULL AND t.void = 0 AND t.date BETWEEN ?1 AND ?2 {}
             ORDER BY t.date, t.id, s.id",
            crate::dashboard::in_accounts(accounts)
        );
        let mut st = self.conn.prepare(&sql)?;
        let rows = st.query_map(params![from, to], |r| {
            Ok(Line { txn_id: r.get(0)?, date: r.get(1)?, account_id: r.get(2)?, payee: r.get(3)?, memo: r.get(4)?, cents: r.get(5)?, category_id: r.get(6)? })
        })?;
        Ok(rows.collect::<rusqlite::Result<_>>()?)
    }

    /// Every category's place: its top level first, then the names down to itself.
    fn category_paths(&self) -> Result<HashMap<i64, Vec<Key>>> {
        let parent = crate::categories::parents(&self.conn)?;
        Ok(parent
            .keys()
            .map(|&id| {
                let mut path = vec![];
                let mut cur = Some(id);
                while let Some((c, (p, n))) = cur.and_then(|c| parent.get(&c).map(|x| (c, x))) {
                    path.push(key(n, Some(c)));
                    cur = *p;
                    if path.len() > 3 {
                        break;
                    }
                }
                path.reverse();
                (id, path)
            })
            .collect())
    }

    /// Every line but transfers, in groups.
    pub fn transactions_report(&self, by: TransactionsBy, from: NaiveDate, to: NaiveDate, accounts: &[i64]) -> Result<TransactionsReport> {
        let paths = self.category_paths()?;
        let names: HashMap<i64, String> = self.accounts()?.into_iter().map(|a| (a.id, a.name)).collect();
        let none = vec![key("Uncategorized", None)];
        let mut groups: BTreeMap<Vec<Key>, TransactionGroup> = BTreeMap::new();
        for l in self.report_lines(from, to, accounts)? {
            let path = l.category_id.and_then(|c| paths.get(&c)).unwrap_or(&none);
            let category = path.iter().map(|k| k.1.as_str()).collect::<Vec<_>>().join(":");
            let account = names.get(&l.account_id).cloned().unwrap_or_default();
            let payee = payee_key(&l.payee);
            let (place, name) = match by {
                TransactionsBy::Account => (vec![key(&account, Some(l.account_id))], account.clone()),
                TransactionsBy::Category => (path.clone(), category.clone()),
                TransactionsBy::Payee => (vec![payee.clone()], payee.1.clone()),
                TransactionsBy::Month => (vec![key(&l.date.format("%Y-%m").to_string(), None)], l.date.format("%B %Y").to_string()),
            };
            let g = groups.entry(place).or_insert_with(|| TransactionGroup { name, total_cents: 0, lines: vec![] });
            g.total_cents += l.cents;
            g.lines.push(TransactionLine { txn_id: l.txn_id, date: l.date, account, payee: payee.1, category, memo: l.memo, amount_cents: l.cents });
        }
        let groups: Vec<_> = groups.into_values().collect();
        Ok(TransactionsReport { total_cents: groups.iter().map(|g| g.total_cents).sum(), groups })
    }

    /// Income, Expenses and their total for each column, each row with its `growth` (see `change`). A category counts with
    /// its top level, so a row is always the sum of its subcategories; lines without one go by the sign of their total.
    fn summary_rows(&self, by: SummaryBy, columns: &[ReportColumn], accounts: &[i64]) -> Result<Vec<(i64, ReportTableRow)>> {
        let (Some(from), Some(to)) = (columns.iter().map(|c| c.from).min(), columns.iter().map(|c| c.to).max()) else { return Ok(vec![]) };
        let paths = self.category_paths()?;
        let income: HashMap<i64, bool> = {
            let mut st = self.conn.prepare("SELECT id, kind = 'income' FROM categories")?;
            let rows = st.query_map([], |r| Ok((r.get(0)?, r.get(1)?)))?;
            rows.collect::<rusqlite::Result<_>>()?
        };
        let lines: Vec<(usize, Line)> = self
            .report_lines(from, to, accounts)?
            .into_iter()
            .filter_map(|l| columns.iter().position(|c| c.from <= l.date && l.date <= c.to).map(|i| (i, l)))
            .collect();
        if lines.is_empty() {
            return Ok(vec![]);
        }
        let none = vec![key("Uncategorized", None)];
        let none_is_income = lines.iter().filter(|(_, l)| l.category_id.is_none()).map(|(_, l)| l.cents).sum::<i64>() > 0;
        // Income, then Expenses: each row's sums by its place, a category's added into every level above it.
        let mut blocks: [BTreeMap<Vec<Key>, Vec<i64>>; 2] = Default::default();
        let mut totals = [vec![0; columns.len()], vec![0; columns.len()]];
        for (i, l) in &lines {
            let path = l.category_id.and_then(|c| paths.get(&c)).unwrap_or(&none);
            let is_income = path[0].2.map_or(none_is_income, |top| income.get(&top) == Some(&true));
            let b = usize::from(!is_income);
            totals[b][*i] += l.cents;
            let payee;
            let place = match by {
                SummaryBy::Category => path,
                SummaryBy::Payee => {
                    payee = vec![payee_key(&l.payee)];
                    &payee
                }
            };
            for n in 1..=place.len() {
                blocks[b].entry(place[..n].to_vec()).or_insert_with(|| vec![0; columns.len()])[*i] += l.cents;
            }
        }
        use ReportTableRowKind::*;
        let mut out = vec![];
        let mut all = vec![0; columns.len()];
        for ((name, growth), (block, total)) in [("Income", 1), ("Expenses", -1)].into_iter().zip(blocks.into_iter().zip(totals)) {
            out.push((growth, row(Heading, name, 0, vec![])));
            for (place, cents) in block {
                let mut r = row(Entry, place[place.len() - 1].1.as_str(), place.len() as u8, cents);
                r.full_name = place.iter().map(|k| k.1.as_str()).collect::<Vec<_>>().join(":");
                out.push((growth, r));
            }
            add(&mut all, &total);
            out.push((growth, row(Subtotal, format!("Total {name}"), 0, total)));
        }
        out.push((1, row(Total, "Total", 0, all)));
        Ok(out)
    }

    /// Income and Expenses by category or payee, a column per interval and, with more than the whole range, a Total column.
    pub fn summary_report(&self, by: SummaryBy, interval: ReportInterval, from: NaiveDate, to: NaiveDate, accounts: &[i64]) -> Result<ReportTable> {
        let mut columns = columns(from, to, interval);
        if columns.len() > MAX_COLUMNS {
            return Ok(ReportTable { columns, rows: vec![], chart_cents: vec![] });
        }
        let mut rows: Vec<ReportTableRow> = self.summary_rows(by, &columns, accounts)?.into_iter().map(|r| r.1).collect();
        let chart_cents = rows.iter().rev().find(|r| r.kind == ReportTableRowKind::Subtotal).map(|r| r.cents.iter().map(|c| -c).collect()).unwrap_or_default();
        if interval != ReportInterval::Total {
            columns.push(ReportColumn { from, to, label: "Total".into() });
            for r in rows.iter_mut().filter(|r| r.kind != ReportTableRowKind::Heading) {
                r.cents.push(r.cents.iter().sum());
            }
        }
        Ok(ReportTable { columns, rows, chart_cents })
    }

    /// Two periods side by side, the earlier one first, with the difference on every row but the headings.
    pub fn comparison_report(&self, by: SummaryBy, compare: ReportCompare, today: NaiveDate, accounts: &[i64]) -> Result<ReportTable> {
        let columns = compare_columns(compare, today).to_vec();
        let rows = self
            .summary_rows(by, &columns, accounts)?
            .into_iter()
            .map(|(growth, mut r)| {
                if let [first, second] = r.cents[..] {
                    r.change = Some(change(first, second, growth));
                }
                r
            })
            .collect();
        Ok(ReportTable { columns, rows, chart_cents: vec![] })
    }

    /// Every account's balance at the end of each interval; the last column is `to`. A card counts as on the Dashboard
    /// (`balance_history`): under Assets for a balance in your favor and under Liabilities for one that is owed, so one
    /// that was both is in both. A closed account is listed while any column has a balance.
    pub fn net_worth_report(&self, interval: ReportInterval, from: NaiveDate, to: NaiveDate, accounts: &[i64]) -> Result<ReportTable> {
        let columns = columns(from, to, interval);
        if columns.is_empty() || columns.len() > MAX_COLUMNS {
            return Ok(ReportTable { columns, rows: vec![], chart_cents: vec![] });
        }
        let sql = format!(
            "SELECT t.account_id, t.date, sum(s.amount_cents) FROM splits s JOIN transactions t ON t.id = s.transaction_id
             WHERE t.date <= ?1 {} GROUP BY 1, 2",
            crate::dashboard::in_accounts(accounts)
        );
        let mut balances: HashMap<i64, Vec<i64>> = HashMap::new();
        let mut st = self.conn.prepare(&sql)?;
        for r in st.query_map([to], |r| Ok((r.get::<_, i64>(0)?, r.get::<_, NaiveDate>(1)?, r.get::<_, i64>(2)?)))? {
            let (account, date, cents) = r?;
            // Counted from the first column that ends on or after its day.
            let i = columns.partition_point(|c| c.to < date);
            for b in &mut balances.entry(account).or_insert_with(|| vec![0; columns.len()])[i..] {
                *b += cents;
            }
        }
        let zeros = vec![0; columns.len()];
        let listed: Vec<(AccountKind, String, Vec<i64>)> = self
            .accounts()?
            .into_iter()
            .filter(|a| accounts.is_empty() || accounts.contains(&a.id))
            .map(|a| (a.closed, a.kind, a.name, balances.remove(&a.id).unwrap_or_else(|| zeros.clone())))
            .filter(|(closed, _, _, b)| !closed || b.iter().any(|c| *c != 0))
            .map(|(_, kind, name, b)| (kind, name, b))
            .collect();
        if listed.is_empty() {
            return Ok(ReportTable { columns, rows: vec![], chart_cents: vec![] });
        }
        let of = |kinds: &[AccountKind]| -> Vec<(String, Vec<i64>)> { listed.iter().filter(|a| kinds.contains(&a.0)).map(|a| (a.1.clone(), a.2.clone())).collect() };
        let cards = of(&[AccountKind::Credit]);
        let in_favor = |b: &[i64]| b.iter().any(|c| *c > 0);
        let part = |b: &[i64], f: fn(i64) -> i64| b.iter().map(|c| f(*c)).collect::<Vec<_>>();
        let card_assets = cards.iter().filter(|c| in_favor(&c.1)).map(|c| (c.0.clone(), part(&c.1, |x| x.max(0)))).collect();
        let owed = cards.iter().filter(|c| !in_favor(&c.1) || c.1.iter().any(|x| *x < 0)).map(|c| (c.0.clone(), part(&c.1, |x| x.min(0)))).collect();

        use ReportTableRowKind::*;
        let cards = "Credit Card Accounts";
        let sides = [
            ("Assets", vec![("Bank Accounts", of(&[AccountKind::Checking, AccountKind::Savings])), ("Cash Accounts", of(&[AccountKind::Cash])), (cards, card_assets)]),
            ("Liabilities", vec![(cards, owed)]),
        ];
        let mut rows = vec![];
        let mut worth = zeros.clone();
        for (side, groups) in sides {
            let mut side_total = zeros.clone();
            rows.push(row(Heading, side, 0, vec![]));
            for (group, accounts) in groups.into_iter().filter(|g| !g.1.is_empty()) {
                let mut total = zeros.clone();
                rows.push(row(Heading, group, 1, vec![]));
                for (name, balance) in accounts {
                    add(&mut total, &balance);
                    rows.push(row(Entry, name, 2, balance));
                }
                add(&mut side_total, &total);
                rows.push(row(Subtotal, format!("Total {group}"), 1, total));
            }
            add(&mut worth, &side_total);
            rows.push(row(Subtotal, format!("Total {side}"), 0, side_total));
        }
        rows.push(row(Total, "Net Worth", 0, worth.clone()));
        Ok(ReportTable { columns, rows, chart_cents: worth })
    }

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
