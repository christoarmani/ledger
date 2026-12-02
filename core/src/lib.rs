//! Ledger core: money rules, file format, QIF import and backups.
pub mod backup;
pub mod categories;
pub mod ffi;
pub mod import;
pub mod ledger;
pub mod money;
pub mod payees;
pub mod qif;
pub mod reconcile;
pub mod register;
pub mod schedules;
pub mod search;

pub use ledger::{Error, Ledger, Result, Tx};
pub use money::Money;
pub use register::*;

uniffi::setup_scaffolding!();
