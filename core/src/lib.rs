//! Ledger core: money rules, file format, QIF import and backups.
pub mod backup;
pub mod categories;
pub mod dashboard;
pub mod ffi;
pub mod import;
pub mod ledger;
pub mod money;
pub mod payees;
pub mod qif;
pub mod reconcile;
pub mod register;
pub mod reports;
pub mod schedules;
pub mod search;
pub mod statement;
pub mod text;

pub use ledger::{Error, Ledger, LedgerError, Result, Tx};
pub use money::Money;
pub use register::*;

uniffi::setup_scaffolding!();

// Dates cross the bindings as "YYYY-MM-DD" strings.
use chrono::NaiveDate;
uniffi::custom_type!(NaiveDate, String, {
    remote,
    try_lift: |s| Ok(s.parse()?),
    lower: |d| d.to_string(),
});
