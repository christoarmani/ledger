//! The only bindings surface (Swift via UniFFI, C# via uniffi-bindgen-cs).

#[derive(uniffi::Record)]
pub struct Money {
    pub cents: i64,
}

#[derive(uniffi::Record)]
pub struct SpikeRow {
    pub id: i64,
    pub payee: String,
    pub memo: Option<String>,
}

#[derive(Debug, thiserror::Error, uniffi::Error)]
pub enum SpikeError {
    #[error("not found: {id}")]
    NotFound { id: i64 },
}

/// The core's money parser ("1,234.56", "(12.00)", "-5") for the apps' amount fields: cents, or None if not money.
#[uniffi::export]
pub fn parse_money(text: String) -> Option<i64> {
    crate::Money::parse(&text).map(|m| m.0)
}

#[uniffi::export]
pub fn core_version() -> String {
    env!("CARGO_PKG_VERSION").to_string()
}

#[derive(uniffi::Object, Default)]
pub struct Spike;

#[uniffi::export]
impl Spike {
    #[uniffi::constructor]
    pub fn new() -> Self {
        Spike
    }
    pub fn balance(&self) -> Money {
        Money { cents: -114_548 }
    }
    pub fn fail(&self, id: i64) -> Result<Money, SpikeError> {
        Err(SpikeError::NotFound { id })
    }
    pub fn row(&self, with_memo: bool) -> SpikeRow {
        SpikeRow { id: 1, payee: "Café Example".into(), memo: with_memo.then(|| "a memo".into()) }
    }
    pub fn rows(&self, n: u32) -> Vec<SpikeRow> {
        (0..n as i64)
            .map(|id| SpikeRow { id, payee: format!("Payee {id}"), memo: (id % 2 == 0).then(|| "m".into()) })
            .collect()
    }
}

// ---------------------------------------------------------------------------------------------
// The real API (step 10). One `LedgerFile` object per open .ldg file. Dates are "YYYY-MM-DD".
// Calls are serialized by a mutex: the apps call from one thread at a time anyway.

use crate::categories::{CategoryFilter, CategoryRow};
use crate::import::ImportReport;
use crate::payees::Payee;
use crate::reconcile::{ReconcileSession, ReconcileStatus, StatementCategories, StatementLine};
use crate::schedules::{MonthSchedules, Schedule, ScheduleInput};
use crate::search::SearchHit;
use crate::{Account, AccountKind, Cleared, ConsistencyReport, Error, Ledger, RegisterRow, Txn, TxnInput};
use crate::backup::BackupStatus;
use chrono::NaiveDate;
use std::path::Path;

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
use std::sync::{Mutex, MutexGuard};

#[derive(uniffi::Record)]
pub struct RegisterPosition {
    pub account_id: i64,
    pub row: i64,
}

#[derive(uniffi::Record)]
pub struct ImportResult {
    pub file: std::sync::Arc<LedgerFile>,
    pub report: ImportReport,
}

#[derive(uniffi::Object)]
pub struct LedgerFile(Mutex<Ledger>);

impl LedgerFile {
    fn l(&self) -> MutexGuard<'_, Ledger> {
        self.0.lock().unwrap_or_else(|e| e.into_inner())
    }
}

/// Imports a Quicken QIF export into a new file at `out_path`. `details_path` gets the private detail list.
#[uniffi::export]
pub fn import_qif(qif_path: String, out_path: String, details_path: Option<String>, today: NaiveDate) -> Result<ImportResult, Error> {
    let (l, report) = crate::import::import_qif(Path::new(&qif_path), Path::new(&out_path), details_path.as_deref().map(Path::new), today)?;
    Ok(ImportResult { file: std::sync::Arc::new(LedgerFile(Mutex::new(l))), report })
}

#[uniffi::export]
impl LedgerFile {
    #[uniffi::constructor]
    pub fn create(path: String) -> Result<Self, Error> {
        Ok(LedgerFile(Mutex::new(Ledger::create(path)?)))
    }
    #[uniffi::constructor]
    pub fn open(path: String) -> Result<Self, Error> {
        Ok(LedgerFile(Mutex::new(Ledger::open(path)?)))
    }

