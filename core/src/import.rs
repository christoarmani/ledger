//! QIF import: parser output -> a brand-new .ldg file. Never imports into an existing file.
//! Not undoable (it makes a new file), so it writes in one plain SQL transaction, then runs the
//! consistency check.

use crate::ledger::{invalid, Ledger, Result};
use crate::qif::{self, AccountKind as QKind, Cleared as QCleared, QifTarget};
use crate::register::Cleared;
use chrono::{Datelike, NaiveDate};
use rusqlite::{params, Transaction};
use std::collections::{BTreeMap, HashMap, HashSet};
use std::fmt::Write as _;
use std::path::Path;

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct AccountReport {
    pub id: i64,
    pub name: String,
    /// checking | savings | credit | cash
    pub kind: String,
    /// Closed placeholder made for a transfer target that wasn't imported.
    pub placeholder: bool,
    pub ending_balance_cents: i64,
    pub balance_today_cents: i64,
    pub txn_count: i64,
    pub unmatched_transfers: i64,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct SkippedAccount {
    pub name: String,
    pub qif_type: String,
}

#[derive(Debug, Clone, PartialEq, Eq, Default, uniffi::Record)]
pub struct ImportReport {
    pub accounts: Vec<AccountReport>,
    /// Accounts left out: Oth A, Oth L, Invst and unknown types.
    pub skipped_accounts: Vec<SkippedAccount>,
    pub transfer_pairs: i64,
    /// Transfer sides pointing at a skipped (unsupported) account.
    pub transfers_to_unsupported: i64,
    /// Transfer sides pointing at an account missing from the export.
    pub transfers_to_missing: i64,
    /// Other transfer sides whose partner wasn't found.
    pub transfers_unmatched_other: i64,
    pub distinct_payees: i64,
    pub memorized_payees: i64,
    pub categories: i64,
    pub unknown_sections: HashMap<String, u64>,
    pub ignored_fields: HashMap<String, u64>,
    pub warnings: Vec<String>,
}

struct Side {
    split_id: i64,
    txn_id: i64,
    account: i64,
    other: i64,
    date: NaiveDate,
    amount: i64,
    whole: bool,
    void: bool,
    payee: String,
    memo: String,
}

/// Reads `qif_path`, creates `out_path` (must not exist), and returns the open file plus a report.
/// The detailed list (unmatched transfers with payees and amounts) goes to `details_path` if given.
pub fn import_qif(qif_path: &Path, out_path: &Path, details_path: Option<&Path>, today: NaiveDate) -> Result<(Ledger, ImportReport)> {
    let bytes = std::fs::read(qif_path)?;
    import_bytes(&bytes, out_path, details_path, today)
}

pub fn import_bytes(bytes: &[u8], out_path: &Path, details_path: Option<&Path>, today: NaiveDate) -> Result<(Ledger, ImportReport)> {
    let file = qif::parse(bytes);
    if file.accounts.is_empty() {
        return invalid("This file has no accounts. Export from Quicken with all accounts selected.");
    }
    let mut ledger = Ledger::create(out_path)?;
    match fill(&mut ledger, &file, details_path, today) {
        Ok(report) => Ok((ledger, report)),
        Err(e) => {
            // Any failure, or the retry would say the file already exists.
            drop(ledger);
            let _ = std::fs::remove_file(out_path);
            Err(e)
        }
    }
}

fn fill(ledger: &mut Ledger, file: &qif::QifFile, details_path: Option<&Path>, today: NaiveDate) -> Result<ImportReport> {
    let (mut report, unmatched) = ledger.write_untracked(|tx| write_all(tx, file))?;
    ledger.check_consistency()?;
    // Quicken writes 12/15/26 for 1926 and 12/15'26 for 2026. Other programs mean 2026 by the first.
    let long_ago = today.year() - 80;
    let old = file.accounts.iter().flat_map(|a| &a.transactions).filter(|t| t.date.year() < long_ago).count();
    if old > 0 {
        let entries = if old == 1 { "1 entry is" } else { &format!("{old} entries are") };
        report.warnings.push(format!("{entries} dated before {long_ago}. A date like 12/15/26 is read as 1926, as Quicken writes it."));
    }
    for a in &mut report.accounts {
        a.ending_balance_cents = ledger.ending_balance(a.id)?;
        a.balance_today_cents = ledger.balance_as_of(a.id, today)?;
    }
    if let Some(p) = details_path {
        std::fs::write(p, details(&report, &unmatched))?;
    }
    Ok(report)
}

fn details(r: &ImportReport, unmatched: &[String]) -> String {
    let mut s = String::from("Ledger import details. Private: keep this file in private/.\n\nAccounts (ending balance / balance today / transactions / unmatched transfers)\n");
    for a in &r.accounts {
        let _ = writeln!(
            s,
            "  {}{} [{}]: {} / {} / {} / {}",
            a.name,
            if a.placeholder { " (placeholder, closed)" } else { "" },
            a.kind,
            crate::Money(a.ending_balance_cents),
            crate::Money(a.balance_today_cents),
            a.txn_count,
            a.unmatched_transfers
        );
    }
    s.push_str("\nSkipped accounts\n");
    for a in &r.skipped_accounts {
        let _ = writeln!(s, "  {} ({})", a.name, a.qif_type);
    }
    s.push_str("\nUnmatched transfer sides (date, account, payee, amount, other account)\n");
    for u in unmatched {
        let _ = writeln!(s, "  {u}");
    }
    s.push_str("\nParser warnings\n");
    for w in &r.warnings {
        let _ = writeln!(s, "  {w}");
    }
    s
}

fn kind_name(k: QKind) -> &'static str {
    match k {
        QKind::Bank => "Bank",
        QKind::CCard => "CCard",
        QKind::Cash => "Cash",
        QKind::OthA => "Oth A",
        QKind::OthL => "Oth L",
        QKind::Invst => "Invst",
        QKind::Unknown => "unknown",
    }
}

