//! The bindings surface (Swift via UniFFI, C# via uniffi-bindgen-cs), with the plain functions exported in text.rs,
//! payees.rs and schedules.rs (docs/BINDINGS.md).

/// The core's money parser ("1,234.56", "(12.00)", "-5") for the apps' amount fields: cents, or None if not money.
#[uniffi::export]
pub fn parse_money(text: String) -> Option<i64> {
    crate::Money::parse(&text).map(|m| m.0)
}

/// A Dashboard card's Export as CSV: the rows (the first is the header) with File > Export's quoting and formula guard.
#[uniffi::export]
pub fn write_csv(path: String, rows: Vec<Vec<String>>) -> Result<(), Error> {
    crate::search::write_csv(Path::new(&path), &rows)
}

#[uniffi::export]
pub fn core_version() -> String {
    env!("CARGO_PKG_VERSION").to_string()
}

// ---------------------------------------------------------------------------------------------
// The real API (step 10). One `LedgerFile` object per open .ldg file. Dates are "YYYY-MM-DD".
// Calls are serialized by a mutex: the apps call from one thread at a time anyway.

use crate::categories::{CategoryFilter, CategoryRow};
use crate::dashboard::{BalancePoint, CategorySpend, DashTxn, MonthFlow, PayeeSpend};
use crate::reports::{CategoryReport, ReportColumn, ReportCompare, ReportInterval, ReportTable, SummaryBy, TransactionsBy, TransactionsReport};
use crate::import::ImportReport;
use crate::payees::Payee;
use crate::reconcile::{ReconcileSession, ReconcileStatus, StatementCategories, StatementLine};
use crate::schedules::{MonthSchedules, Schedule, ScheduleInput};
use crate::search::SearchHit;
use crate::statement::{ImportLine, StatementPreview};
use crate::{Account, AccountKind, Cleared, Error, Ledger, RegisterLine, RegisterRow, Txn, TxnInput};
use crate::backup::BackupStatus;
use chrono::NaiveDate;
use std::path::Path;

