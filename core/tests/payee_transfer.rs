use chrono::NaiveDate;
use ledger_core::*;

#[test]
fn payee_remembers_transfer_account() {
    let d = tempfile::tempdir().unwrap();
    let mut l = Ledger::create(d.path().join("T.ldg")).unwrap();
    let chk = l.create_account("Checking", AccountKind::Checking).unwrap();
    let sav = l.create_account("Savings", AccountKind::Savings).unwrap();
    let day = NaiveDate::from_ymd_opt(2026, 11, 1).unwrap();
    l.add_transaction(&TxnInput {
        account_id: chk,
        date: day,
        chk_no: String::new(),
        payee: "From savings".into(),
        memo: String::new(),
        cleared: Cleared::None,
        splits: vec![SplitInput { amount_cents: 2_500, transfer_account_id: Some(sav), ..Default::default() }],
    })
    .unwrap();
    let p = l.payee_defaults("From savings").unwrap().unwrap();
    assert_eq!((p.amount_cents, p.category_id, p.transfer_account_id), (Some(2_500), None, Some(sav)));

    l.edit_payee(p.id, Some(100), None, None).unwrap();
    assert_eq!(l.payee_defaults("From savings").unwrap().unwrap().transfer_account_id, None);
    l.undo().unwrap();
    assert_eq!(l.payee_defaults("From savings").unwrap().unwrap().transfer_account_id, Some(sav), "undo restores it");
    assert!(l.edit_payee(p.id, None, Some(1), Some(sav)).is_err(), "not both");
}
