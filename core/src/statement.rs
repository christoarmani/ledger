//! Card statement import (CSV): American Express and Capital One. A preview the app shows line by line, then one
//! undoable Add that enters the lines uncleared, remembers bank name → payee links and which lines came in.

use crate::ledger::{invalid, Ledger, Result, Tx};
use crate::register::{add_one_line, Cleared, SplitInput};
use crate::Money;
use chrono::{Datelike, NaiveDate};
use rusqlite::{params, Connection, OptionalExtension};
use std::collections::HashMap;
use std::path::Path;

/// What card networks put in front of the merchant ("AplPay TST* CORNER CAFE…").
const PREFIXES: &[&str] = &["APLPAY ", "TST* ", "TST*", "DD *", "DD*", "SQ *", "SQ*"];

/// One line of a card statement, from the account's point of view (a charge is negative).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CardRow {
    pub date: NaiveDate,
    /// The file's description with the padding squeezed out ("SHOP SMALLTOWN MI").
    pub bank_name: String,
    /// `tidy_bank_name` of the description as the file wrote it (it needs Amex's padding).
    pub link_name: String,
    pub amount_cents: i64,
    /// A card payment ("MOBILE PAYMENT - THANK YOU", "CAPITAL ONE AUTOPAY PYMT" and their other wordings): Reconcile
    /// handles those, so the import skips them. Refunds are kept.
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
    /// As the statement shows it, for display ("AplPay PADDLE.NET* XYZTOWN NY").
    pub bank_name: String,
    /// The tidied name links are saved under ("PADDLE.NET* XYZTOWN").
    pub link_name: String,
    pub amount_cents: i64,
    pub payee: String,
    pub matched: PayeeMatch,
    /// Filled only when the payee has always used this one category; None means Chris picks.
    pub category_id: Option<i64>,
    /// Which copy of this date, bank name and amount it is in the file (two equal charges on one day are 1 and 2).
    pub occurrence: u32,
    /// An entry in the register not made by an import has this amount and a date at most `NEAR_DAYS` away: probably this
    /// line, typed by hand. The apps leave such a line out unless it is ticked.
    pub in_register: bool,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct StatementPreview {
    pub lines: Vec<ImportLine>,
    pub payments_skipped: u32,
    pub duplicates_skipped: u32,
    /// Another bank's file with Amex's column names writes charges as minus, so every amount would come in backwards.
    /// The app asks "Most lines here are refunds. Import anyway?" before showing the lines (Chris, 2026-12-23).
    pub mostly_refunds: bool,
}

/// Splits CSV text into records of fields, honouring "quoted, fields", "" inside quotes and line breaks inside quotes
/// (Amex's export with extended details has them in its address column). Each record keeps its first line number;
/// blank lines and lines of only commas (left by a spreadsheet) are dropped. A quote still open at the end is an
/// error with the line number its record started on.
fn records(text: &str) -> std::result::Result<Vec<(usize, Vec<String>)>, usize> {
    let (mut out, mut rec, mut cur, mut quoted) = (vec![], vec![], String::new(), false);
    let (mut line, mut start) = (1, 1);
    let mut chars = text.chars().peekable();
    let mut end = |rec: &mut Vec<String>, cur: &mut String, start: usize| {
        rec.push(std::mem::take(cur));
        let r = std::mem::take(rec);
        if !r.iter().all(|f| f.trim().is_empty()) {
            out.push((start, r));
        }
    };
    while let Some(c) = chars.next() {
        match c {
            '"' if quoted && chars.peek() == Some(&'"') => {
                cur.push('"');
                chars.next();
            }
            '"' => quoted = !quoted,
            ',' if !quoted => rec.push(std::mem::take(&mut cur)),
            '\r' if !quoted => {}
            '\n' if !quoted => {
                end(&mut rec, &mut cur, start);
                line += 1;
                start = line;
            }
            c => {
                if c == '\n' {
                    line += 1;
                }
                cur.push(c);
            }
        }
    }
    if quoted {
        return Err(start);
    }
    end(&mut rec, &mut cur, start);
    Ok(out)
}

const NOT_A_STATEMENT: &str = "Ledger reads American Express and Capital One statements saved as CSV. This file isn’t one of those.";

/// Reads an American Express (Date, Description, Amount: charge +) or Capital One (Transaction Date, Description,
/// Debit, Credit) export, recognised by its header line. Other banks' layouts (Transaction Date with Amount, Date
/// with Debit and Credit) are refused: their signs differ, so every amount would come in backwards.
pub fn read_card_csv(text: &str) -> Result<Vec<CardRow>> {
    Ok(read_card_file(text)?.0)
}