fn ledger_kind(name: &str, k: QKind) -> Option<&'static str> {
    match k {
        // QIF has one Bank type; savings is guessed from the name and can be changed afterwards.
        QKind::Bank if name.to_lowercase().contains("sav") => Some("savings"),
        QKind::Bank => Some("checking"),
        QKind::CCard => Some("credit"),
        QKind::Cash => Some("cash"),
        _ => None,
    }
}

struct Cats<'a> {
    tx: &'a Transaction<'a>,
    ids: HashMap<String, i64>,
}

impl Cats<'_> {
    /// "A:B:C" -> nested ids, creating as needed. Deeper paths fold into the third level ("C:D").
    fn get(&mut self, full: &str, income: bool) -> Result<i64> {
        let parts: Vec<&str> = full.split(':').map(str::trim).collect();
        let mut levels: Vec<String> = parts.iter().take(2).map(|s| s.to_string()).collect();
        if parts.len() > 2 {
            levels.push(parts[2..].join(":"));
        }
        let mut parent: Option<i64> = None;
        let mut path = String::new();
        for name in levels {
            if !path.is_empty() {
                path.push(':');
            }
            path.push_str(&name);
            if let Some(id) = self.ids.get(&path) {
                parent = Some(*id);
                continue;
            }
            self.tx.execute(
                "INSERT INTO categories (parent_id, name, kind) VALUES (?1, ?2, ?3)",
                params![parent, name, if income { "income" } else { "expense" }],
            )?;
            let id = self.tx.last_insert_rowid();
            self.ids.insert(path.clone(), id);
            parent = Some(id);
        }
        Ok(parent.expect("at least one level"))
    }
}

