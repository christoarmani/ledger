//! Card statement import (CSV): American Express and Capital One. A preview the app shows line by line, then one
//! undoable Add that enters the lines uncleared, remembers bank name → payee links and which lines came in.

use crate::ledger::{invalid, Ledger, Result, Tx};
use crate::register::{add_in, Cleared, SplitInput, TxnInput};
use crate::Money;
use chrono::NaiveDate;
use rusqlite::{params, Connection, OptionalExtension};
use std::collections::HashMap;
use std::path::Path;

/// Card payments on the statement; Reconcile handles those, so the import skips them. Refunds are kept.
const PAYMENTS: &[&str] = &["MOBILE PAYMENT - THANK YOU", "CAPITAL ONE AUTOPAY PYMT"];
/// What card networks put in front of the merchant ("AplPay TST* CHI JERS…").
const PREFIXES: &[&str] = &["APLPAY ", "TST* ", "TST*", "DD *", "DD*", "SQ *", "SQ*"];

/// One line of a card statement, from the account's point of view (a charge is negative).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CardRow {
    pub date: NaiveDate,
    /// The file's description with the padding squeezed out ("STORE HOWELL MI").
    pub bank_name: String,
    /// `tidy_bank_name` of the description as the file wrote it (it needs Amex's padding).
    pub link_name: String,
    pub amount_cents: i64,
    pub is_payment: bool,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum PayeeMatch {
    /// The bank name has a saved link.
    Known,
    /// No link yet, but a payee's name is in the bank name.
    Suggested,
    /// Nothing fits; the payee is blank.
    New,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct ImportLine {
    pub date: NaiveDate,
    /// As the statement shows it, for display ("AplPay PADDLE.NET* DASTORIA NY").
    pub bank_name: String,
    /// The tidied name links are saved under ("PADDLE.NET* DASTORIA").
    pub link_name: String,
    pub amount_cents: i64,
    pub payee: String,
    pub matched: PayeeMatch,
    /// Filled only when the payee has always used this one category; None means Chris picks.
    pub category_id: Option<i64>,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct StatementPreview {
    pub lines: Vec<ImportLine>,
    pub payments_skipped: u32,
    pub duplicates_skipped: u32,
}

/// Splits one CSV line, honouring "quoted, fields" and "" inside quotes.
fn fields(line: &str) -> Vec<String> {
    let (mut out, mut cur, mut quoted) = (vec![], String::new(), false);
    let mut chars = line.chars().peekable();
    while let Some(c) = chars.next() {
        match c {
            '"' if quoted && chars.peek() == Some(&'"') => {
                cur.push('"');
                chars.next();
            }
            '"' => quoted = !quoted,
            ',' if !quoted => out.push(std::mem::take(&mut cur)),
            c => cur.push(c),
        }
    }
    out.push(cur);
    out
}

/// Reads an American Express (Date, Description, Amount: charge +) or Capital One (Transaction Date, Description,
/// Debit, Credit) export, recognised by its header line.
pub fn read_card_csv(text: &str) -> Result<Vec<CardRow>> {
    let mut lines = text.trim_start_matches('\u{feff}').lines().enumerate().filter(|(_, l)| !l.trim().is_empty());
    let not_a_statement = "Ledger reads American Express and Capital One statements saved as CSV. This file isn’t one of those.";
    let Some((_, header)) = lines.next() else { return invalid(not_a_statement) };
    let names: Vec<String> = fields(header).iter().map(|h| h.trim().to_lowercase()).collect();
    let col = |n: &str| names.iter().position(|h| h == n);
    let date = col("transaction date").or_else(|| col("date"));
    let desc = col("description");
    let (amount, debit, credit) = (col("amount"), col("debit"), col("credit"));
    let (Some(date), Some(desc)) = (date, desc) else { return invalid(not_a_statement) };
    if amount.is_none() && (debit.is_none() || credit.is_none()) {
        return invalid(not_a_statement);
    }
    let mut out = vec![];
    for (i, line) in lines {
        let bad = || invalid(format!("Line {} of the statement couldn’t be read.", i + 1));
        let f = fields(line);
        let get = |c: usize| f.get(c).map(|s| s.trim()).unwrap_or("");
        let money = |s: &str| if s.is_empty() { Some(0) } else { Money::parse(s).map(|m| m.0) };
        let Some(d) = NaiveDate::parse_from_str(get(date), "%m/%d/%Y").or_else(|_| NaiveDate::parse_from_str(get(date), "%Y-%m-%d")).ok() else {
            return bad();
        };
        let cents = match (amount, debit, credit) {
            (Some(a), _, _) => money(get(a)).map(|c| -c),
            (_, Some(dr), Some(cr)) => money(get(dr)).zip(money(get(cr))).map(|(dr, cr)| cr - dr),
            _ => None,
        };
        let Some(cents) = cents else { return bad() };
        let bank_name = get(desc).split_whitespace().collect::<Vec<_>>().join(" ");
        if bank_name.is_empty() {
            return bad();
        }
        let is_payment = PAYMENTS.contains(&bank_name.to_uppercase().as_str());
        out.push(CardRow { date: d, bank_name, link_name: tidy_bank_name(get(desc).to_string()), amount_cents: cents, is_payment });
    }
    Ok(out)
}

/// The name a bank name's link is saved under: capitals, padding squeezed, the network prefix (AplPay, TST*, DD *,
/// SQ *) and Amex's padded trailing state dropped. "AplPay TST* CHI JERSCHICAGO   IL" → "CHI JERSCHICAGO".
#[uniffi::export]
pub fn tidy_bank_name(raw: String) -> String {
    let mut t = raw.trim();
    // Amex pads the state into its own column: two or more spaces, then two capitals.
    if let Some((head, last)) = t.rsplit_once(' ') {
        if last.len() == 2 && last.bytes().all(|b| b.is_ascii_uppercase()) && head.ends_with(' ') {
            t = head;
        }
    }
    let mut s = t.split_whitespace().collect::<Vec<_>>().join(" ").to_uppercase();
    while let Some(p) = PREFIXES.iter().find(|p| s.starts_with(**p) && s.len() > p.len()) {
        s = s[p.len()..].trim_start().to_string();
    }
    s
}

/// The payee whose name is in the tidied bank name as whole words (ignoring capitals), longest first:
/// "PADDLE.NET* DASTORIA" → Paddle. Names shorter than three letters never match.
pub fn suggest_payee<'a>(link_name: &str, payees: &'a [String]) -> Option<&'a String> {
    let hay = link_name.to_lowercase();
    let edge = |c: Option<char>| c.is_none_or(|c| !c.is_alphanumeric());
    payees
        .iter()
        .filter(|p| p.trim().chars().count() >= 3)
        .filter(|p| {
            let n = p.trim().to_lowercase();
            hay.match_indices(&n).any(|(i, _)| edge(hay[..i].chars().next_back()) && edge(hay[i + n.len()..].chars().next()))
        })
        .max_by_key(|p| p.trim().chars().count())
}

