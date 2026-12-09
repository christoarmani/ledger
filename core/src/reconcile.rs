//! Reconcile (details, tick, Finish Later, Cancel, Done) and Update Balance.
//!
//! Cancel design: the session row stores the ids of transactions ticked during the session (`ticks_json`), and the
//! negated ids of ones that were already c and got unticked, so Cancel can put exactly those back. Each tick is its own undo op;
//! Done is one undo op.

use crate::ledger::{ids, invalid, Error, Ledger, Result, Tx};
use crate::register::{add_in, delete_in, edit_in, load_txn, set_cleared_in, AccountKind, Cleared, SplitInput, Txn, TxnInput, REGISTER_ORDER};
use crate::schedules::{advance, Frequency};
use chrono::{Datelike, NaiveDate};
use rusqlite::{params, OptionalExtension};
use std::collections::HashSet;

/// A service charge or interest line entered with the statement details. `amount_cents` is positive.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct StatementLine {
    pub amount_cents: i64,
    pub date: NaiveDate,
    pub category_id: Option<i64>,
}

/// The payees of the entries made from the statement details.
const SERVICE_CHARGE: &str = "Service Charge";
const INTEREST: &str = "Interest Earned";
const INTEREST_CHARGED: &str = "Interest Charged";

/// A credit card's interest is a charge (Chris, N2): its payee and sign; other accounts' interest is money in.
fn interest_kind(kind: AccountKind) -> (&'static str, i64) {
    if kind == AccountKind::Credit { (INTEREST_CHARGED, -1) } else { (INTEREST, 1) }
}

/// The categories last used for interest and service charges.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct StatementCategories {
    pub interest: Option<i64>,
    pub service_charge: Option<i64>,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct ReconcileSession {
    pub account_id: i64,
    pub statement_date: NaiveDate,
    pub prior_balance_cents: i64,
    pub ending_balance_cents: i64,
    /// The entries added with the statement details, as they are now. None if there isn't one, or it was deleted or voided.
    pub service_charge: Option<StatementLine>,
    pub interest: Option<StatementLine>,
    /// Those entries' ids, so the reconcile window can keep them out of Edit and Delete.
    pub service_charge_txn_id: Option<i64>,
    pub interest_txn_id: Option<i64>,
}

#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct ReconcileStatus {
    pub cleared_balance_cents: i64,
    pub ending_balance_cents: i64,
    /// ending - cleared. Done is clean when this is 0.
    pub difference_cents: i64,
}

/// (session, service charge txn, interest txn, ticked ids)
type SessionRow = (ReconcileSession, Option<i64>, Option<i64>, Vec<i64>);

fn session_in(c: &rusqlite::Connection, account: i64) -> Result<Option<SessionRow>> {
    let row: Option<SessionRow> = c
        .query_row(
            "SELECT statement_date, prior_balance, ending_balance, service_charge_txn_id, interest_txn_id, ticks_json FROM reconcile_sessions WHERE account_id = ?1",
            [account],
            |r| {
                Ok((
                    ReconcileSession {
                        account_id: account,
                        statement_date: r.get(0)?,
                        prior_balance_cents: r.get(1)?,
                        ending_balance_cents: r.get(2)?,
                        service_charge: None,
                        interest: None,
                        service_charge_txn_id: r.get(3)?,
                        interest_txn_id: r.get(4)?,
                    },
                    r.get(3)?,
                    r.get(4)?,
                    serde_json::from_str(&r.get::<_, String>(5)?).unwrap_or_default(),
                ))
            },
        )
        .optional()?;
    let Some((mut s, sc, int, ticks)) = row else { return Ok(None) };
    s.service_charge = line_of(c, sc)?;
    s.interest = line_of(c, int)?;
    Ok(Some((s, sc, int, ticks)))
}

/// A service charge or interest entry as a statement line.
fn line_of(c: &rusqlite::Connection, txn: Option<i64>) -> Result<Option<StatementLine>> {
    let Some(id) = txn else { return Ok(None) };
    match load_txn(c, id) {
        Ok(x) if x.is_void || x.amount_cents == 0 => Ok(None),
        Ok(x) => Ok(Some(StatementLine {
            amount_cents: x.amount_cents.abs(),
            date: x.date,
            category_id: if x.splits.len() == 1 { x.splits[0].category_id } else { None },
        })),
        Err(Error::NotFound) => Ok(None),
        Err(e) => Err(e),
    }
}

fn reconciled_sum(c: &rusqlite::Connection, account: i64) -> Result<i64> {
    crate::register::balance(c, "AND t.cleared = 'reconciled'", [account])
}