use std::sync::{Mutex, MutexGuard};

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
    /// What Undo would reverse ("Delete Payee"), for the Edit menu; "" for a change made before file version 4.
    pub fn undo_label(&self) -> Result<Option<String>, Error> {
        self.l().undo_label()
    }
    pub fn setting(&self, key: String) -> Result<Option<String>, Error> {
        self.l().setting(&key)
    }
    pub fn set_setting(&self, key: String, value: Option<String>) -> Result<(), Error> {
        self.l().set_setting(&key, value.as_deref())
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
    // reports (see reports.rs); an empty `accounts` means every account
    pub fn category_report(&self, category_id: i64, from: NaiveDate, to: NaiveDate, accounts: Vec<i64>) -> Result<CategoryReport, Error> {
        self.l().category_report(category_id, from, to, &accounts)
    }
    pub fn all_dates(&self, today: NaiveDate) -> Result<ReportColumn, Error> {
        self.l().all_dates(today)
    }
    pub fn transactions_report(&self, by: TransactionsBy, from: NaiveDate, to: NaiveDate, accounts: Vec<i64>) -> Result<TransactionsReport, Error> {
        self.l().transactions_report(by, from, to, &accounts)
    }
    pub fn summary_report(&self, by: SummaryBy, interval: ReportInterval, from: NaiveDate, to: NaiveDate, accounts: Vec<i64>) -> Result<ReportTable, Error> {
        self.l().summary_report(by, interval, from, to, &accounts)
    }
    pub fn comparison_report(&self, by: SummaryBy, compare: ReportCompare, today: NaiveDate, accounts: Vec<i64>) -> Result<ReportTable, Error> {
        self.l().comparison_report(by, compare, today, &accounts)
    }
    pub fn net_worth_report(&self, interval: ReportInterval, from: NaiveDate, to: NaiveDate, accounts: Vec<i64>) -> Result<ReportTable, Error> {
        self.l().net_worth_report(interval, from, to, &accounts)
    }
    pub fn net_worth(&self) -> Result<i64, Error> {
        self.l().net_worth()
    }

    // register
    pub fn register(&self, account_id: i64) -> Result<Vec<RegisterRow>, Error> {
        self.l().register(account_id)
    }
    /// See `Ledger::register_lines`.
    pub fn register_lines(&self, account_id: i64) -> Result<Vec<RegisterLine>, Error> {
        self.l().register_lines(account_id)
    }
    // dashboard (see dashboard.rs); an empty `accounts` means every account
    pub fn spending_by_category(&self, from: NaiveDate, to: NaiveDate, accounts: Vec<i64>) -> Result<Vec<CategorySpend>, Error> {
        self.l().spending_by_category(from, to, &accounts)
    }
    pub fn income_expense_by_month(&self, from: NaiveDate, to: NaiveDate, accounts: Vec<i64>) -> Result<Vec<MonthFlow>, Error> {
        self.l().income_expense_by_month(from, to, &accounts)
    }
    pub fn income_expense_by_week(&self, from: NaiveDate, to: NaiveDate, accounts: Vec<i64>) -> Result<Vec<MonthFlow>, Error> {
        self.l().income_expense_by_week(from, to, &accounts)
    }
    pub fn balance_history(&self, dates: Vec<NaiveDate>, accounts: Vec<i64>) -> Result<Vec<BalancePoint>, Error> {
        self.l().balance_history(&dates, &accounts)
    }
    pub fn top_payees(&self, from: NaiveDate, to: NaiveDate, accounts: Vec<i64>, limit: u32) -> Result<Vec<PayeeSpend>, Error> {
        self.l().top_payees(from, to, &accounts, limit)
    }
    pub fn payees_total(&self, from: NaiveDate, to: NaiveDate, accounts: Vec<i64>) -> Result<i64, Error> {
        self.l().payees_total(from, to, &accounts)
    }
    pub fn dashboard_transactions(&self, from: NaiveDate, to: NaiveDate, accounts: Vec<i64>, uncategorized_only: bool) -> Result<Vec<DashTxn>, Error> {
        self.l().dashboard_transactions(from, to, &accounts, uncategorized_only)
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
    pub fn unmark_all(&self, account_id: i64) -> Result<(), Error> {
        self.l().unmark_all(account_id)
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
    /// Record Payment after a card's reconcile: Done and the payment as one undo step.
    #[allow(clippy::too_many_arguments)]
    pub fn finish_reconcile_and_pay(&self, account_id: i64, create_adjustment: bool, from: i64, to: i64, amount_cents: i64, date: NaiveDate, memo: String) -> Result<i64, Error> {
        self.l().finish_reconcile_and_pay(account_id, create_adjustment, from, to, amount_cents, date, &memo)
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
    /// What `run_due_schedules` would make when it goes back more than a year, else 0: ask before running it.
    pub fn long_catch_up(&self, today: NaiveDate) -> Result<u64, Error> {
        self.l().long_catch_up(today)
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
    pub fn delete_unused_payees(&self, months: u32, today: NaiveDate) -> Result<u32, Error> {
        Ok(self.l().delete_unused_payees(months, today)? as u32)
    }

    // card statement import (statement.rs)
    pub fn preview_statement(&self, account_id: i64, path: String) -> Result<StatementPreview, Error> {
        self.l().preview_statement(account_id, Path::new(&path))
    }
    /// Also reads a file with `mostly_refunds`: only for an app that asks about it first.
    pub fn preview_statement_asking(&self, account_id: i64, path: String) -> Result<StatementPreview, Error> {
        self.l().preview_statement_asking(account_id, Path::new(&path))
    }
    pub fn payee_category(&self, payee: String) -> Result<Option<i64>, Error> {
        self.l().payee_category(&payee)
    }
    pub fn add_statement(&self, account_id: i64, lines: Vec<ImportLine>) -> Result<u32, Error> {
        self.l().add_statement(account_id, &lines)
    }
    /// `left_out`: the lines not added because they are in the register already.
    pub fn add_statement_except(&self, account_id: i64, lines: Vec<ImportLine>, left_out: Vec<ImportLine>) -> Result<u32, Error> {
        self.l().add_statement_except(account_id, &lines, &left_out)
    }
    pub fn payee_bank_names(&self, payee_id: i64) -> Result<Vec<String>, Error> {
        self.l().payee_bank_names(payee_id)
    }
    pub fn remove_bank_name(&self, bank_name: String) -> Result<(), Error> {
        self.l().remove_bank_name(&bank_name)
    }

    // categories
    pub fn categories(&self, search: String, filter: CategoryFilter) -> Result<Vec<CategoryRow>, Error> {
        self.l().categories(&search, filter)
    }
    pub fn category_in_use(&self, id: i64) -> Result<bool, Error> {
        self.l().category_in_use(id)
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
    /// Back Up Now; also recorded as the last backup.
    pub fn backup_to(&self, path: String) -> Result<(), Error> {
        self.l().backup_now(Path::new(&path))
    }
    pub fn daily_backup_if_due(&self, today: NaiveDate) -> Result<bool, Error> {
        self.l().daily_backup_if_due(today)
    }
    /// The folder already has daily backups of another ledger with this file's name.
    pub fn other_ledger_in(&self, folder: String) -> Result<bool, Error> {
        self.l().other_ledger_in(Path::new(&folder))
    }
    pub fn backup_status(&self, today: NaiveDate) -> Result<BackupStatus, Error> {
        self.l().backup_status(today)
    }
    /// On failure the file stays open as it was.
    pub fn restore(&self, from: String) -> Result<(), Error> {
        self.l().restore(Path::new(&from))
    }
}