/// The category to fill for `payee`: the one it has always used, or None when it has used more than one (or none,
/// or a transfer). Uncategorized entries don't count.
pub(crate) fn only_category(c: &Connection, payee: &str) -> Result<Option<i64>> {
    let mut st = c.prepare_cached(
        "SELECT DISTINCT s.category_id, s.transfer_account_id FROM transactions t JOIN splits s ON s.transaction_id = t.id
         WHERE t.payee = ?1 COLLATE NOCASE AND t.void = 0 AND (s.category_id IS NOT NULL OR s.transfer_account_id IS NOT NULL) LIMIT 2",
    )?;
    let used: Vec<(Option<i64>, Option<i64>)> = st.query_map([payee.trim()], |r| Ok((r.get(0)?, r.get(1)?)))?.collect::<rusqlite::Result<_>>()?;
    Ok(match used[..] {
        [(Some(cat), None)] => Some(cat),
        _ => None,
    })
}

impl Ledger {
    /// Reads a statement file for `account_id` and works out each line's payee and category.
    pub fn preview_statement(&self, account_id: i64, path: &Path) -> Result<StatementPreview> {
        let bytes = std::fs::read(path)?;
        self.preview_statement_text(account_id, &String::from_utf8_lossy(&bytes))
    }

    pub fn preview_statement_text(&self, account_id: i64, text: &str) -> Result<StatementPreview> {
        self.account(account_id)?;
        let rows = read_card_csv(text)?;
        let payees: Vec<String> = self.payees("")?.into_iter().map(|p| p.name).collect();
        let mut seen: HashMap<(NaiveDate, String, i64), i64> = HashMap::new();
        let mut out = StatementPreview { lines: vec![], payments_skipped: 0, duplicates_skipped: 0 };
        for r in rows {
            if r.is_payment {
                out.payments_skipped += 1;
                continue;
            }
            // A file can hold the same charge twice (two equal purchases on one day): skip only as many as came in before.
            let n = seen.entry((r.date, r.bank_name.clone(), r.amount_cents)).or_default();
            *n += 1;
            let before: i64 = self.conn.query_row(
                "SELECT count(*) FROM statement_imports WHERE account_id = ?1 AND date = ?2 AND amount_cents = ?3 AND bank_name = ?4",
                params![account_id, r.date, r.amount_cents, r.bank_name],
                |x| x.get(0),
            )?;
            if *n <= before {
                out.duplicates_skipped += 1;
                continue;
            }
            let linked: Option<String> = self
                .conn
                .query_row("SELECT p.name FROM payee_links l JOIN payees p ON p.id = l.payee_id WHERE l.bank_name = ?1", [&r.link_name], |x| x.get(0))
                .optional()?;
            let link_name = r.link_name;
            let (payee, matched) = match linked {
                Some(p) => (p, PayeeMatch::Known),
                None => match suggest_payee(&link_name, &payees) {
                    Some(p) => (p.clone(), PayeeMatch::Suggested),
                    None => (String::new(), PayeeMatch::New),
                },
            };
            let category_id = if payee.is_empty() { None } else { only_category(&self.conn, &payee)? };
            out.lines.push(ImportLine { date: r.date, bank_name: r.bank_name, link_name, amount_cents: r.amount_cents, payee, matched, category_id });
        }
        Ok(out)
    }