fn statement_txn(t: &mut Tx, account: i64, line: &StatementLine, payee: &str, sign: i64) -> Result<i64> {
    add_in(
        t,
        &TxnInput {
            account_id: account,
            date: line.date,
            chk_no: String::new(),
            payee: payee.into(),
            memo: String::new(),
            cleared: Cleared::Cleared,
            splits: vec![SplitInput { category_id: line.category_id, amount_cents: sign * line.amount_cents.abs(), ..Default::default() }],
        },
    )
}

/// Makes a service charge or interest entry match `new` and returns its id. An unchanged line leaves the entry alone,
/// so anything else changed on it in the register is kept.
fn update_statement_txn(t: &mut Tx, account: i64, id: Option<i64>, new: Option<&StatementLine>, payee: &str, sign: i64) -> Result<Option<i64>> {
    let old = line_of(t.conn(), id)?;
    if old.as_ref() == new {
        return Ok(id);
    }
    let (Some(id), Some(_)) = (id, &old) else {
        return new.map(|l| statement_txn(t, account, l, payee, sign)).transpose();
    };
    let Some(line) = new else {
        delete_in(t, id, true)?;
        return Ok(None);
    };
    let x = load_txn(t.conn(), id)?;
    if x.splits.len() != 1 || x.splits[0].transfer_account_id.is_some() {
        return invalid(format!("The {payee} entry is now split or a transfer. Change it in the register."));
    }
    let split = SplitInput { category_id: line.category_id, amount_cents: sign * line.amount_cents.abs(), memo: x.splits[0].memo.clone(), ..Default::default() };
    let input = TxnInput { account_id: x.account_id, date: line.date, chk_no: x.chk_no, payee: x.payee, memo: x.memo, cleared: x.cleared, splits: vec![split] };
    edit_in(t, id, &input, true)?;
    Ok(Some(id))
}

fn month_end(d: NaiveDate) -> bool {
    d.succ_opt().is_some_and(|n| n.day() == 1)
}

/// Kept in settings so the file version doesn't change. Not undone with the reconcile: it is only a suggestion.
fn statement_day_key(account: i64) -> String {
    format!("reconcile.statement_day.{account}")
}

impl Ledger {
    /// The statement date to start from: a month after the last one, on the account's statement day (a 30th stays the
    /// 30th after February; a month-end stays a month-end). Before the first reconcile it is the latest month-end for
    /// checking and savings, and today for cash and credit cards.
    pub fn suggested_statement_date(&self, account: i64, today: NaiveDate) -> Result<NaiveDate> {
        let a = self.account(account)?;
        let day = self.setting(&statement_day_key(account))?.and_then(|d| d.parse().ok());
        Ok(match (a.last_reconciled_on, a.kind) {
            (Some(last), _) => advance(last, Frequency::Monthly, day.unwrap_or(if month_end(last) { 31 } else { last.day() })),
            (None, AccountKind::Cash | AccountKind::Credit) => today,
            (None, _) if month_end(today) => today,
            (None, _) => today.with_day(1).and_then(|d| d.pred_opt()).unwrap_or(today),
        })
    }

    /// The categories to start from: this account's latest interest and service charge entries, else any account's.
    /// Split entries and hidden categories don't count.
    pub fn statement_categories(&self, account: i64) -> Result<StatementCategories> {
        let last = |payee: &str| -> Result<Option<i64>> {
            Ok(self
                .conn
                .query_row(
                    "SELECT s.category_id FROM transactions t JOIN splits s ON s.transaction_id = t.id JOIN categories c ON c.id = s.category_id
                     WHERE t.payee = ?2 COLLATE NOCASE AND c.hidden = 0 AND (SELECT count(*) FROM splits WHERE transaction_id = t.id) = 1
                     ORDER BY t.account_id = ?1 DESC, t.date DESC, t.id DESC LIMIT 1",
                    params![account, payee],
                    |r| r.get(0),
                )
                .optional()?)
        };
        let (interest, _) = interest_kind(self.account(account)?.kind);
        Ok(StatementCategories { interest: last(interest)?, service_charge: last(SERVICE_CHARGE)? })
    }