fn placeholder(tx: &Transaction, acct: &mut HashMap<String, i64>, name: &str, r: &mut ImportReport) -> Result<i64> {
    if let Some(id) = acct.get(name) {
        return Ok(*id);
    }
    tx.execute("INSERT INTO accounts (name, kind, sort_order, closed) VALUES (?1, 'checking', 1000000, 1)", [name])?;
    let id = tx.last_insert_rowid();
    acct.insert(name.to_string(), id);
    r.accounts.push(AccountReport {
        id,
        name: name.into(),
        kind: "checking".into(),
        placeholder: true,
        ending_balance_cents: 0,
        balance_today_cents: 0,
        txn_count: 0,
        unmatched_transfers: 0,
    });
    Ok(id)
}

fn cleared(c: QCleared) -> Cleared {
    match c {
        QCleared::None => Cleared::None,
        QCleared::Cleared => Cleared::Cleared,
        QCleared::Reconciled => Cleared::Reconciled,
    }
}

fn write_all(tx: &Transaction, file: &qif::QifFile) -> Result<(ImportReport, Vec<String>)> {
    let mut r = ImportReport {
        unknown_sections: file.unknown_sections.iter().map(|(k, v)| (k.clone(), *v as u64)).collect(),
        ignored_fields: file.ignored_fields.iter().map(|(k, v)| (k.clone(), *v as u64)).collect(),
        warnings: file.warnings.clone(),
        ..Default::default()
    };

    // 1. Accounts.
    let mut acct: HashMap<String, i64> = HashMap::new();
    let mut unsupported: HashSet<String> = HashSet::new();
    for (i, a) in file.accounts.iter().enumerate() {
        match ledger_kind(&a.name, a.kind) {
            Some(k) if !acct.contains_key(&a.name) => {
                tx.execute("INSERT INTO accounts (name, kind, sort_order) VALUES (?1, ?2, ?3)", params![a.name, k, i as i64 + 1])?;
                acct.insert(a.name.clone(), tx.last_insert_rowid());
                r.accounts.push(AccountReport {
                    id: tx.last_insert_rowid(),
                    name: a.name.clone(),
                    kind: k.into(),
                    placeholder: false,
                    ending_balance_cents: 0,
                    balance_today_cents: 0,
                    txn_count: a.transactions.len() as i64,
                    unmatched_transfers: 0,
                });
            }
            Some(_) => {}
            None => {
                unsupported.insert(a.name.clone());
                r.skipped_accounts.push(SkippedAccount { name: a.name.clone(), qif_type: kind_name(a.kind).into() });
            }
        }
    }
    // 2. Categories.
    let mut cats = Cats { tx, ids: HashMap::new() };
    for c in &file.categories {
        let id = cats.get(&c.name, c.income)?;
        if let Some(d) = &c.description {
            tx.execute("UPDATE categories SET description = ?2 WHERE id = ?1", params![id, d])?;
        }
    }
    let opening = cats.get("Opening Balance", true)?;

    // 3. Transactions, collecting transfer sides.
    let mut sides: Vec<Side> = Vec::new();
    let mut unpaired_kind: HashMap<i64, &'static str> = HashMap::new();
    let mut last_use: HashMap<String, (NaiveDate, i64, i64)> = HashMap::new(); // payee -> (date, txn_id, amount)
    for a in &file.accounts {
        let Some(&account) = acct.get(&a.name) else { continue };
        if unsupported.contains(&a.name) {
            continue;
        }
        let mut opened = false;
        for t in &a.transactions {
            let payee = t.payee.clone().unwrap_or_default();
            tx.execute(
                "INSERT INTO transactions (account_id, date, chk_no, payee, memo, cleared, void) VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7)",
                params![account, t.date, t.chk_no.clone().unwrap_or_default(), payee, t.memo.clone().unwrap_or_default(), cleared(t.cleared).as_str(), t.void],
            )?;
            let txn_id = tx.last_insert_rowid();
            let lines: Vec<(QifTarget, String, i64)> = if t.splits.is_empty() {
                vec![(t.category.clone(), String::new(), t.amount_cents)]
            } else {
                t.splits.iter().map(|s| (s.target.clone(), s.memo.clone().unwrap_or_default(), s.amount_cents)).collect()
            };
            let whole = lines.len() == 1;
            for (target, memo, amount) in lines {
                let (mut cat, mut xfer) = (None, None);
                match &target {
                    QifTarget::Transfer(n) if *n == a.name => {
                        // The opening balance is the first self-transfer; any later one is left uncategorized.
                        if !opened {
                            cat = Some(opening);
                            opened = true;
                        }
                    }
                    QifTarget::Transfer(n) => {
                        let missing = !acct.contains_key(n);
                        let other = placeholder(tx, &mut acct, n, &mut r)?;
                        xfer = Some(other);
                        if missing || unsupported.contains(n) {
                            unpaired_kind.insert(other, if unsupported.contains(n) { "unsupported" } else { "missing" });
                        }
                    }
                    QifTarget::Category(n) => cat = Some(cats.get(n, amount > 0)?),
                    QifTarget::None => {}
                }
                let (amt, orig) = if t.void && amount != 0 { (0, Some(amount)) } else { (amount, None) };
                tx.execute(
                    "INSERT INTO splits (transaction_id, category_id, transfer_account_id, amount_cents, void_original_cents, memo) VALUES (?1, ?2, ?3, ?4, ?5, ?6)",
                    params![txn_id, cat, xfer, amt, orig, memo],
                )?;
                if let Some(other) = xfer {
                    sides.push(Side {
                        split_id: tx.last_insert_rowid(),
                        txn_id,
                        account,
                        other,
                        date: t.date,
                        amount: amt,
                        whole,
                        void: t.void,
                        payee: payee.clone(),
                        memo: if whole { t.memo.clone().unwrap_or_default() } else { memo.clone() },
                    });
                }
            }
            if !payee.is_empty() {
                let e = last_use.entry(payee.clone()).or_insert((t.date, txn_id, t.amount_cents));
                if t.date >= e.0 {
                    *e = (t.date, txn_id, t.amount_cents);
                }
            }
        }
    }

    // 4. Transfer pairing: group by (account pair, date, amount seen from the lower account id).
    type Group = (Vec<usize>, Vec<usize>);
    let mut groups: BTreeMap<(i64, i64, NaiveDate, i64), Group> = BTreeMap::new();
    for (i, s) in sides.iter().enumerate() {
        if unpaired_kind.contains_key(&s.other) {
            continue;
        }
        let (lo, hi) = (s.account.min(s.other), s.account.max(s.other));
        let amt_lo = if s.account == lo { s.amount } else { -s.amount };
        let g = groups.entry((lo, hi, s.date, amt_lo)).or_default();
        if s.account == lo { g.0.push(i) } else { g.1.push(i) }
    }
    let mut paired = vec![false; sides.len()];
    for (lo_sides, mut hi_sides) in groups.into_values() {
        for li in lo_sides {
            let a = &sides[li];
            let ok = |b: &Side| b.void == a.void && (a.whole || b.whole);
            let pick = hi_sides
                .iter()
                .position(|&h| ok(&sides[h]) && sides[h].payee == a.payee && sides[h].memo == a.memo)
                .or_else(|| hi_sides.iter().position(|&h| ok(&sides[h]) && sides[h].payee == a.payee))
                .or_else(|| hi_sides.iter().position(|&h| ok(&sides[h]) && sides[h].memo == a.memo))
                .or_else(|| hi_sides.iter().position(|&h| ok(&sides[h])));
            let Some(p) = pick else { continue };
            let hi = hi_sides.remove(p);
            let b = &sides[hi];
            tx.execute("UPDATE splits SET mirror_split_id = ?2 WHERE id = ?1", params![a.split_id, b.split_id])?;
            tx.execute("UPDATE splits SET mirror_split_id = ?2 WHERE id = ?1", params![b.split_id, a.split_id])?;
            // The mirror side follows the split side's shared fields (date already equal).
            let (src, mir) = if a.whole && !b.whole { (b, a) } else { (a, b) };
            if !src.whole {
                tx.execute(
                    "UPDATE transactions SET payee = (SELECT payee FROM transactions WHERE id = ?2), chk_no = (SELECT chk_no FROM transactions WHERE id = ?2) WHERE id = ?1",
                    params![mir.txn_id, src.txn_id],
                )?;
            }
            paired[li] = true;
            paired[hi] = true;
            r.transfer_pairs += 1;
        }
    }
    let names: HashMap<i64, String> = acct.iter().map(|(n, id)| (*id, n.clone())).collect();
    let mut unmatched = Vec::new();
    for (i, s) in sides.iter().enumerate() {
        if paired[i] {
            continue;
        }
        match unpaired_kind.get(&s.other) {
            Some(&"unsupported") => r.transfers_to_unsupported += 1,
            Some(_) => r.transfers_to_missing += 1,
            None => r.transfers_unmatched_other += 1,
        }
        if let Some(a) = r.accounts.iter_mut().find(|x| x.id == s.account) {
            a.unmatched_transfers += 1;
        }
        unmatched.push(format!(
            "{} | {} | {} | {} | [{}]",
            s.date.format("%-m/%-d/%Y"),
            names[&s.account],
            s.payee,
            crate::Money(s.amount),
            names[&s.other]
        ));
    }

    // 5. Last reconcile date per account.
    tx.execute(
        "UPDATE accounts SET last_reconciled_on = (SELECT max(date) FROM transactions t WHERE t.account_id = accounts.id AND t.cleared = 'reconciled')",
        [],
    )?;

    // 6. Payees: memorized list first, then every other payee from its most recent use.
    for m in &file.memorized {
        let Some(name) = m.payee.as_deref().filter(|p| !p.is_empty()) else { continue };
        let (cat, xfer, split) = match (&m.category, m.splits.len()) {
            (_, n) if n > 1 => (None, None, true),
            (QifTarget::Category(c), _) => (Some(cats.get(c, m.amount_cents > 0)?), None, false),
            (QifTarget::Transfer(a), _) => (None, acct.get(a).copied(), false),
            _ => (None, None, false),
        };
        let last = last_use.get(name).map(|x| x.0);
        let n = tx.execute(
            "INSERT OR IGNORE INTO payees (name, memo_amount_cents, memo_category_id, memo_is_split, last_used_on, memo_transfer_account_id) VALUES (?1, ?2, ?3, ?4, ?5, ?6)",
            params![name, m.amount_cents, cat, split, last, xfer],
        )?;
        r.memorized_payees += n as i64;
    }
    for (name, (date, txn_id, amount)) in &last_use {
        let (cat, xfer, split): (Option<i64>, Option<i64>, bool) = tx.query_row(
            "SELECT CASE WHEN count(*) = 1 THEN max(category_id) END, CASE WHEN count(*) = 1 THEN max(transfer_account_id) END, count(*) > 1 FROM splits WHERE transaction_id = ?1",
            [txn_id],
            |row| Ok((row.get(0)?, row.get(1)?, row.get(2)?)),
        )?;
        tx.execute(
            "INSERT OR IGNORE INTO payees (name, memo_amount_cents, memo_category_id, memo_is_split, last_used_on, memo_transfer_account_id) VALUES (?1, ?2, ?3, ?4, ?5, ?6)",
            params![name, amount, cat, split, date, xfer],
        )?;
    }
    r.distinct_payees = last_use.len() as i64;
    r.categories = tx.query_row("SELECT count(*) FROM categories", [], |x| x.get(0))?;
    Ok((r, unmatched))
}
