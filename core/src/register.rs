//! Accounts, transactions, splits, transfers, the register query and the consistency check.
//!
//! Transfer groups: a transaction T and its partners (the transactions holding T's splits' mirrors).
//! If a partner has more than one split, T is the "mirror side" of a split transfer, and the group also
//! holds that partner's other mirrors. Delete and void act on the whole group.

use crate::ledger::{invalid, name_taken, other_capitals, Error, Ledger, Result, Tx};
use chrono::NaiveDate;
use rusqlite::{params, Connection, OptionalExtension};
use std::collections::BTreeSet;

#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum AccountKind {
    Checking,
    Savings,
    Credit,
    Cash,
}

impl AccountKind {
    pub fn as_str(self) -> &'static str {
        match self {
            Self::Checking => "checking",
            Self::Savings => "savings",
            Self::Credit => "credit",
            Self::Cash => "cash",
        }
    }
    pub fn parse(s: &str) -> Result<Self> {
        Ok(match s {
            "checking" => Self::Checking,
            "savings" => Self::Savings,
            "credit" => Self::Credit,
            "cash" => Self::Cash,
            _ => return invalid(format!("bad account kind {s}")),
        })
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default, uniffi::Enum)]
pub enum Cleared {
    #[default]
    None,
    Cleared,
    Reconciled,
}

impl Cleared {
    pub fn as_str(self) -> &'static str {
        match self {
            Self::None => "none",
            Self::Cleared => "cleared",
            Self::Reconciled => "reconciled",
        }
    }
    pub fn parse(s: &str) -> Result<Self> {
        Ok(match s {
            "none" => Self::None,
            "cleared" => Self::Cleared,
            "reconciled" => Self::Reconciled,
            _ => return invalid(format!("bad cleared {s}")),
        })
    }
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct Account {
    pub id: i64,
    pub name: String,
    pub kind: AccountKind,
    pub sort_order: i64,
    pub closed: bool,
    pub last_reconciled_on: Option<NaiveDate>,
}