    /// Step 1 of reconcile. `prior` defaults to the sum of reconciled entries.
    pub fn start_reconcile(
        &mut self,
        account: i64,
        statement_date: NaiveDate,
        prior: Option<i64>,
        ending: i64,
        service_charge: Option<StatementLine>,
        interest: Option<StatementLine>,
    ) -> Result<()> {
        let (int_payee, int_sign) = interest_kind(self.account(account)?.kind);
        self.mutate("Start Reconcile", |t| {
            if session_in(t.conn(), account)?.is_some() {
                return invalid("A reconcile is already in progress for this account");
            }
            let prior = match prior {
                Some(p) => p,
                None => reconciled_sum(t.conn(), account)?,
            };
            let sc = service_charge.as_ref().map(|l| statement_txn(t, account, l, SERVICE_CHARGE, -1)).transpose()?;
            let int = interest.as_ref().map(|l| statement_txn(t, account, l, int_payee, int_sign)).transpose()?;
            t.insert(
                "reconcile_sessions",
                "INSERT INTO reconcile_sessions (account_id, statement_date, prior_balance, ending_balance, service_charge_txn_id, interest_txn_id) VALUES (?1, ?2, ?3, ?4, ?5, ?6)",
                params![account, statement_date, prior, ending, sc, int],
            )?;
            Ok(())
        })
    }

    /// The statement's prior balance minus the total of reconciled entries. Not 0 means an old entry changed.
    pub fn opening_difference(&self, account: i64, prior: i64) -> Result<i64> {
        Ok(prior - reconciled_sum(&self.conn, account)?)
    }

    /// Makes the reconciled total match the statement's prior balance with one reconciled
    /// "Opening Balance Adjustment", dated the last reconcile (else `date`). Returns the amount; 0 adds nothing.
    pub fn add_opening_adjustment(&mut self, account: i64, prior: i64, date: NaiveDate) -> Result<i64> {
        let diff = self.opening_difference(account, prior)?;
        if diff == 0 {
            return Ok(0);
        }
        self.mutate("Add Opening Adjustment", |t| {
            let last: Option<NaiveDate> = t.conn().query_row("SELECT last_reconciled_on FROM accounts WHERE id = ?1", [account], |r| r.get(0))?;
            let id = add_in(
                t,
                &TxnInput {
                    account_id: account,
                    date: last.unwrap_or(date),
                    chk_no: String::new(),
                    payee: "Opening Balance Adjustment".into(),
                    memo: String::new(),
                    cleared: Cleared::Cleared,
                    splits: vec![SplitInput { amount_cents: diff, ..Default::default() }],
                },
            )?;
            set_cleared_in(t, id, Cleared::Reconciled)
        })?;
        Ok(diff)
    }

    /// Changes the statement details of an open reconcile. Ticks are kept. One undo op.
    pub fn update_reconcile(
        &mut self,
        account: i64,
        statement_date: NaiveDate,
        prior: Option<i64>,
        ending: i64,
        service_charge: Option<StatementLine>,
        interest: Option<StatementLine>,
    ) -> Result<()> {
        let (int_payee, int_sign) = interest_kind(self.account(account)?.kind);
        self.mutate("Edit Statement", |t| {
            let (_, sc, int, _) = session_in(t.conn(), account)?.ok_or(Error::NotFound)?;
            let prior = match prior {
                Some(p) => p,
                None => reconciled_sum(t.conn(), account)?,
            };
            let sc = update_statement_txn(t, account, sc, service_charge.as_ref(), SERVICE_CHARGE, -1)?;
            let int = update_statement_txn(t, account, int, interest.as_ref(), int_payee, int_sign)?;
            t.change(
                "reconcile_sessions",
                account,
                "UPDATE reconcile_sessions SET statement_date = ?2, prior_balance = ?3, ending_balance = ?4, service_charge_txn_id = ?5, interest_txn_id = ?6 WHERE account_id = ?1",
                params![account, statement_date, prior, ending, sc, int],
            )
        })
    }

    /// The open (or Finish Later) session for an account.
    pub fn reconcile_session(&self, account: i64) -> Result<Option<ReconcileSession>> {
        Ok(session_in(&self.conn, account)?.map(|s| s.0))
    }

    /// Every entry not yet reconciled and not dated after the statement (ticked ones always), in register order. The app splits them into Payments / Deposits by sign.
    pub fn reconcile_items(&self, account: i64) -> Result<Vec<Txn>> {
        // Entries dated after the statement aren't on it, unless already ticked (Chris, 2026-12-05).
        let (s, ..) = session_in(&self.conn, account)?.ok_or(Error::NotFound)?;
        let mut st = self.conn.prepare(&format!("SELECT t.id FROM transactions t WHERE t.account_id = ?1 AND t.cleared <> 'reconciled' AND (t.date <= ?2 OR t.cleared = 'cleared') ORDER BY {REGISTER_ORDER}"))?;
        let ids: Vec<i64> = st.query_map(params![account, s.statement_date], |r| r.get(0))?.collect::<rusqlite::Result<_>>()?;
        ids.into_iter().map(|id| load_txn(&self.conn, id)).collect()
    }