    /// The category to fill when Chris picks `payee` for a line (see `only_category`).
    pub fn payee_category(&self, payee: &str) -> Result<Option<i64>> {
        only_category(&self.conn, payee)
    }

    /// Adds the lines as uncleared entries, links each bank name to its payee and records the lines as imported.
    /// One undo step. Every line needs a payee and a category.
    pub fn add_statement(&mut self, account_id: i64, lines: &[ImportLine]) -> Result<u32> {
        if lines.iter().any(|l| l.payee.trim().is_empty() || l.category_id.is_none()) {
            return invalid("Every line needs a payee and a category.");
        }
        self.mutate("Import Statement", |t| {
            for l in lines {
                let payee = l.payee.trim().to_string();
                add_in(
                    t,
                    &TxnInput {
                        account_id,
                        date: l.date,
                        chk_no: String::new(),
                        payee: payee.clone(),
                        memo: String::new(),
                        cleared: Cleared::None,
                        splits: vec![SplitInput { category_id: l.category_id, transfer_account_id: None, amount_cents: l.amount_cents, memo: String::new() }],
                    },
                )?;
                link(t, &l.link_name, &payee)?;
                t.insert(
                    "statement_imports",
                    "INSERT INTO statement_imports (account_id, date, bank_name, amount_cents) VALUES (?1, ?2, ?3, ?4)",
                    params![account_id, l.date, l.bank_name, l.amount_cents],
                )?;
            }
            Ok(lines.len() as u32)
        })
    }

    /// The bank names linked to a payee, for Manage > Payees.
    pub fn payee_bank_names(&self, payee_id: i64) -> Result<Vec<String>> {
        let mut st = self.conn.prepare("SELECT bank_name FROM payee_links WHERE payee_id = ?1 ORDER BY bank_name")?;
        let v = st.query_map([payee_id], |r| r.get(0))?.collect::<rusqlite::Result<_>>()?;
        Ok(v)
    }

