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

#[test]
fn editing_a_split_payees_amount_keeps_its_split_mark() {
    let dir = tempfile::tempdir().unwrap();
    let mut l = Ledger::create(dir.path().join("t.ldg")).unwrap();
    let chk = l.create_account("Checking", AccountKind::Checking).unwrap();
    let food = l.create_category(None, "Food", false, "").unwrap();
    l.add_transaction(&TxnInput {
        account_id: chk,
        date: NaiveDate::from_ymd_opt(2026, 11, 1).unwrap(),
        chk_no: String::new(),
        payee: "Big Market".into(),
        memo: String::new(),
        cleared: Cleared::None,
        splits: vec![SplitInput { amount_cents: -100, ..Default::default() }, SplitInput { amount_cents: -200, category_id: Some(food), ..Default::default() }],
    })
    .unwrap();
    let p = l.payee_defaults("Big Market").unwrap().unwrap();
    assert!(p.is_split);
    l.edit_payee(p.id, p.amount_cents, None, None).unwrap(); // Save with nothing changed
    assert!(l.payee_defaults("Big Market").unwrap().unwrap().is_split);
    l.edit_payee(p.id, Some(-500), Some(food), None).unwrap();
    assert!(!l.payee_defaults("Big Market").unwrap().unwrap().is_split);
}