/// The rows, and whether most of them are refunds in a file with Amex's columns (see `mostly_refunds`).
fn read_card_file(text: &str) -> Result<(Vec<CardRow>, bool)> {
    let lines = records(text.trim_start_matches('\u{feff}')).or_else(|n| invalid(format!("Line {n} of the statement couldn’t be read.")))?;
    let mut lines = lines.into_iter();
    let not_a_statement = NOT_A_STATEMENT;
    let Some((_, header)) = lines.next() else { return invalid(not_a_statement) };
    let names: Vec<String> = header.iter().map(|h| h.trim().to_lowercase()).collect();
    let col = |n: &str| names.iter().position(|h| h == n);
    let Some(desc) = col("description") else { return invalid(not_a_statement) };
    // (date column, Amex's Amount or Capital One's Debit and Credit)
    let (date, amount, debit_credit) = match (col("date"), col("amount"), col("transaction date"), col("debit"), col("credit")) {
        (Some(d), Some(a), None, None, None) => (d, Some(a), None),
        (None, None, Some(d), Some(dr), Some(cr)) => (d, None, Some((dr, cr))),
        _ => return invalid(not_a_statement),
    };
    let mut out = vec![];
    for (n, f) in lines {
        let bad = || invalid(format!("Line {n} of the statement couldn’t be read."));
        let get = |c: usize| f.get(c).map(|s| s.trim()).unwrap_or("");
        let money = |s: &str| if s.is_empty() { Some(0) } else { Money::parse(s).map(|m| m.0) };
        // A two-digit year ("10/15/26") is refused, as typed dates outside 1900–9999 are (text.rs).
        let Some(d) = NaiveDate::parse_from_str(get(date), "%m/%d/%Y")
            .or_else(|_| NaiveDate::parse_from_str(get(date), "%Y-%m-%d"))
            .ok()
            .filter(|d| (1900..=9999).contains(&d.year()))
        else {
            return bad();
        };
        let cents = match (amount, debit_credit) {
            (Some(a), _) if !get(a).is_empty() => money(get(a)).map(|c| -c),
            (_, Some((dr, cr))) if !(get(dr).is_empty() && get(cr).is_empty()) => money(get(dr)).zip(money(get(cr))).map(|(dr, cr)| cr - dr),
            _ => None,
        };
        let Some(cents) = cents else { return bad() };
        let bank_name = get(desc).split_whitespace().collect::<Vec<_>>().join(" ");
        if bank_name.is_empty() {
            return bad();
        }
        let up = bank_name.to_uppercase();
        // Without the dash only as money in: a store's charge could end that way.
        let is_payment = up.ends_with("PAYMENT - THANK YOU") || (up.ends_with("PAYMENT THANK YOU") && cents > 0) || (up.starts_with("CAPITAL ONE") && up.ends_with("PYMT"));
        out.push(CardRow { date: d, bank_name, link_name: tidy_bank_name(get(desc).to_string()), amount_cents: cents, is_payment });
    }
    // One or two lines are too few to tell by: a month with nothing but a refund is a real statement.
    let (credits, all) = out.iter().filter(|r| !r.is_payment).fold((0, 0), |(c, n), r| (c + usize::from(r.amount_cents > 0), n + 1));
    Ok((out, amount.is_some() && all >= 3 && credits * 2 > all))
}

/// The name a bank name's link is saved under: capitals, padding squeezed, the network prefix (AplPay, TST*, DD *,
/// SQ *) and Amex's padded trailing state dropped. "AplPay TST* CORNER CAFESPRINGFIELD   IL" → "CORNER CAFESPRINGFIELD".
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
/// "PADDLE.NET* XYZTOWN" → Paddle. Names shorter than three letters never match.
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

/// The category to fill for each of `payees`: the one it has always used. Left out when it has used more than one (or
/// none, or a transfer). Uncategorized entries don't count. The keys are ASCII-lowercase, as SQL's `lower` makes them.
/// One read of the entries for all of them: one per statement line took seconds on a long history.
fn only_categories<'a>(c: &Connection, payees: impl Iterator<Item = &'a str>) -> Result<HashMap<String, i64>> {
    let names = serde_json::Value::from_iter(payees.map(|p| p.trim().to_ascii_lowercase())).to_string();
    let mut st = c.prepare_cached(
        "SELECT DISTINCT lower(t.payee), s.category_id FROM transactions t JOIN splits s ON s.transaction_id = t.id
         WHERE lower(t.payee) IN (SELECT value FROM json_each(?1)) AND t.void = 0 AND (s.category_id IS NOT NULL OR s.transfer_account_id IS NOT NULL)",
    )?;
    let mut used: HashMap<String, Vec<Option<i64>>> = HashMap::new();
    for r in st.query_map([names], |r| Ok((r.get(0)?, r.get(1)?)))? {
        let (payee, cat) = r?;
        used.entry(payee).or_default().push(cat);
    }
    Ok(used.into_iter().filter_map(|(p, cats)| if let [Some(cat)] = cats[..] { Some((p, cat)) } else { None }).collect())
}