    pub fn path(&self) -> String {
        self.l().path().to_string_lossy().into_owned()
    }
    pub fn undo(&self) -> Result<(), Error> {
        self.l().undo()
    }
    pub fn can_undo(&self) -> Result<bool, Error> {
        self.l().can_undo()
    }
    pub fn setting(&self, key: String) -> Result<Option<String>, Error> {
        self.l().setting(&key)
    }
    pub fn set_setting(&self, key: String, value: Option<String>) -> Result<(), Error> {
        self.l().set_setting(&key, value.as_deref())
    }
    pub fn check_consistency(&self) -> Result<ConsistencyReport, Error> {
        self.l().check_consistency()
    }

    // accounts
    pub fn accounts(&self) -> Result<Vec<Account>, Error> {
        self.l().accounts()
    }
    pub fn create_account(&self, name: String, kind: AccountKind) -> Result<i64, Error> {
        self.l().create_account(&name, kind)
    }
    pub fn rename_account(&self, id: i64, name: String) -> Result<(), Error> {
        self.l().rename_account(id, &name)
    }
    pub fn set_account_kind(&self, ids: Vec<i64>, kind: AccountKind) -> Result<(), Error> {
        self.l().set_account_kind(&ids, kind)
    }
    pub fn reorder_accounts(&self, ids: Vec<i64>) -> Result<(), Error> {
        self.l().reorder_accounts(&ids)
    }
    pub fn set_account_closed(&self, id: i64, closed: bool) -> Result<(), Error> {
        self.l().set_account_closed(id, closed)
    }
    pub fn ending_balance(&self, account_id: i64) -> Result<i64, Error> {
        self.l().ending_balance(account_id)
    }
    pub fn balance_as_of(&self, account_id: i64, date: NaiveDate) -> Result<i64, Error> {
        self.l().balance_as_of(account_id, date)
    }
    pub fn cleared_balance(&self, account_id: i64) -> Result<i64, Error> {
        self.l().cleared_balance(account_id)
    }

    // register
    pub fn register(&self, account_id: i64) -> Result<Vec<RegisterRow>, Error> {
        self.l().register(account_id)
    }
    /// The register as flat display rows: what the apps draw, without split lines (about 5x faster to cross the
    /// bindings than `register`). Fetch `transaction(id)` for the row being edited.
    pub fn register_lines(&self, account_id: i64) -> Result<Vec<RegisterLine>, Error> {
        let l = self.l();
        let mut names = std::collections::HashMap::new();
        let mut transfers = std::collections::HashMap::new();
        for c in l.categories("", CategoryFilter::All)? {
            if c.kind == "transfer" { transfers.insert(c.id, c.full_name) } else { names.insert(c.id, c.full_name) };
        }
        Ok(l.register(account_id)?
            .into_iter()
            .map(|r| {
                let t = r.txn;
                let category = match t.splits.as_slice() {
                    [s] => match (s.transfer_account_id, s.category_id) {
                        (Some(a), _) => transfers.get(&a).cloned().unwrap_or_else(|| "[?]".into()),
                        (None, Some(c)) => names.get(&c).cloned().unwrap_or_default(),
                        _ => String::new(),
                    },
                    [] => String::new(),
                    _ => "--Split--".into(),
                };
                RegisterLine {
                    id: t.id, date: t.date, chk_no: t.chk_no, payee: t.payee, memo: t.memo, cleared: t.cleared,
                    is_void: t.is_void, amount_cents: t.amount_cents, balance_cents: r.balance_cents, category,
                }
            })
            .collect())
    }
    pub fn register_position(&self, txn_id: i64) -> Result<RegisterPosition, Error> {
        let (account_id, row) = self.l().register_position(txn_id)?;
        Ok(RegisterPosition { account_id, row })
    }
    pub fn next_check_number(&self, account_id: i64) -> Result<Option<String>, Error> {
        self.l().next_check_number(account_id)
    }
    pub fn transaction(&self, id: i64) -> Result<Txn, Error> {
        self.l().transaction(id)
    }
    pub fn add_transaction(&self, input: TxnInput) -> Result<i64, Error> {
        self.l().add_transaction(&input)
    }
    pub fn edit_transaction(&self, id: i64, input: TxnInput, allow_reconciled: bool) -> Result<(), Error> {
        self.l().edit_transaction(id, &input, allow_reconciled)
    }
    pub fn delete_transaction(&self, id: i64, allow_reconciled: bool) -> Result<(), Error> {
        self.l().delete_transaction(id, allow_reconciled)
    }
    pub fn set_void(&self, id: i64, is_void: bool, allow_reconciled: bool) -> Result<(), Error> {
        self.l().set_void(id, is_void, allow_reconciled)
    }
    pub fn set_cleared(&self, id: i64, cleared: Cleared) -> Result<(), Error> {
        self.l().set_cleared(id, cleared)
    }
    pub fn transfer_money(&self, from: i64, to: i64, amount_cents: i64, date: NaiveDate, memo: String) -> Result<i64, Error> {
        self.l().transfer_money(from, to, amount_cents, date, &memo)
    }