    /// Forgets one bank name's link; the next statement asks again.
    pub fn remove_bank_name(&mut self, bank_name: &str) -> Result<()> {
        self.mutate("Remove Bank Name", |t| {
            let id: Option<i64> = t.conn().query_row("SELECT id FROM payee_links WHERE bank_name = ?1", [bank_name], |r| r.get(0)).optional()?;
            match id {
                Some(id) => t.change("payee_links", id, "DELETE FROM payee_links WHERE id = ?1", [id]),
                None => Ok(()),
            }
        })
    }
}

/// Saves (or moves) `bank_name`'s link to the memorized payee `payee`. One bank name, one payee.
fn link(t: &mut Tx, bank_name: &str, payee: &str) -> Result<()> {
    let Some(payee_id) = t.conn().query_row("SELECT id FROM payees WHERE name = ?1", [payee], |r| r.get::<_, i64>(0)).optional()? else {
        return Ok(());
    };
    let existing: Option<(i64, i64)> =
        t.conn().query_row("SELECT id, payee_id FROM payee_links WHERE bank_name = ?1", [bank_name], |r| Ok((r.get(0)?, r.get(1)?))).optional()?;
    match existing {
        Some((_, p)) if p == payee_id => Ok(()),
        Some((id, _)) => t.change("payee_links", id, "UPDATE payee_links SET payee_id = ?2 WHERE id = ?1", params![id, payee_id]),
        None => t.insert("payee_links", "INSERT INTO payee_links (bank_name, payee_id) VALUES (?1, ?2)", params![bank_name, payee_id]).map(|_| ()),
    }
}

/// Before a payee row goes: drop its links (`into` None) or move them to the payee it was merged into.
pub(crate) fn relink(t: &mut Tx, from: i64, into: Option<i64>) -> Result<()> {
    for id in crate::ledger::ids(t.conn(), "SELECT id FROM payee_links WHERE payee_id = ?1", [from])? {
        match into {
            Some(to) => t.change("payee_links", id, "UPDATE payee_links SET payee_id = ?2 WHERE id = ?1", params![id, to])?,
            None => t.change("payee_links", id, "DELETE FROM payee_links WHERE id = ?1", [id])?,
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn tidies_bank_names() {
        let t = |s: &str| tidy_bank_name(s.into());
        assert_eq!(t("AplPay TST* CORNER CAFESPRINGFIELD       IL"), "CORNER CAFESPRINGFIELD");
        assert_eq!(t("SHOP               SMALLTOWN              MI"), "SHOP SMALLTOWN");
        assert_eq!(t("DD *DOORDASH PIZZAPLASAN FRANCISCO       CA"), "DOORDASH PIZZAPLASAN FRANCISCO");
        assert_eq!(t("SQ *FARM STAND"), "FARM STAND");
        assert_eq!(t("BIG MARKET NA  PA"), "BIG MARKET NA");
        assert_eq!(t("PARKING STATE OF MI KIOSK"), "PARKING STATE OF MI KIOSK", "a state in the middle stays");
        assert_eq!(t("FOO BAR MI"), "FOO BAR MI", "single space: not Amex's state column");
    }

    #[test]
    fn suggests_whole_word_payees_longest_first() {
        let p: Vec<String> = ["Paddle", "Pad", "Al", "Door", "Apple Store", "Apple"].map(String::from).into();
        assert_eq!(suggest_payee("PADDLE.NET* DASTORIA", &p).map(|s| s.as_str()), Some("Paddle"));
        assert_eq!(suggest_payee("APPLE STORE NYC", &p).map(|s| s.as_str()), Some("Apple Store"));
        assert_eq!(suggest_payee("DOORDASH TACOS", &p), None, "Door is not a whole word there");
        assert_eq!(suggest_payee("AL FRESCO", &p), None, "too short to trust");
    }

    #[test]
    fn reads_quoted_fields() {
        assert_eq!(fields(r#"10/01/2026,"ACME, INC ""WEST""",5.00"#), ["10/01/2026", r#"ACME, INC "WEST""#, "5.00"]);
    }
}