#[derive(Debug, Clone, PartialEq, Eq, Default, uniffi::Record)]
pub struct SplitInput {
    pub category_id: Option<i64>,
    pub transfer_account_id: Option<i64>,
    pub amount_cents: i64,
    pub memo: String,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct TxnInput {
    pub account_id: i64,
    pub date: NaiveDate,
    pub chk_no: String,
    pub payee: String,
    pub memo: String,
    pub cleared: Cleared,
    pub splits: Vec<SplitInput>,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct Split {
    pub id: i64,
    pub category_id: Option<i64>,
    pub transfer_account_id: Option<i64>,
    pub mirror_split_id: Option<i64>,
    pub amount_cents: i64,
    pub memo: String,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct Txn {
    pub id: i64,
    pub account_id: i64,
    pub date: NaiveDate,
    pub chk_no: String,
    pub payee: String,
    pub memo: String,
    pub cleared: Cleared,
    pub is_void: bool,
    pub amount_cents: i64,
    pub splits: Vec<Split>,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct RegisterRow {
    pub txn: Txn,
    pub balance_cents: i64,
}

/// One register row as drawn: line 1 and line 2, with the category already named ("Auto:Fuel", "[Savings]", "--Split--").
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct RegisterLine {
    pub id: i64,
    pub date: NaiveDate,
    pub chk_no: String,
    pub payee: String,
    pub memo: String,
    pub cleared: Cleared,
    pub is_void: bool,
    pub amount_cents: i64,
    pub balance_cents: i64,
    pub category: String,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct ConsistencyReport {
    /// Transfer splits with no mirror (imported sides whose partner wasn't found). Reported, not a failure.
    pub unmatched_transfers: i64,
}

/// SQL ORDER BY for register order: date, then numeric check numbers in number order, then text, then id.
pub(crate) const REGISTER_ORDER: &str = "t.date, \
    CASE WHEN t.chk_no <> '' AND t.chk_no NOT GLOB '*[^0-9]*' THEN 0 ELSE 1 END, \
    CASE WHEN t.chk_no <> '' AND t.chk_no NOT GLOB '*[^0-9]*' THEN CAST(t.chk_no AS INTEGER) END, \
    t.chk_no, t.id";

pub(crate) fn load_txn(c: &Connection, id: i64) -> Result<Txn> {
    let mut t = c
        .query_row(
            "SELECT id, account_id, date, chk_no, payee, memo, cleared, void FROM transactions WHERE id = ?1",
            [id],
            |r| {
                Ok(Txn {
                    id: r.get(0)?,
                    account_id: r.get(1)?,
                    date: r.get(2)?,
                    chk_no: r.get(3)?,
                    payee: r.get(4)?,
                    memo: r.get(5)?,
                    cleared: Cleared::None,
                    is_void: r.get(7)?,
                    amount_cents: 0,
                    splits: vec![],
                })
                .map(|t| (t, r.get::<_, String>(6)))
            },
        )
        .optional()?
        .map(|(t, c)| c.map(|c| (t, c)))
        .transpose()?
        .ok_or(Error::EntryDeleted)
        .and_then(|(mut t, c)| {
            t.cleared = Cleared::parse(&c)?;
            Ok(t)
        })?;
    t.splits = load_splits(c, id)?;
    t.amount_cents = t.splits.iter().map(|s| s.amount_cents).sum();
    Ok(t)
}

/// The sum of an account's entries; `and` narrows them ("AND t.cleared <> 'none'"). `p` starts with the account id.
pub(crate) fn balance(c: &Connection, and: &str, p: impl rusqlite::Params) -> Result<i64> {
    let sql = format!("SELECT ifnull(sum(s.amount_cents), 0) FROM splits s JOIN transactions t ON t.id = s.transaction_id WHERE t.account_id = ?1 {and}");
    Ok(c.prepare_cached(&sql)?.query_row(p, |r| r.get(0))?)
}

fn load_splits(c: &Connection, txn_id: i64) -> Result<Vec<Split>> {
    let mut st = c.prepare_cached(
        "SELECT id, category_id, transfer_account_id, mirror_split_id, amount_cents, memo FROM splits WHERE transaction_id = ?1 ORDER BY id",
    )?;
    let rows = st.query_map([txn_id], |r| {
        Ok(Split {
            id: r.get(0)?,
            category_id: r.get(1)?,
            transfer_account_id: r.get(2)?,
            mirror_split_id: r.get(3)?,
            amount_cents: r.get(4)?,
            memo: r.get(5)?,
        })
    })?;
    Ok(rows.collect::<rusqlite::Result<_>>()?)
}

fn txn_of_split(c: &Connection, split_id: i64) -> Result<i64> {
    Ok(c.query_row("SELECT transaction_id FROM splits WHERE id = ?1", [split_id], |r| r.get(0))?)
}

/// The partner transaction of T when T is the single-split mirror side of a multi-split transaction.
fn split_source_of(c: &Connection, t: &Txn) -> Result<Option<Txn>> {
    if t.splits.len() != 1 {
        return Ok(None);
    }
    let Some(m) = t.splits[0].mirror_split_id else { return Ok(None) };
    let p = load_txn(c, txn_of_split(c, m)?)?;
    Ok((p.splits.len() > 1).then_some(p))
}

/// One side of a split transfer isn't changed on its own: that would change the whole entry in the other account.
fn refuse_split_side<T>(src: &Txn) -> Result<T> {
    invalid(format!("This is part of a split transfer. Edit it from the split in the other account (entry dated {}).", src.date))
}

/// Every transaction in T's transfer group (T included).
fn group(c: &Connection, t: &Txn) -> Result<Vec<Txn>> {
    let root = match split_source_of(c, t)? {
        Some(src) => src,
        None => t.clone(),
    };
    let mut ids = BTreeSet::from([root.id]);
    for s in &root.splits {
        if let Some(m) = s.mirror_split_id {
            ids.insert(txn_of_split(c, m)?);
        }
    }
    ids.into_iter().map(|id| load_txn(c, id)).collect()
}

fn guard(group: &[Txn], allow_reconciled: bool) -> Result<()> {
    if !allow_reconciled && group.iter().any(|t| t.cleared == Cleared::Reconciled) {
        return Err(Error::Reconciled);
    }
    Ok(())
}

fn account_exists(c: &Connection, id: i64) -> Result<()> {
    let ok: bool = c.query_row("SELECT EXISTS(SELECT 1 FROM accounts WHERE id = ?1)", [id], |r| r.get(0))?;
    if ok {
        Ok(())
    } else {
        invalid(format!("no account {id}"))
    }
}

pub(crate) fn validate(c: &Connection, input: &TxnInput) -> Result<()> {
    account_exists(c, input.account_id)?;
    if input.splits.is_empty() {
        return invalid("a transaction needs at least one split");
    }
    for s in &input.splits {
        if s.amount_cents.unsigned_abs() > crate::money::MAX_CENTS as u64 {
            return invalid("That amount is too large.");
        }
        if s.category_id.is_some() && s.transfer_account_id.is_some() {
            return invalid("a split can’t have both a category and a transfer");
        }
        if let Some(a) = s.transfer_account_id {
            if a == input.account_id {
                return invalid("a transfer can’t go to its own account");
            }
            account_exists(c, a)?;
        }
    }
    Ok(())
}

/// Deletes a transaction row and its split rows (no mirror handling).
fn delete_rows(t: &mut Tx, txn: &Txn) -> Result<()> {
    for s in &txn.splits {
        t.change("splits", s.id, "DELETE FROM splits WHERE id = ?1", [s.id])?;
    }
    t.change("transactions", txn.id, "DELETE FROM transactions WHERE id = ?1", [txn.id])?;
    crate::reconcile::forget_txn(t, txn.id)
}

fn insert_split(t: &mut Tx, txn_id: i64, s: &SplitInput, mirror: Option<i64>) -> Result<i64> {
    t.insert(
        "splits",
        "INSERT INTO splits (transaction_id, category_id, transfer_account_id, mirror_split_id, amount_cents, memo) VALUES (?1, ?2, ?3, ?4, ?5, ?6)",
        params![txn_id, s.category_id, s.transfer_account_id, mirror, s.amount_cents, s.memo],
    )
}

fn set_mirror(t: &mut Tx, split_id: i64, mirror: Option<i64>) -> Result<()> {
    t.change("splits", split_id, "UPDATE splits SET mirror_split_id = ?2 WHERE id = ?1", params![split_id, mirror])
}

/// Brings every mirror of `src` in line with it: date, payee, chk #, memo, void, negated amount.
fn sync_mirrors(t: &mut Tx, src_id: i64) -> Result<()> {
    let src = load_txn(t.conn(), src_id)?;
    let multi = src.splits.len() > 1;
    for s in &src.splits {
        let Some(m) = s.mirror_split_id else { continue };
        let mt = txn_of_split(t.conn(), m)?;
        let memo = if multi { &s.memo } else { &src.memo };
        t.change(
            "transactions",
            mt,
            "UPDATE transactions SET date = ?2, payee = ?3, chk_no = ?4, memo = ?5, void = ?6 WHERE id = ?1",
            params![mt, src.date, src.payee, src.chk_no, memo, src.is_void],
        )?;
        let void_orig: Option<i64> = t.conn().query_row(
            "SELECT void_original_cents FROM splits WHERE id = ?1",
            [s.id],
            |r| r.get(0),
        )?;
        t.change(
            "splits",
            m,
            "UPDATE splits SET amount_cents = ?2, memo = ?3, void_original_cents = ?4, transfer_account_id = ?5 WHERE id = ?1",
            params![m, -s.amount_cents, s.memo, void_orig.map(|v| -v), src.account_id],
        )?;
    }
    Ok(())
}

/// Creates the mirror transaction for split `split_id` of `src` and links both ways.
fn create_mirror(t: &mut Tx, src: &Txn, s: &SplitInput, split_id: i64, multi: bool) -> Result<i64> {
    let target = s.transfer_account_id.expect("transfer split");
    let memo = if multi { &s.memo } else { &src.memo };
    let mt = t.insert(
        "transactions",
        "INSERT INTO transactions (account_id, date, chk_no, payee, memo, cleared, void) VALUES (?1, ?2, ?3, ?4, ?5, 'none', ?6)",
        params![target, src.date, src.chk_no, src.payee, memo, src.is_void],
    )?;
    let mirror_input = SplitInput { category_id: None, transfer_account_id: Some(src.account_id), amount_cents: -s.amount_cents, memo: s.memo.clone() };
    let ms = insert_split(t, mt, &mirror_input, Some(split_id))?;
    set_mirror(t, split_id, Some(ms))?;
    Ok(mt)
}

/// Transfer Money's entry: `amount_cents` (positive) from `from` to `to`, with the payee `transfer_payee` gave.
pub(crate) fn transfer_in(t: &mut Tx, from: i64, to: i64, amount_cents: i64, date: NaiveDate, memo: &str, payee: String) -> Result<i64> {
    add_in(t, &TxnInput {
        account_id: from,
        date,
        chk_no: "TXFR".into(),
        payee,
        memo: memo.into(),
        cleared: Cleared::None,
        splits: vec![SplitInput { transfer_account_id: Some(to), amount_cents: -amount_cents, ..Default::default() }],
    })
}

/// A one-line entry with no check number or memo: an adjustment, a statement charge, an imported line.
pub(crate) fn add_one_line(t: &mut Tx, account_id: i64, date: NaiveDate, payee: &str, cleared: Cleared, split: SplitInput) -> Result<i64> {
    add_in(t, &TxnInput { account_id, date, chk_no: String::new(), payee: payee.into(), memo: String::new(), cleared, splits: vec![split] })
}

/// Adds a transaction (and its transfer mirrors) inside an open write.
pub(crate) fn add_in(t: &mut Tx, input: &TxnInput) -> Result<i64> {
    validate(t.conn(), input)?;
    let id = t.insert(
        "transactions",
        "INSERT INTO transactions (account_id, date, chk_no, payee, memo, cleared) VALUES (?1, ?2, ?3, ?4, ?5, ?6)",
        params![input.account_id, input.date, input.chk_no, input.payee, input.memo, input.cleared.as_str()],
    )?;
    let src = load_txn(t.conn(), id)?;
    let multi = input.splits.len() > 1;
    for s in &input.splits {
        let sid = insert_split(t, id, s, None)?;
        if s.transfer_account_id.is_some() {
            create_mirror(t, &src, s, sid, multi)?;
        }
    }
    crate::payees::memorize(t, id)?;
    Ok(id)
}

impl Ledger {
    // ---- accounts ----

    pub fn create_account(&mut self, name: &str, kind: AccountKind) -> Result<i64> {
        let name = name.trim().to_string();
        if name.is_empty() {
            return invalid("Enter a name for the account.");
        }
        other_capitals(&self.conn, "SELECT name FROM accounts", [], "an account", &name)?;
        let r = self.mutate("New Account", |t| {
            let order: i64 = t.conn().query_row("SELECT ifnull(max(sort_order), 0) + 1 FROM accounts", [], |r| r.get(0))?;
            t.insert(
                "accounts",
                "INSERT INTO accounts (name, kind, sort_order) VALUES (?1, ?2, ?3)",
                params![name, kind.as_str(), order],
            )
        });
        name_taken(r, "an account", &name)
    }

    pub fn rename_account(&mut self, id: i64, name: &str) -> Result<()> {
        let name = name.trim().to_string();
        if name.is_empty() {
            return invalid("Enter a name for the account.");
        }
        other_capitals(&self.conn, "SELECT name FROM accounts WHERE id <> ?1 AND (SELECT name FROM accounts WHERE id = ?1) <> ?2", params![id, name], "an account", &name)?;
        let r = self.mutate("Rename Account", |t| t.change("accounts", id, "UPDATE accounts SET name = ?2 WHERE id = ?1", params![id, name]));
        name_taken(r, "an account", &name)
    }

    /// One undo step for all of `ids`. The kind decides an account's group in the sidebar and its first suggested statement date.
    pub fn set_account_kind(&mut self, ids: &[i64], kind: AccountKind) -> Result<()> {
        self.mutate("Change Account Type", |t| {
            for id in ids {
                t.change("accounts", *id, "UPDATE accounts SET kind = ?2 WHERE id = ?1", params![id, kind.as_str()])?;
            }
            Ok(())
        })
    }

    /// Sets sidebar order to the order of `ids`.
    pub fn reorder_accounts(&mut self, ids: &[i64]) -> Result<()> {
        self.mutate("Move Accounts", |t| {
            for (i, id) in ids.iter().enumerate() {
                t.change("accounts", *id, "UPDATE accounts SET sort_order = ?2 WHERE id = ?1", params![id, i as i64 + 1])?;
            }
            Ok(())
        })
    }

    pub fn set_account_closed(&mut self, id: i64, closed: bool) -> Result<()> {
        self.mutate(if closed { "Close Account" } else { "Reopen Account" }, |t| t.change("accounts", id, "UPDATE accounts SET closed = ?2 WHERE id = ?1", params![id, closed]))
    }

    pub fn accounts(&self) -> Result<Vec<Account>> {
        let mut st = self.conn.prepare(
            "SELECT id, name, kind, sort_order, closed, last_reconciled_on FROM accounts ORDER BY sort_order, id",
        )?;
        let rows = st.query_map([], |r| {
            Ok((r.get(0)?, r.get(1)?, r.get::<_, String>(2)?, r.get(3)?, r.get(4)?, r.get(5)?))
        })?;
        rows.map(|r| {
            let (id, name, kind, sort_order, closed, last_reconciled_on) = r?;
            Ok(Account { id, name, kind: AccountKind::parse(&kind)?, sort_order, closed, last_reconciled_on })
        })
        .collect()
    }

    pub fn account(&self, id: i64) -> Result<Account> {
        self.accounts()?.into_iter().find(|a| a.id == id).ok_or(Error::NotFound)
    }

    // ---- transactions ----

    pub fn transaction(&self, id: i64) -> Result<Txn> {
        load_txn(&self.conn, id)
    }

    pub fn add_transaction(&mut self, input: &TxnInput) -> Result<i64> {
        self.mutate("New Entry", |t| add_in(t, input))
    }

    /// Replaces a transaction's fields and splits. Transfer mirrors follow.
    pub fn edit_transaction(&mut self, id: i64, input: &TxnInput, allow_reconciled: bool) -> Result<()> {
        self.mutate("Edit Entry", |t| edit_in(t, id, input, allow_reconciled))
    }

    /// Deletes the transaction and its whole transfer group. Refused from one side of a split transfer (Chris, 2026-12-24).
    pub fn delete_transaction(&mut self, id: i64, allow_reconciled: bool) -> Result<()> {
        self.mutate("Delete Entry", |t| {
            if let Some(src) = split_source_of(t.conn(), &load_txn(t.conn(), id)?)? {
                return refuse_split_side(&src);
            }
            delete_in(t, id, allow_reconciled)
        })
    }

    /// Void keeps the entry at 0.00; un-void restores the amounts. Acts on the whole transfer group. Void is refused from
    /// one side of a split transfer, as Delete is.
    pub fn set_void(&mut self, id: i64, void: bool, allow_reconciled: bool) -> Result<()> {
        self.mutate(if void { "Void Entry" } else { "Unvoid Entry" }, |t| {
            let txn = load_txn(t.conn(), id)?;
            if let (true, Some(src)) = (void, split_source_of(t.conn(), &txn)?) {
                return refuse_split_side(&src);
            }
            let g = group(t.conn(), &txn)?;
            guard(&g, allow_reconciled)?;
            for x in &g {
                if x.is_void == void {
                    continue;
                }
                t.change("transactions", x.id, "UPDATE transactions SET void = ?2 WHERE id = ?1", params![x.id, void])?;
                for s in &x.splits {
                    let sql = if void {
                        "UPDATE splits SET void_original_cents = amount_cents, amount_cents = 0 WHERE id = ?1"
                    } else {
                        "UPDATE splits SET amount_cents = ifnull(void_original_cents, 0), void_original_cents = NULL WHERE id = ?1"
                    };
                    t.change("splits", s.id, sql, [s.id])?;
                }
            }
            Ok(())
        })
    }

    /// Sets the Clr column. Not synced to the other side of a transfer.
    pub fn set_cleared(&mut self, id: i64, cleared: Cleared) -> Result<()> {
        self.mutate("Change Clr", |t| set_cleared_in(t, id, cleared))
    }

    /// Transfer Money dialog: moves `amount_cents` (positive) from one account to another.
    pub fn transfer_money(&mut self, from: i64, to: i64, amount_cents: i64, date: NaiveDate, memo: &str) -> Result<i64> {
        let payee = self.transfer_payee(to, amount_cents)?;
        self.mutate("Transfer Money", |t| transfer_in(t, from, to, amount_cents, date, memo, payee))
    }

    /// Checks a transfer's amount and account and gives its payee, "Transfer money".
    pub(crate) fn transfer_payee(&self, to: i64, amount_cents: i64) -> Result<String> {
        if amount_cents <= 0 {
            return invalid("amount must be positive");
        }
        self.account(to)?;
        // The account paid shows in the category column as [Name]; the payee says what it was (Chris, 2026-12-15).
        Ok("Transfer money".to_string())
    }

    // ---- queries ----

    /// The register for one account, in register order, with a running balance.
    pub fn register(&self, account_id: i64) -> Result<Vec<RegisterRow>> {
        let mut st = self.conn.prepare(&format!(
            "SELECT t.id, t.account_id, t.date, t.chk_no, t.payee, t.memo, t.cleared, t.void,
                    s.id, s.category_id, s.transfer_account_id, s.mirror_split_id, s.amount_cents, s.memo
             FROM transactions t JOIN splits s ON s.transaction_id = t.id
             WHERE t.account_id = ?1 ORDER BY {REGISTER_ORDER}, s.id"
        ))?;
        let mut rows = st.query([account_id])?;
        let mut out: Vec<RegisterRow> = Vec::new();
        let mut bal = 0i64;
        while let Some(r) = rows.next()? {
            let tid: i64 = r.get(0)?;
            let split = Split {
                id: r.get(8)?,
                category_id: r.get(9)?,
                transfer_account_id: r.get(10)?,
                mirror_split_id: r.get(11)?,
                amount_cents: r.get(12)?,
                memo: r.get(13)?,
            };
            bal += split.amount_cents;
            match out.last_mut() {
                Some(last) if last.txn.id == tid => {
                    last.txn.amount_cents += split.amount_cents;
                    last.txn.splits.push(split);
                    last.balance_cents = bal;
                }
                _ => out.push(RegisterRow {
                    txn: Txn {
                        id: tid,
                        account_id: r.get(1)?,
                        date: r.get(2)?,
                        chk_no: r.get(3)?,
                        payee: r.get(4)?,
                        memo: r.get(5)?,
                        cleared: Cleared::parse(&r.get::<_, String>(6)?)?,
                        is_void: r.get(7)?,
                        amount_cents: split.amount_cents,
                        splits: vec![split],
                    },
                    balance_cents: bal,
                }),
            }
        }
        Ok(out)
    }

    /// Names a transaction's category the way the register does: "Auto:Fuel", "[Savings]", "--Split--", or "".
    pub(crate) fn category_labels(&self) -> Result<impl Fn(&[Split]) -> String> {
        let mut names = std::collections::HashMap::new();
        let mut transfers = std::collections::HashMap::new();
        for c in self.categories("", crate::categories::CategoryFilter::All)? {
            if c.kind == "transfer" { transfers.insert(c.id, c.full_name) } else { names.insert(c.id, c.full_name) };
        }
        Ok(move |splits: &[Split]| match splits {
            [s] => match (s.transfer_account_id, s.category_id) {
                (Some(a), _) => transfers.get(&a).cloned().unwrap_or_else(|| "[?]".into()),
                (None, Some(c)) => names.get(&c).cloned().unwrap_or_default(),
                _ => String::new(),
            },
            [] => String::new(),
            _ => "--Split--".into(),
        })
    }

    /// The register as flat display rows: what the apps draw, without split lines (about 5x faster to cross the
    /// bindings than `register`). Fetch `transaction(id)` for the row being edited.
    pub fn register_lines(&self, account_id: i64) -> Result<Vec<RegisterLine>> {
        let label = self.category_labels()?;
        Ok(self.register(account_id)?
            .into_iter()
            .map(|r| {
                let t = r.txn;
                let category = label(&t.splits);
                RegisterLine {
                    id: t.id, date: t.date, chk_no: t.chk_no, payee: t.payee, memo: t.memo, cleared: t.cleared,
                    is_void: t.is_void, amount_cents: t.amount_cents, balance_cents: r.balance_cents, category,
                }
            })
            .collect())
    }

    /// Ending balance: every entry, post-dated ones included.
    pub fn ending_balance(&self, account_id: i64) -> Result<i64> {
        balance(&self.conn, "", [account_id])
    }

    /// The sidebar's Net Worth: every open account's ending balance added up (credit cards count against it).
    /// Closed accounts never count, shown or not (Chris, N6).
    pub fn net_worth(&self) -> Result<i64> {
        Ok(self.conn.query_row(
            "SELECT ifnull(sum(s.amount_cents), 0) FROM splits s JOIN transactions t ON t.id = s.transaction_id
             JOIN accounts a ON a.id = t.account_id WHERE a.closed = 0",
            [],
            |r| r.get(0),
        )?)
    }

    /// Balance of entries dated on or before `date`.
    pub fn balance_as_of(&self, account_id: i64, date: NaiveDate) -> Result<i64> {
        balance(&self.conn, "AND t.date <= ?2", params![account_id, date])
    }

    /// Cleared + reconciled entries.
    pub fn cleared_balance(&self, account_id: i64) -> Result<i64> {
        balance(&self.conn, "AND t.cleared <> 'none'", [account_id])
    }

    /// Highest numeric Chk # in the account plus one. Non-numeric values (TXFR, EFT) are ignored.
    pub fn next_check_number(&self, account_id: i64) -> Result<Option<String>> {
        let max: Option<i64> = self.conn.query_row(
            "SELECT max(CAST(chk_no AS INTEGER)) FROM transactions WHERE account_id = ?1 AND chk_no <> '' AND chk_no NOT GLOB '*[^0-9]*' AND length(chk_no) < 18",
            [account_id],
            |r| r.get(0),
        )?;
        Ok(max.map(|m| (m + 1).to_string()))
    }

    /// Fails with a list of problems; unmatched imported transfer sides are only counted.
    pub fn check_consistency(&self) -> Result<ConsistencyReport> {
        let c = &self.conn;
        let mut problems = Vec::new();
        let mut count = |sql: &str, what: &str| -> Result<()> {
            let n: i64 = c.query_row(sql, [], |r| r.get(0))?;
            if n > 0 {
                problems.push(format!("{n} {what}"));
            }
            Ok(())
        };
        count("SELECT count(*) FROM transactions t WHERE NOT EXISTS (SELECT 1 FROM splits s WHERE s.transaction_id = t.id)", "transactions without splits")?;
        count("SELECT count(*) FROM splits a LEFT JOIN splits b ON b.id = a.mirror_split_id WHERE a.mirror_split_id IS NOT NULL AND (b.id IS NULL OR b.mirror_split_id IS NOT a.id)", "one-way mirrors")?;
        count("SELECT count(*) FROM splits a JOIN splits b ON b.id = a.mirror_split_id WHERE a.amount_cents <> -b.amount_cents", "mirrors with unequal amounts")?;
        count(
            "SELECT count(*) FROM splits a JOIN splits b ON b.id = a.mirror_split_id
             JOIN transactions ta ON ta.id = a.transaction_id JOIN transactions tb ON tb.id = b.transaction_id
             WHERE ta.void <> tb.void OR ta.date <> tb.date OR a.transfer_account_id IS NOT tb.account_id",
            "mirrors out of sync (void, date or account)",
        )?;
        // A mirror side is one whole, unsplit transaction: of each linked pair, at least one side is unsplit.
        count(
            "SELECT count(*) FROM splits a JOIN splits b ON b.id = a.mirror_split_id
             WHERE (SELECT count(*) FROM splits WHERE transaction_id = a.transaction_id) > 1
               AND (SELECT count(*) FROM splits WHERE transaction_id = b.transaction_id) > 1",
            "mirrors where both sides are split",
        )?;
        count("SELECT count(*) FROM splits s JOIN transactions t ON t.id = s.transaction_id WHERE t.void = 1 AND s.amount_cents <> 0", "void transactions with amounts")?;
        count("SELECT count(*) FROM splits WHERE mirror_split_id IS NOT NULL AND transfer_account_id IS NULL", "mirrors without a transfer account")?;
        if !problems.is_empty() {
            return invalid(format!("consistency check failed: {}", problems.join("; ")));
        }
        let unmatched = c.query_row(
            "SELECT count(*) FROM splits WHERE transfer_account_id IS NOT NULL AND mirror_split_id IS NULL",
            [],
            |r| r.get(0),
        )?;
        Ok(ConsistencyReport { unmatched_transfers: unmatched })
    }
}

pub(crate) fn delete_in(t: &mut Tx, id: i64, allow_reconciled: bool) -> Result<()> {
    let txn = load_txn(t.conn(), id)?;
    let g = group(t.conn(), &txn)?;
    guard(&g, allow_reconciled)?;
    for x in &g {
        delete_rows(t, x)?;
    }
    Ok(())
}

pub(crate) fn set_cleared_in(t: &mut Tx, id: i64, cleared: Cleared) -> Result<()> {
    t.change("transactions", id, "UPDATE transactions SET cleared = ?2 WHERE id = ?1", params![id, cleared.as_str()])
}

pub(crate) fn edit_in(t: &mut Tx, id: i64, input: &TxnInput, allow_reconciled: bool) -> Result<()> {
    let old = load_txn(t.conn(), id)?;
    validate(t.conn(), input)?;
    if old.is_void {
        return invalid("un-void this entry before editing it");
    }
    let new_total: i64 = input.splits.iter().map(|s| s.amount_cents).sum();
    let guarded_change = new_total != old.amount_cents
        || input.date != old.date
        || input.account_id != old.account_id
        || input.splits.len() != old.splits.len()
        || input.splits.iter().zip(&old.splits).any(|(n, o)| n.amount_cents != o.amount_cents)
        // A row left open in the register while Reconcile finished would take its entry out of Reconciled unasked.
        || (old.cleared == Cleared::Reconciled && input.cleared != Cleared::Reconciled);
    if guarded_change {
        guard(&group(t.conn(), &old)?, allow_reconciled)?;
    }

    // Mirror side of a split transfer: only its own fields change; the source line follows.
    if let Some(src) = split_source_of(t.conn(), &old)? {
        let s = &input.splits[..];
        if s.len() != 1 || s[0].transfer_account_id != Some(src.account_id) || input.account_id != old.account_id {
            return refuse_split_side(&src);
        }
        let mine = old.splits[0].id;
        let src_split = old.splits[0].mirror_split_id.expect("mirror");
        t.change(
            "transactions",
            id,
            "UPDATE transactions SET chk_no = ?2, payee = ?3, memo = ?4, cleared = ?5, date = ?6 WHERE id = ?1",
            params![id, input.chk_no, input.payee, input.memo, input.cleared.as_str(), input.date],
        )?;
        t.change("splits", mine, "UPDATE splits SET amount_cents = ?2, memo = ?3 WHERE id = ?1", params![mine, s[0].amount_cents, s[0].memo])?;
        t.change("splits", src_split, "UPDATE splits SET amount_cents = ?2, memo = ?3 WHERE id = ?1", params![src_split, -s[0].amount_cents, input.memo])?;
        // Shared fields go to the source and from there to all its mirrors.
        t.change(
            "transactions",
            src.id,
            "UPDATE transactions SET date = ?2, payee = ?3, chk_no = ?4 WHERE id = ?1",
            params![src.id, input.date, input.payee, input.chk_no],
        )?;
        sync_mirrors(t, src.id)?;
        crate::payees::memorize(t, id)?;
        return Ok(());
    }

    t.change(
        "transactions",
        id,
        "UPDATE transactions SET account_id = ?2, date = ?3, chk_no = ?4, payee = ?5, memo = ?6, cleared = ?7 WHERE id = ?1",
        params![id, input.account_id, input.date, input.chk_no, input.payee, input.memo, input.cleared.as_str()],
    )?;
    // Old transfer splits, to be reused (same target account, in order) so mirrors keep their own cleared state.
    let mut old_transfers: Vec<&Split> = old.splits.iter().filter(|s| s.transfer_account_id.is_some()).collect();
    for s in &old.splits {
        if let Some(m) = s.mirror_split_id {
            set_mirror(t, m, None)?;
        }
        t.change("splits", s.id, "DELETE FROM splits WHERE id = ?1", [s.id])?;
    }
    let src = load_txn(t.conn(), id)?;
    let multi = input.splits.len() > 1;
    for s in &input.splits {
        let reuse = s
            .transfer_account_id
            .and_then(|a| old_transfers.iter().position(|o| o.transfer_account_id == Some(a)))
            .map(|i| old_transfers.remove(i));
        match reuse {
            Some(o) => {
                let sid = insert_split(t, id, s, None)?;
                if let Some(m) = o.mirror_split_id {
                    // Lines can swap amounts with the same total, so the other side's own amount decides.
                    if o.amount_cents != s.amount_cents {
                        guard(&[load_txn(t.conn(), txn_of_split(t.conn(), m)?)?], allow_reconciled)?;
                    }
                    set_mirror(t, m, Some(sid))?;
                    set_mirror(t, sid, Some(m))?;
                }
            }
            None => {
                let sid = insert_split(t, id, s, None)?;
                if s.transfer_account_id.is_some() {
                    create_mirror(t, &src, s, sid, multi)?;
                }
            }
        }
    }
    for o in old_transfers {
        if let Some(m) = o.mirror_split_id {
            let mt = load_txn(t.conn(), txn_of_split(t.conn(), m)?)?;
            // The line now points elsewhere, so its other side goes. Refusing here rolls the whole edit back.
            guard(std::slice::from_ref(&mt), allow_reconciled)?;
            delete_rows(t, &mt)?;
        }
    }
    sync_mirrors(t, id)?;
    crate::payees::memorize(t, id)?;
    Ok(())
}