    // reconcile
    pub fn suggested_statement_date(&self, account_id: i64, today: NaiveDate) -> Result<NaiveDate, Error> {
        self.l().suggested_statement_date(account_id, today)
    }
    pub fn statement_categories(&self, account_id: i64) -> Result<StatementCategories, Error> {
        self.l().statement_categories(account_id)
    }
    pub fn start_reconcile(
        &self,
        account_id: i64,
        statement_date: NaiveDate,
        prior_cents: Option<i64>,
        ending_cents: i64,
        service_charge: Option<StatementLine>,
        interest: Option<StatementLine>,
    ) -> Result<(), Error> {
        self.l().start_reconcile(account_id, statement_date, prior_cents, ending_cents, service_charge, interest)
    }
    pub fn update_reconcile(
        &self,
        account_id: i64,
        statement_date: NaiveDate,
        prior_cents: Option<i64>,
        ending_cents: i64,
        service_charge: Option<StatementLine>,
        interest: Option<StatementLine>,
    ) -> Result<(), Error> {
        self.l().update_reconcile(account_id, statement_date, prior_cents, ending_cents, service_charge, interest)
    }
    pub fn opening_difference(&self, account_id: i64, prior_cents: i64) -> Result<i64, Error> {
        self.l().opening_difference(account_id, prior_cents)
    }
    pub fn add_opening_adjustment(&self, account_id: i64, prior_cents: i64, date: NaiveDate) -> Result<i64, Error> {
        self.l().add_opening_adjustment(account_id, prior_cents, date)
    }
    pub fn reconcile_session(&self, account_id: i64) -> Result<Option<ReconcileSession>, Error> {
        self.l().reconcile_session(account_id)
    }
    pub fn reconcile_items(&self, account_id: i64) -> Result<Vec<Txn>, Error> {
        self.l().reconcile_items(account_id)
    }
    pub fn toggle_cleared(&self, txn_id: i64) -> Result<(), Error> {
        self.l().toggle_cleared(txn_id)
    }
    pub fn mark_all(&self, account_id: i64) -> Result<(), Error> {
        self.l().mark_all(account_id)
    }
    pub fn reconcile_status(&self, account_id: i64) -> Result<ReconcileStatus, Error> {
        self.l().reconcile_status(account_id)
    }
    pub fn cancel_reconcile(&self, account_id: i64) -> Result<(), Error> {
        self.l().cancel_reconcile(account_id)
    }
    pub fn finish_reconcile(&self, account_id: i64, create_adjustment: bool) -> Result<(), Error> {
        self.l().finish_reconcile(account_id, create_adjustment)
    }
    pub fn update_balance(&self, account_id: i64, date: NaiveDate, target_cents: i64) -> Result<Option<i64>, Error> {
        self.l().update_balance(account_id, date, target_cents)
    }

