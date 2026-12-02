use chrono::NaiveDate;
use ledger_core::reconcile::StatementLine;
use ledger_core::*;

fn d(day: u32) -> NaiveDate {
    NaiveDate::from_ymd_opt(2026, 10, day).unwrap()
}

fn txn(l: &mut Ledger, acc: i64, day: u32, cents: i64) -> i64 {
    l.add_transaction(&TxnInput {
        account_id: acc,
        date: d(day),
        chk_no: String::new(),
        payee: "P".into(),
        memo: String::new(),
        cleared: Cleared::None,
        splits: vec![SplitInput { amount_cents: cents, ..Default::default() }],
    })
    .unwrap()
}

fn setup() -> (tempfile::TempDir, Ledger, i64) {
    let dir = tempfile::tempdir().unwrap();
    let mut l = Ledger::create(dir.path().join("R.ldg")).unwrap();
    let a = l.create_account("Checking", AccountKind::Checking).unwrap();
    (dir, l, a)
}

#[test]
fn full_reconcile_to_zero_and_undo() {
    let (_d, mut l, a) = setup();
    let t1 = txn(&mut l, a, 1, 100_000);
    let t2 = txn(&mut l, a, 5, -2_500);
    let t3 = txn(&mut l, a, 30, -999); // after the statement
    l.start_reconcile(a, d(20), None, 97_400, Some(StatementLine { amount_cents: 100, date: d(20), category_id: None }), None).unwrap();
    assert_eq!(l.reconcile_items(a).unwrap().len(), 4);
    l.mark_all(a).unwrap();
    assert_eq!(l.transaction(t3).unwrap().cleared, Cleared::None, "post-statement entry not marked");
    let s = l.reconcile_status(a).unwrap();
    assert_eq!((s.cleared_balance_cents, s.difference_cents), (97_400, 0));
    l.finish_reconcile(a, false).unwrap();
    assert_eq!(l.transaction(t1).unwrap().cleared, Cleared::Reconciled);
    assert_eq!(l.transaction(t2).unwrap().cleared, Cleared::Reconciled);
    assert_eq!(l.account(a).unwrap().last_reconciled_on, Some(d(20)));
    assert!(l.reconcile_session(a).unwrap().is_none());
    // Undo the finished reconcile as one op.
    l.undo().unwrap();
    assert_eq!(l.transaction(t1).unwrap().cleared, Cleared::Cleared);
    assert_eq!(l.account(a).unwrap().last_reconciled_on, None);
    assert!(l.reconcile_session(a).unwrap().is_some());
    l.check_consistency().unwrap();
}

#[test]
fn finish_later_and_resume() {
    let (_d, mut l, a) = setup();
    let t1 = txn(&mut l, a, 1, 5_000);
    l.start_reconcile(a, d(20), Some(0), 5_000, None, None).unwrap();
    l.toggle_cleared(t1).unwrap();
    // Finish Later = do nothing; reopening the file resumes.
    let path = l.path().to_path_buf();
    drop(l);
    let mut l = Ledger::open(&path).unwrap();
    let s = l.reconcile_session(a).unwrap().unwrap();
    assert_eq!(s.ending_balance_cents, 5_000);
    assert_eq!(l.reconcile_status(a).unwrap().difference_cents, 0);
    assert!(l.start_reconcile(a, d(21), None, 1, None, None).is_err(), "one session per account");
    l.finish_reconcile(a, false).unwrap();
}

#[test]
fn cancel_cleans_up() {
    let (_d, mut l, a) = setup();
    let pre = txn(&mut l, a, 1, 1_000);
    l.set_cleared(pre, Cleared::Cleared).unwrap(); // ticked before the session: stays
    let t2 = txn(&mut l, a, 2, 2_000);
    l.start_reconcile(
        a,
        d(20),
        None,
        0,
        Some(StatementLine { amount_cents: 500, date: d(20), category_id: None }),
        Some(StatementLine { amount_cents: 7, date: d(20), category_id: None }),
    )
    .unwrap();
    assert_eq!(l.register(a).unwrap().len(), 4);
    l.toggle_cleared(t2).unwrap();
    l.cancel_reconcile(a).unwrap();
    assert_eq!(l.register(a).unwrap().len(), 2, "charge and interest removed");
    assert_eq!(l.transaction(t2).unwrap().cleared, Cleared::None);
    assert_eq!(l.transaction(pre).unwrap().cleared, Cleared::Cleared);
    assert!(l.reconcile_session(a).unwrap().is_none());
    l.check_consistency().unwrap();
}

#[test]
fn adjustment_when_difference() {
    let (_d, mut l, a) = setup();
    let t1 = txn(&mut l, a, 1, 10_000);
    l.start_reconcile(a, d(20), None, 9_950, None, None).unwrap();
    l.toggle_cleared(t1).unwrap();
    assert_eq!(l.reconcile_status(a).unwrap().difference_cents, -50);
    assert!(l.finish_reconcile(a, false).is_err());
    l.finish_reconcile(a, true).unwrap();
    assert_eq!(l.ending_balance(a).unwrap(), 9_950);
    let adj = l.register(a).unwrap().into_iter().find(|r| r.txn.payee == "Balance Adjustment").unwrap();
    assert_eq!(adj.txn.cleared, Cleared::Reconciled);
}

#[test]
fn credit_card_reconcile() {
    let (_d, mut l, _) = setup();
    let card = l.create_account("Visa", AccountKind::Credit).unwrap();
    let c1 = txn(&mut l, card, 3, -4_000); // charge
    let c2 = txn(&mut l, card, 9, 1_000); // payment
    // Statement says 30.00 owed plus a 1.50 fee: ending -31.50.
    l.start_reconcile(card, d(20), None, -3_150, Some(StatementLine { amount_cents: 150, date: d(20), category_id: None }), None).unwrap();
    l.toggle_cleared(c1).unwrap();
    l.toggle_cleared(c2).unwrap();
    assert_eq!(l.reconcile_status(card).unwrap().difference_cents, 0);
    l.finish_reconcile(card, false).unwrap();
    assert_eq!(l.ending_balance(card).unwrap(), -3_150);
}

#[test]
fn update_balance_adds_adjustment() {
    let (_d, mut l, a) = setup();
    txn(&mut l, a, 1, 10_000);
    txn(&mut l, a, 25, -100);
    assert!(l.update_balance(a, d(10), 12_345).unwrap().is_some());
    assert_eq!(l.balance_as_of(a, d(10)).unwrap(), 12_345);
    assert_eq!(l.update_balance(a, d(10), 12_345).unwrap(), None);
    l.undo().unwrap();
    assert_eq!(l.ending_balance(a).unwrap(), 9_900);
}