/// How many days a typed entry's date can be off from the statement's.
const NEAR_DAYS: i64 = 3;

/// Which of `wants` (the dates of statement lines of one amount) have an entry of their own among `entries`, at most
/// NEAR_DAYS off. The entries used leave `entries`. The closest dates are paired first. Where that leaves a line without
/// its entry (four coffees typed on the 1st to the 4th and posted on the 2nd to the 5th), they are paired in date order,
/// which pairs as many as can be. The answer goes by the dates alone, not by the order of the lines.
fn pair(entries: &mut Vec<NaiveDate>, wants: &[NaiveDate]) -> Vec<bool> {
    entries.sort();
    let mut order: Vec<usize> = (0..wants.len()).collect();
    order.sort_by_key(|i| wants[*i]);
    let (mut closest, mut left) = (vec![false; wants.len()], entries.clone());
    for apart in 0..=NEAR_DAYS {
        for &i in &order {
            if closest[i] {
                continue;
            }
            if let Some(p) = left.iter().position(|d| (*d - wants[i]).num_days().abs() == apart) {
                left.remove(p);
                closest[i] = true;
            }
        }
    }
    let (mut in_order, mut rest, mut next) = (vec![false; wants.len()], vec![], 0);
    for &i in &order {
        while next < entries.len() && (wants[i] - entries[next]).num_days() > NEAR_DAYS {
            rest.push(entries[next]);
            next += 1;
        }
        if next < entries.len() && (entries[next] - wants[i]).num_days() <= NEAR_DAYS {
            in_order[i] = true;
            next += 1;
        }
    }
    rest.extend_from_slice(&entries[next..]);
    let count = |v: &[bool]| v.iter().filter(|x| **x).count();
    if count(&in_order) > count(&closest) {
        *entries = rest;
        in_order
    } else {
        *entries = left;
        closest
    }
}

/// The dates of the account's entries near `lines`, by amount, without those that stand for an earlier statement's line:
/// it made its entry, or was left out because of it.
fn free_entries(c: &Connection, account_id: i64, lines: &[&ImportLine]) -> Result<HashMap<i64, Vec<NaiveDate>>> {
    let (Some(first), Some(last)) = (lines.iter().map(|l| l.date).min(), lines.iter().map(|l| l.date).max()) else { return Ok(HashMap::new()) };
    // An entry can stand for a line NEAR_DAYS off. An earlier statement's line that could own such an entry is twice that
    // far off at most, and needs to see every entry it could own itself, or it takes one of these. One more round of
    // both is read, so that an entry right at the edge isn't given to the wrong line.
    let range = |n: i64| {
        let days = chrono::Duration::days(n * NEAR_DAYS);
        (account_id, first.checked_sub_signed(days).unwrap_or(first), last.checked_add_signed(days).unwrap_or(last))
    };
    let mut st = c.prepare(
        "SELECT t.date, sum(s.amount_cents) FROM transactions t JOIN splits s ON s.transaction_id = t.id
         WHERE t.account_id = ?1 AND t.date BETWEEN ?2 AND ?3 AND t.void = 0 GROUP BY t.id",
    )?;
    let mut entries: HashMap<i64, Vec<NaiveDate>> = HashMap::new();
    for r in st.query_map(range(5), |r| Ok((r.get(0)?, r.get(1)?)))? {
        let (date, cents) = r?;
        entries.entry(cents).or_default().push(date);
    }
    let mut st = c.prepare("SELECT date, amount_cents FROM statement_imports WHERE account_id = ?1 AND date BETWEEN ?2 AND ?3")?;
    let mut before: HashMap<i64, Vec<NaiveDate>> = HashMap::new();
    for r in st.query_map(range(4), |r| Ok((r.get(0)?, r.get(1)?)))? {
        let (date, cents) = r?;
        before.entry(cents).or_default().push(date);
    }
    for (cents, dates) in before {
        if let Some(e) = entries.get_mut(&cents) {
            pair(e, &dates);
        }
    }
    Ok(entries)
}