    // schedules
    pub fn schedules(&self) -> Result<Vec<Schedule>, Error> {
        self.l().schedules()
    }
    pub fn create_schedule(&self, input: ScheduleInput) -> Result<i64, Error> {
        self.l().create_schedule(&input)
    }
    pub fn edit_schedule(&self, id: i64, input: ScheduleInput) -> Result<(), Error> {
        self.l().edit_schedule(id, &input)
    }
    pub fn delete_schedule(&self, id: i64) -> Result<(), Error> {
        self.l().delete_schedule(id)
    }
    pub fn run_due_schedules(&self, today: NaiveDate) -> Result<u32, Error> {
        Ok(self.l().run_due_schedules(today)? as u32)
    }
    pub fn schedule_of(&self, txn: i64) -> Result<Option<i64>, Error> {
        self.l().schedule_of(txn)
    }
    pub fn schedule_last_entries(&self, id: i64) -> Result<Vec<Txn>, Error> {
        self.l().schedule_last_entries(id)
    }
    pub fn schedules_this_month(&self, year: i32, month: u32) -> Result<MonthSchedules, Error> {
        self.l().schedules_this_month(year, month)
    }

    // payees
    pub fn payees(&self, search: String) -> Result<Vec<Payee>, Error> {
        self.l().payees(&search)
    }
    pub fn payee_defaults(&self, name: String) -> Result<Option<Payee>, Error> {
        self.l().payee_defaults(&name)
    }
    pub fn edit_payee(&self, id: i64, amount_cents: Option<i64>, category_id: Option<i64>, transfer_account_id: Option<i64>) -> Result<(), Error> {
        self.l().edit_payee(id, amount_cents, category_id, transfer_account_id)
    }
    pub fn delete_payee(&self, id: i64) -> Result<(), Error> {
        self.l().delete_payee(id)
    }
    pub fn merge_payee(&self, id: i64, new_name: String) -> Result<(), Error> {
        self.l().merge_payee(id, &new_name)
    }
    pub fn apply_payee_auto_delete(&self, today: NaiveDate) -> Result<u32, Error> {
        Ok(self.l().apply_payee_auto_delete(today)? as u32)
    }
    pub fn delete_unused_payees(&self, months: u32, today: NaiveDate) -> Result<u32, Error> {
        Ok(self.l().delete_unused_payees(months, today)? as u32)
    }

    // categories
    pub fn categories(&self, search: String, filter: CategoryFilter) -> Result<Vec<CategoryRow>, Error> {
        self.l().categories(&search, filter)
    }
    pub fn create_category(&self, parent_id: Option<i64>, name: String, income: bool, description: String) -> Result<i64, Error> {
        self.l().create_category(parent_id, &name, income, &description)
    }
    pub fn edit_category(&self, id: i64, name: String, income: bool, description: String, hidden: bool) -> Result<(), Error> {
        self.l().edit_category(id, &name, income, &description, hidden)
    }
    pub fn delete_category(&self, id: i64, replacement: Option<i64>) -> Result<(), Error> {
        self.l().delete_category(id, replacement)
    }

    // search and export
    pub fn search(&self, query: String, account_id: Option<i64>) -> Result<Vec<SearchHit>, Error> {
        self.l().search(&query, account_id)
    }
    pub fn export_csv(&self, path: String, account_id: Option<i64>, from: NaiveDate, to: NaiveDate) -> Result<u32, Error> {
        Ok(self.l().export_csv(Path::new(&path), account_id, from, to)? as u32)
    }

    // backup
    pub fn backup_to(&self, path: String) -> Result<(), Error> {
        self.l().backup_to(Path::new(&path))
    }
    pub fn daily_backup_if_due(&self, today: NaiveDate) -> Result<bool, Error> {
        self.l().daily_backup_if_due(today)
    }
    pub fn backup_status(&self, today: NaiveDate) -> Result<BackupStatus, Error> {
        self.l().backup_status(today)
    }
    /// On failure the file stays open as it was.
    pub fn restore(&self, from: String) -> Result<(), Error> {
        self.l().restore(Path::new(&from))
    }
}
