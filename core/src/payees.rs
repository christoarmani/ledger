//! Memorized payees (filled in by step 9b).

use crate::ledger::{Result, Tx};

/// Save hook: memorizes the transaction's payee. Empty until step 9b.
pub(crate) fn memorize(_t: &mut Tx, _txn_id: i64) -> Result<()> {
    Ok(())
}