    /// Tick / untick one entry during a reconcile.
    pub fn toggle_cleared(&mut self, txn: i64) -> Result<()> {
        self.mutate("Tick Entry", |t| {
            let x = load_txn(t.conn(), txn)?;
            let next = match x.cleared {
                Cleared::None => Cleared::Cleared,
                Cleared::Cleared => Cleared::None,
                Cleared::Reconciled => return invalid("already reconciled"),
            };
            tick(t, x.account_id, txn, next)
        })
    }

    /// Mark All: ticks every unreconciled entry dated on or before the statement date.
    pub fn mark_all(&mut self, account: i64) -> Result<()> {
        self.mutate("Mark All Cleared", |t| {
            let (s, _, _, mut ticks) = session_in(t.conn(), account)?.ok_or(Error::NotFound)?;
            let ids = ids(t.conn(), "SELECT id FROM transactions WHERE account_id = ?1 AND cleared = 'none' AND date <= ?2", params![account, s.statement_date])?;
            // As tick() for each entry, with the tick list written once: one this session unticked is forgotten, the rest recorded.
            let unticked: HashSet<i64> = ticks.iter().filter(|x| **x < 0).map(|x| -x).collect();
            let mut forget = HashSet::new();
            for id in ids {
                set_cleared_in(t, id, Cleared::Cleared)?;
                if unticked.contains(&id) {
                    forget.insert(-id);
                } else {
                    ticks.push(id);
                }
            }
            ticks.retain(|x| !forget.contains(x));
            write_ticks(t, account, &ticks)
        })
    }

    pub fn reconcile_status(&self, account: i64) -> Result<ReconcileStatus> {
        let (s, ..) = session_in(&self.conn, account)?.ok_or(Error::NotFound)?;
        let cleared = self.cleared_balance(account)?;
        Ok(ReconcileStatus { cleared_balance_cents: cleared, ending_balance_cents: s.ending_balance_cents, difference_cents: s.ending_balance_cents - cleared })
    }

    /// Cancel: removes the service charge and interest entries, unticks this session's ticks, ends the session.
    pub fn cancel_reconcile(&mut self, account: i64) -> Result<()> {
        self.mutate("Cancel Reconcile", |t| {
            let (_, sc, int, ticks) = session_in(t.conn(), account)?.ok_or(Error::NotFound)?;
            for id in [sc, int].into_iter().flatten() {
                match delete_in(t, id, true) {
                    Ok(()) | Err(Error::NotFound) => {}
                    Err(e) => return Err(e),
                }
            }
            for tick in ticks {
                // A negative id was c before the session and unticked during it.
                let (id, was, back) = if tick > 0 { (tick, "cleared", Cleared::None) } else { (-tick, "none", Cleared::Cleared) };
                let still: Option<String> = t.conn().query_row("SELECT cleared FROM transactions WHERE id = ?1", [id], |r| r.get(0)).optional()?;
                if still.as_deref() == Some(was) {
                    set_cleared_in(t, id, back)?;
                }
            }
            t.change("reconcile_sessions", account, "DELETE FROM reconcile_sessions WHERE account_id = ?1", [account])
        })
    }

    /// Done. With a non-zero difference, `create_adjustment` must be true (the app offers it first).
    pub fn finish_reconcile(&mut self, account: i64, create_adjustment: bool) -> Result<()> {
        let (diff, old_day) = self.finish_checks(account, create_adjustment)?;
        self.mutate("Reconcile", |t| finish_in(t, account, diff, old_day))
    }

    /// Record Payment after a card's reconcile: finishes it and adds the payment (`transfer_money` from `from` to `to`,
    /// normally the card) as one undo step, so one Undo takes back both.
    #[allow(clippy::too_many_arguments)]
    pub fn finish_reconcile_and_pay(&mut self, account: i64, create_adjustment: bool, from: i64, to: i64, amount_cents: i64, date: NaiveDate, memo: &str) -> Result<i64> {
        let (diff, old_day) = self.finish_checks(account, create_adjustment)?;
        let payee = self.transfer_payee(to, amount_cents)?;
        self.mutate("Record Payment", |t| {
            finish_in(t, account, diff, old_day)?;
            crate::register::transfer_in(t, from, to, amount_cents, date, memo, payee)
        })
    }

    /// The difference to adjust by and the statement day saved before, or an error if Done isn't allowed.
    fn finish_checks(&self, account: i64, create_adjustment: bool) -> Result<(i64, Option<u32>)> {
        let status = self.reconcile_status(account)?;
        if status.difference_cents != 0 && !create_adjustment {
            return invalid("The difference isn’t zero");
        }
        Ok((status.difference_cents, self.setting(&statement_day_key(account))?.and_then(|d| d.parse().ok())))
    }