/// Marks the lines already in the register. One entry stands for one line, this statement's or an earlier one's.
fn mark_in_register(c: &Connection, account_id: i64, lines: &mut [ImportLine]) -> Result<()> {
    let mut entries = free_entries(c, account_id, &lines.iter().collect::<Vec<_>>())?;
    let mut by_amount: HashMap<i64, Vec<usize>> = HashMap::new();
    for (i, l) in lines.iter().enumerate() {
        by_amount.entry(l.amount_cents).or_default().push(i);
    }
    for (cents, at) in by_amount {
        let Some(e) = entries.get_mut(&cents) else { continue };
        let dates: Vec<NaiveDate> = at.iter().map(|i| lines[*i].date).collect();
        for (i, found) in at.iter().zip(pair(e, &dates)) {
            lines[*i].in_register = found;
        }
    }
    Ok(())
}

/// Whether the register still agrees with what the Import Statement window showed for `lines`: each line it marked as
/// in the register still has its own entry, and none of the others has got one since.
fn marks_still_hold(c: &Connection, account_id: i64, lines: &[&ImportLine]) -> Result<bool> {
    let entries = free_entries(c, account_id, lines)?;
    let mut by_amount: HashMap<i64, (Vec<NaiveDate>, Vec<NaiveDate>)> = HashMap::new();
    for l in lines {
        let (marked, all) = by_amount.entry(l.amount_cents).or_default();
        all.push(l.date);
        if l.in_register {
            marked.push(l.date);
        }
    }
    Ok(by_amount.into_iter().all(|(cents, (marked, all))| {
        let e = entries.get(&cents).cloned().unwrap_or_default();
        let found = |dates: &[NaiveDate]| pair(&mut e.clone(), dates).into_iter().filter(|x| *x).count();
        found(&marked) == marked.len() && found(&all) == marked.len()
    }))
}

impl Ledger {
    /// Reads a statement file for `account_id` and works out each line's payee and category.
    /// A file that is mostly refunds is refused; an app that asks about it calls `preview_statement_asking`.
    pub fn preview_statement(&self, account_id: i64, path: &Path) -> Result<StatementPreview> {
        let p = self.preview_statement_asking(account_id, path)?;
        if p.mostly_refunds { invalid(NOT_A_STATEMENT) } else { Ok(p) }
    }

    /// `preview_statement` for an app that asks before showing the lines of a file with `mostly_refunds`.
    pub fn preview_statement_asking(&self, account_id: i64, path: &Path) -> Result<StatementPreview> {
        let bytes = std::fs::read(path)?;
        self.preview_statement_text(account_id, &String::from_utf8_lossy(&bytes))
    }