    /// Update Balance: adds an adjustment entry so the balance on `date` equals `target`. Returns its id,
    /// or None if no adjustment was needed.
    pub fn update_balance(&mut self, account: i64, date: NaiveDate, target: i64) -> Result<Option<i64>> {
        let diff = target - self.balance_as_of(account, date)?;
        if diff == 0 {
            return Ok(None);
        }
        self.mutate("Update Balance", |t| {
            add_in(
                t,
                &TxnInput {
                    account_id: account,
                    date,
                    chk_no: String::new(),
                    payee: "Balance Adjustment".into(),
                    memo: String::new(),
                    cleared: Cleared::None,
                    splits: vec![SplitInput { amount_cents: diff, ..Default::default() }],
                },
            )
            .map(Some)
        })
    }
}

fn finish_in(t: &mut Tx, account: i64, difference_cents: i64, old_day: Option<u32>) -> Result<()> {
    let (s, ..) = session_in(t.conn(), account)?.ok_or(Error::NotFound)?;
    // The statement day to come back to. A 30th that landed on 2/28 keeps 30; choosing a month-end means month-ends.
    let d = s.statement_date;
    let day = if month_end(d) { old_day.filter(|o| *o >= d.day()).unwrap_or(31) } else { d.day() };
    t.tx.execute(
        "INSERT INTO settings (key, value) VALUES (?1, ?2) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
        params![statement_day_key(account), day.to_string()],
    )?;
    if difference_cents != 0 {
        add_in(
            t,
            &TxnInput {
                account_id: account,
                date: s.statement_date,
                chk_no: String::new(),
                payee: "Balance Adjustment".into(),
                memo: String::new(),
                cleared: Cleared::Cleared,
                splits: vec![SplitInput { amount_cents: difference_cents, ..Default::default() }],
            },
        )?;
    }
    let ids = ids(t.conn(), "SELECT id FROM transactions WHERE account_id = ?1 AND cleared = 'cleared'", [account])?;
    for id in ids {
        set_cleared_in(t, id, Cleared::Reconciled)?;
    }
    t.change("accounts", account, "UPDATE accounts SET last_reconciled_on = ?2 WHERE id = ?1", params![account, s.statement_date])?;
    t.change("reconcile_sessions", account, "DELETE FROM reconcile_sessions WHERE account_id = ?1", [account])
}

/// Drops a deleted entry from any open session. SQLite can give its id to the next new entry, and Cancel would then
/// delete or untick that one. It is part of the delete's undo step, so undoing the delete puts it back.
pub(crate) fn forget_txn(t: &mut Tx, txn: i64) -> Result<()> {
    let accounts = ids(
        t.conn(),
        "SELECT account_id FROM reconcile_sessions
             WHERE service_charge_txn_id = ?1 OR interest_txn_id = ?1 OR EXISTS (SELECT 1 FROM json_each(ticks_json) WHERE abs(value) = ?1)",
        [txn],
    )?;
    for a in accounts {
        t.change(
            "reconcile_sessions",
            a,
            "UPDATE reconcile_sessions SET service_charge_txn_id = nullif(service_charge_txn_id, ?2), interest_txn_id = nullif(interest_txn_id, ?2),
                 ticks_json = (SELECT json_group_array(value) FROM json_each(ticks_json) WHERE abs(value) <> ?2)
             WHERE account_id = ?1",
            params![a, txn],
        )?;
    }
    Ok(())
}

/// Sets cleared and, if a session is open, remembers the change for Cancel.
fn tick(t: &mut Tx, account: i64, txn: i64, to: Cleared) -> Result<()> {
    set_cleared_in(t, txn, to)?;
    if let Some((_, _, _, mut ticks)) = session_in(t.conn(), account)? {
        // Ticking back what this session unticked (or the reverse) just forgets it: it is as it was.
        let undone = if to == Cleared::Cleared { -txn } else { txn };
        let before = ticks.len();
        ticks.retain(|x| *x != undone);
        if ticks.len() == before {
            ticks.push(-undone);
        }
        write_ticks(t, account, &ticks)?;
    }
    Ok(())
}

fn write_ticks(t: &mut Tx, account: i64, ticks: &[i64]) -> Result<()> {
    let json = serde_json::to_string(ticks).map_err(|e| Error::Invalid(e.to_string()))?;
    t.change("reconcile_sessions", account, "UPDATE reconcile_sessions SET ticks_json = ?2 WHERE account_id = ?1", params![account, json])
}