    pub fn preview_statement_text(&self, account_id: i64, text: &str) -> Result<StatementPreview> {
        self.account(account_id)?;
        let (rows, mostly_refunds) = read_card_file(text)?;
        let payees: Vec<String> = self.payees("")?.into_iter().map(|p| p.name).collect();
        let mut seen: HashMap<(NaiveDate, String, i64), i64> = HashMap::new();
        let mut out = StatementPreview { lines: vec![], payments_skipped: 0, duplicates_skipped: 0, mostly_refunds };
        for r in rows {
            if r.is_payment {
                out.payments_skipped += 1;
                continue;
            }
            // A file can hold the same charge twice (two equal purchases on one day): skip only as many as came in before.
            let n = seen.entry((r.date, r.bank_name.clone(), r.amount_cents)).or_default();
            *n += 1;
            if *n <= imported_before(&self.conn, account_id, r.date, r.amount_cents, &r.bank_name)? {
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
            out.lines.push(ImportLine { date: r.date, bank_name: r.bank_name, link_name, amount_cents: r.amount_cents, payee, matched, category_id: None, occurrence: *n as u32, in_register: false });
        }
        let cats = only_categories(&self.conn, out.lines.iter().map(|l| l.payee.as_str()).filter(|p| !p.is_empty()))?;
        for l in &mut out.lines {
            l.category_id = cats.get(&l.payee.trim().to_ascii_lowercase()).copied();
        }
        mark_in_register(&self.conn, account_id, &mut out.lines)?;
        Ok(out)
    }

    /// The category to fill when Chris picks `payee` for a line (see `only_categories`).
    pub fn payee_category(&self, payee: &str) -> Result<Option<i64>> {
        Ok(only_categories(&self.conn, [payee].into_iter())?.into_values().next())
    }

    /// Adds the lines as uncleared entries, links each bank name to its payee and records the lines as imported.
    /// One undo step. Every line needs a payee and a category.
    pub fn add_statement(&mut self, account_id: i64, lines: &[ImportLine]) -> Result<u32> {
        self.add_statement_except(account_id, lines, &[])
    }

    /// The same, and remembers the lines `left_out` because they are in the register already: the next statement skips them,
    /// and the entry typed for one doesn't stand for another charge.
    pub fn add_statement_except(&mut self, account_id: i64, lines: &[ImportLine], left_out: &[ImportLine]) -> Result<u32> {
        if lines.iter().any(|l| l.payee.trim().is_empty() || l.category_id.is_none()) {
            return invalid("Every line needs a payee and a category.");
        }
        self.mutate("Import Statement", |t| {
            for l in lines.iter().chain(left_out) {
                // Added meanwhile (another Import Statement window, an overlapping file): never enter a line twice.
                if imported_before(t.conn(), account_id, l.date, l.amount_cents, &l.bank_name)? >= l.occurrence as i64 {
                    return invalid("Some of these lines were imported meanwhile. Close this window and import the statement again.");
                }
            }
            // An entry typed or deleted meanwhile: a line would come in twice, or be remembered as entered when it isn't.
            if !marks_still_hold(t.conn(), account_id, &lines.iter().chain(left_out).collect::<Vec<_>>())? {
                return invalid("The register changed while this window was open. Close this window and import the statement again.");
            }
            for l in lines {
                // A payee typed in other capitals ("paddle") is the existing one, not a second payee.
                let payee = existing_payee(t.conn(), l.payee.trim())?.unwrap_or_else(|| l.payee.trim().to_string());
                let split = SplitInput { category_id: l.category_id, amount_cents: l.amount_cents, ..Default::default() };
                add_one_line(t, account_id, l.date, &payee, Cleared::None, split)?;
                link(t, &l.link_name, &payee)?;
            }
            for l in lines.iter().chain(left_out) {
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

/// The memorized payee named `name`, matched exactly, else ignoring capitals (accents too), as `payee_defaults` does.
fn existing_payee(c: &Connection, name: &str) -> Result<Option<String>> {
    if c.query_row("SELECT 1 FROM payees WHERE name = ?1", [name], |_| Ok(())).optional()?.is_some() {
        return Ok(Some(name.to_string()));
    }
    let folded = name.to_lowercase();
    let mut st = c.prepare_cached("SELECT name FROM payees")?;
    let names = st.query_map([], |r| r.get::<_, String>(0))?.collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(names.into_iter().find(|n| n.to_lowercase() == folded))
}

/// How many times this line came in from earlier statements.
fn imported_before(c: &rusqlite::Connection, account_id: i64, date: NaiveDate, amount_cents: i64, bank_name: &str) -> Result<i64> {
    Ok(c.query_row(
        "SELECT count(*) FROM statement_imports WHERE account_id = ?1 AND date = ?2 AND amount_cents = ?3 AND bank_name = ?4",
        params![account_id, date, amount_cents, bank_name],
        |x| x.get(0),
    )?)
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
        assert_eq!(suggest_payee("PADDLE.NET* XYZTOWN", &p).map(|s| s.as_str()), Some("Paddle"));
        assert_eq!(suggest_payee("APPLE STORE NYC", &p).map(|s| s.as_str()), Some("Apple Store"));
        assert_eq!(suggest_payee("DOORDASH TACOS", &p), None, "Door is not a whole word there");
        assert_eq!(suggest_payee("AL FRESCO", &p), None, "too short to trust");
    }

    #[test]
    fn reads_quoted_fields_and_line_breaks() {
        let r = records("Date,Description\r\n\n10/01/2026,\"ACME, INC \"\"WEST\"\"\"\n10/02/2026,\"1 MAIN ST\nTOWN\"\n,,\n10/03/2026,X").unwrap();
        let lines: Vec<usize> = r.iter().map(|x| x.0).collect();
        assert_eq!(lines, [1, 3, 4, 7], "line numbers for the error message, a quoted break counted, the commas-only line dropped");
        assert_eq!(r[1].1, ["10/01/2026", r#"ACME, INC "WEST""#]);
        assert_eq!(r[2].1, ["10/02/2026", "1 MAIN ST\nTOWN"]);
        assert_eq!(records("Date,Description\n10/01/2026,X\n10/02/2026,\"OPEN\n10/03/2026,Y"), Err(3), "a quote left open");
    }
}
