use chrono::NaiveDate;
use ledger_core::*;

struct T {
    l: Ledger,
    _d: tempfile::TempDir,
    chk: i64,
    sav: i64,
    sav2: i64,
    card: i64,
}

impl Drop for T {
    fn drop(&mut self) {
        if !std::thread::panicking() {
            self.l.check_consistency().expect("consistency after test");
        }
    }
}

fn d(m: u32, day: u32) -> NaiveDate {
    NaiveDate::from_ymd_opt(2026, m, day).unwrap()
}

fn setup() -> T {
    let dir = tempfile::tempdir().unwrap();
    let mut l = Ledger::create(dir.path().join("T.ldg")).unwrap();
    let chk = l.create_account("Checking", AccountKind::Checking).unwrap();
    let sav = l.create_account("Savings", AccountKind::Savings).unwrap();
    let sav2 = l.create_account("Vacation", AccountKind::Savings).unwrap();
    let card = l.create_account("Visa", AccountKind::Credit).unwrap();
    T { l, _d: dir, chk, sav, sav2, card }
}

fn simple(account: i64, date: NaiveDate, payee: &str, cents: i64) -> TxnInput {
    TxnInput {
        account_id: account,
        date,
        chk_no: String::new(),
        payee: payee.into(),
        memo: String::new(),
        cleared: Cleared::None,
        splits: vec![SplitInput { amount_cents: cents, ..Default::default() }],
    }
}

fn xfer(from: i64, to: i64, date: NaiveDate, cents: i64) -> TxnInput {
    let mut t = simple(from, date, "Transfer", cents);
    t.splits[0].transfer_account_id = Some(to);
    t
}

fn mirror_txn(l: &Ledger, txn: i64, split_idx: usize) -> Txn {
    let t = l.transaction(txn).unwrap();
    let m = t.splits[split_idx].mirror_split_id.expect("has mirror");
    // The mirror split's transaction is found through the other account's register.
    let acc = t.splits[split_idx].transfer_account_id.unwrap();
    l.register(acc).unwrap().into_iter().map(|r| r.txn).find(|x| x.splits.iter().any(|s| s.id == m)).unwrap()
}

#[test]
fn transfer_creates_mirror_and_edits_sync_both_ways() {
    let mut t = setup();
    let id = t.l.add_transaction(&xfer(t.chk, t.sav, d(1, 5), -10_000)).unwrap();
    assert_eq!(t.l.ending_balance(t.chk).unwrap(), -10_000);
    assert_eq!(t.l.ending_balance(t.sav).unwrap(), 10_000);
    // Edit amount on the source side.
    let mut e = xfer(t.chk, t.sav, d(1, 6), -12_500);
    e.memo = "rent share".into();
    t.l.edit_transaction(id, &e, false).unwrap();
    let m = mirror_txn(&t.l, id, 0);
    assert_eq!((m.amount_cents, m.date, m.memo.as_str()), (12_500, d(1, 6), "rent share"));
    // Edit amount on the mirror side.
    let mut me = xfer(t.sav, t.chk, d(1, 6), 7_000);
    me.memo = "changed".into();
    t.l.edit_transaction(m.id, &me, false).unwrap();
    let src = t.l.transaction(id).unwrap();
    assert_eq!((src.amount_cents, src.memo.as_str()), (-7_000, "changed"));
    assert_eq!(t.l.ending_balance(t.sav).unwrap(), 7_000);
}

#[test]
fn deleting_either_side_deletes_both() {
    let mut t = setup();
    let a = t.l.add_transaction(&xfer(t.chk, t.sav, d(1, 5), -100)).unwrap();
    t.l.delete_transaction(a, false).unwrap();
    assert!(t.l.register(t.sav).unwrap().is_empty());
    let b = t.l.add_transaction(&xfer(t.chk, t.sav, d(1, 5), -100)).unwrap();
    let m = mirror_txn(&t.l, b, 0);
    t.l.delete_transaction(m.id, false).unwrap();
    assert!(t.l.register(t.chk).unwrap().is_empty());
}

#[test]
fn voiding_either_side_voids_both_and_unvoid_restores() {
    let mut t = setup();
    let a = t.l.add_transaction(&xfer(t.chk, t.sav, d(1, 5), -4_200)).unwrap();
    let m = mirror_txn(&t.l, a, 0);
    t.l.set_void(m.id, true, false).unwrap();
    let src = t.l.transaction(a).unwrap();
    assert!(src.is_void && src.amount_cents == 0);
    assert!(t.l.transaction(m.id).unwrap().is_void);
    assert_eq!(t.l.ending_balance(t.sav).unwrap(), 0);
    t.l.check_consistency().unwrap();
    t.l.set_void(a, false, false).unwrap();
    assert_eq!(t.l.ending_balance(t.sav).unwrap(), 4_200);
    assert_eq!(t.l.ending_balance(t.chk).unwrap(), -4_200);
}

#[test]
fn split_with_two_transfer_lines() {
    let mut t = setup();
    let mut input = simple(t.chk, d(1, 20), "Bank", 0);
    input.splits = vec![
        SplitInput { transfer_account_id: Some(t.sav), amount_cents: -10_000, memo: "a".into(), ..Default::default() },
        SplitInput { transfer_account_id: Some(t.sav2), amount_cents: -15_000, memo: "b".into(), ..Default::default() },
        SplitInput { amount_cents: -5_000, ..Default::default() },
    ];
    let id = t.l.add_transaction(&input).unwrap();
    assert_eq!(t.l.ending_balance(t.chk).unwrap(), -30_000);
    assert_eq!(t.l.ending_balance(t.sav).unwrap(), 10_000);
    assert_eq!(t.l.ending_balance(t.sav2).unwrap(), 15_000);
    let m2 = mirror_txn(&t.l, id, 1);
    assert_eq!(m2.memo, "b");
    // Editing the mirror side changes the source line; restructuring it is refused.
    t.l.edit_transaction(m2.id, &xfer(t.sav2, t.chk, d(1, 21), 16_000), false).unwrap();
    let src = t.l.transaction(id).unwrap();
    assert_eq!((src.amount_cents, src.date), (-31_000, d(1, 21)));
    assert_eq!(mirror_txn(&t.l, id, 0).date, d(1, 21));
    assert!(matches!(t.l.edit_transaction(m2.id, &simple(t.sav2, d(1, 21), "x", 1), false), Err(Error::Invalid(_))));
    // Dropping a transfer line from the source deletes its mirror.
    input.splits.remove(0);
    t.l.edit_transaction(id, &input, false).unwrap();
    assert!(t.l.register(t.sav).unwrap().is_empty());
    assert_eq!(t.l.ending_balance(t.sav2).unwrap(), 15_000);
    // Deleting the split deletes the whole group (from the mirror side it is refused, below).
    t.l.delete_transaction(id, false).unwrap();
    assert!(t.l.register(t.sav2).unwrap().is_empty());
}

#[test]
fn cleared_state_does_not_sync() {
    let mut t = setup();
    let a = t.l.add_transaction(&xfer(t.chk, t.sav, d(1, 5), -100)).unwrap();
    t.l.set_cleared(a, Cleared::Cleared).unwrap();
    let m = mirror_txn(&t.l, a, 0);
    assert_eq!(m.cleared, Cleared::None);
    // An amount edit keeps each side's own cleared state.
    let mut e = xfer(t.chk, t.sav, d(1, 5), -200);
    e.cleared = Cleared::Cleared;
    t.l.edit_transaction(a, &e, false).unwrap();
    assert_eq!(mirror_txn(&t.l, a, 0).cleared, Cleared::None);
    assert_eq!(t.l.cleared_balance(t.chk).unwrap(), -200);
    assert_eq!(t.l.cleared_balance(t.sav).unwrap(), 0);
}

#[test]
fn reconciled_guard() {
    let mut t = setup();
    let mut input = simple(t.chk, d(1, 5), "Grocer", -1_000);
    input.cleared = Cleared::Reconciled;
    let id = t.l.add_transaction(&input).unwrap();
    let mut amt = input.clone();
    amt.splits[0].amount_cents = -2_000;
    assert!(matches!(t.l.edit_transaction(id, &amt, false), Err(Error::Reconciled)));
    let mut date = input.clone();
    date.date = d(1, 6);
    assert!(matches!(t.l.edit_transaction(id, &date, false), Err(Error::Reconciled)));
    assert!(matches!(t.l.delete_transaction(id, false), Err(Error::Reconciled)));
    assert!(matches!(t.l.set_void(id, true, false), Err(Error::Reconciled)));
    let mut memo = input.clone();
    memo.memo = "note".into();
    memo.payee = "Grocer Inc".into();
    t.l.edit_transaction(id, &memo, false).unwrap();
    t.l.edit_transaction(id, &amt, true).unwrap();
    assert_eq!(t.l.ending_balance(t.chk).unwrap(), -2_000);
    t.l.set_void(id, true, true).unwrap();
    t.l.delete_transaction(id, true).unwrap();
    // A transfer whose other side is reconciled.
    let a = t.l.add_transaction(&xfer(t.chk, t.sav, d(1, 5), -100)).unwrap();
    let m = mirror_txn(&t.l, a, 0);
    t.l.set_cleared(m.id, Cleared::Reconciled).unwrap();
    assert!(matches!(t.l.edit_transaction(a, &xfer(t.chk, t.sav, d(1, 5), -300), false), Err(Error::Reconciled)));
    assert!(matches!(t.l.delete_transaction(a, false), Err(Error::Reconciled)));
}

#[test]
fn running_balance_and_order() {
    let mut t = setup();
    t.l.add_transaction(&simple(t.chk, d(1, 3), "B", -500)).unwrap();
    t.l.add_transaction(&simple(t.chk, d(1, 1), "Opening", 10_000)).unwrap();
    let mut c100 = simple(t.chk, d(1, 3), "Check 100", -100);
    c100.chk_no = "100".into();
    let mut c99 = simple(t.chk, d(1, 3), "Check 99", -99);
    c99.chk_no = "99".into();
    t.l.add_transaction(&c100).unwrap();
    t.l.add_transaction(&c99).unwrap();
    let r = t.l.register(t.chk).unwrap();
    let payees: Vec<_> = r.iter().map(|x| x.txn.payee.as_str()).collect();
    assert_eq!(payees, ["Opening", "Check 99", "Check 100", "B"]);
    let bals: Vec<_> = r.iter().map(|x| x.balance_cents).collect();
    assert_eq!(bals, [10_000, 9_901, 9_801, 9_301]);
    assert_eq!(t.l.balance_as_of(t.chk, d(1, 2)).unwrap(), 10_000);
}

#[test]
fn credit_card_sign_and_balance() {
    let mut t = setup();
    t.l.add_transaction(&simple(t.card, d(1, 2), "Store", -4_500)).unwrap();
    t.l.add_transaction(&simple(t.card, d(1, 3), "Refund", 500)).unwrap();
    assert_eq!(t.l.ending_balance(t.card).unwrap(), -4_000, "negative = owed");
    let id = t.l.transfer_money(t.chk, t.card, 4_000, d(1, 10), "pay card").unwrap();
    assert_eq!(t.l.transaction(id).unwrap().payee, "Transfer money");
    assert_eq!(t.l.ending_balance(t.card).unwrap(), 0);
    assert_eq!(t.l.ending_balance(t.chk).unwrap(), -4_000);
}

#[test]
fn next_check_number_ignores_text() {
    let mut t = setup();
    assert_eq!(t.l.next_check_number(t.chk).unwrap(), None);
    for no in ["1001", "TXFR", "EFT", "999", "DEP"] {
        let mut x = simple(t.chk, d(1, 2), "p", -1);
        x.chk_no = no.into();
        t.l.add_transaction(&x).unwrap();
    }
    assert_eq!(t.l.next_check_number(t.chk).unwrap().as_deref(), Some("1002"));
}

#[test]
fn undo_every_op_type() {
    let mut t = setup();
    let snapshot = |l: &Ledger| -> Vec<(i64, Vec<RegisterRow>)> {
        l.accounts().unwrap().iter().map(|a| (a.id, l.register(a.id).unwrap())).collect()
    };
    let accounts = |l: &Ledger| l.accounts().unwrap();

    let s0 = snapshot(&t.l);
    let a = t.l.add_transaction(&xfer(t.chk, t.sav, d(1, 5), -100)).unwrap();
    let s1 = snapshot(&t.l);
    t.l.undo().unwrap();
    assert_eq!(snapshot(&t.l), s0, "undo add");
    let _ = a;

    let a = t.l.add_transaction(&xfer(t.chk, t.sav, d(1, 5), -100)).unwrap();
    let s1b = snapshot(&t.l);
    assert_eq!(s1b.len(), s1.len());
    t.l.edit_transaction(a, &xfer(t.chk, t.sav2, d(1, 7), -900), false).unwrap();
    t.l.check_consistency().unwrap();
    t.l.undo().unwrap();
    assert_eq!(snapshot(&t.l), s1b, "undo edit (retarget)");

    t.l.set_void(a, true, false).unwrap();
    t.l.undo().unwrap();
    assert_eq!(snapshot(&t.l), s1b, "undo void");

    t.l.delete_transaction(a, false).unwrap();
    t.l.undo().unwrap();
    assert_eq!(snapshot(&t.l), s1b, "undo delete");

    t.l.set_cleared(a, Cleared::Cleared).unwrap();
    t.l.undo().unwrap();
    assert_eq!(snapshot(&t.l), s1b, "undo cleared");

    t.l.transfer_money(t.sav, t.chk, 50, d(1, 8), "").unwrap();
    t.l.undo().unwrap();
    assert_eq!(snapshot(&t.l), s1b, "undo transfer money");

    let acc0 = accounts(&t.l);
    t.l.rename_account(t.chk, "Main").unwrap();
    t.l.reorder_accounts(&[t.card, t.chk, t.sav, t.sav2]).unwrap();
    t.l.set_account_closed(t.sav2, true).unwrap();
    t.l.undo().unwrap();
    t.l.undo().unwrap();
    t.l.undo().unwrap();
    assert_eq!(accounts(&t.l), acc0, "undo account edits");
    let n = t.l.create_account("New", AccountKind::Cash).unwrap();
    t.l.undo().unwrap();
    assert!(t.l.account(n).is_err(), "undo account create");
}

#[test]
fn account_kind_changes_and_undoes() {
    let mut t = setup();
    let (chk, sav) = (t.chk, t.sav);
    let kinds = |l: &Ledger| [chk, sav].map(|id| l.account(id).unwrap().kind);
    let before = [AccountKind::Checking, AccountKind::Savings];
    assert_eq!(kinds(&t.l), before);
    t.l.set_account_kind(&[chk, sav], AccountKind::Credit).unwrap();
    assert_eq!(kinds(&t.l), [AccountKind::Credit; 2]);
    t.l.undo().unwrap(); // both at once
    assert_eq!(kinds(&t.l), before);
}

#[test]
fn moving_an_entry_to_another_account() {
    let mut t = setup();
    let a = t.l.add_transaction(&simple(t.chk, d(1, 5), "Shop", -1_000)).unwrap();
    t.l.edit_transaction(a, &simple(t.card, d(1, 5), "Shop", -1_000), false).unwrap();
    assert!(t.l.register(t.chk).unwrap().is_empty());
    assert_eq!(t.l.ending_balance(t.card).unwrap(), -1_000);
    // A transfer moved to another account: its other side follows and nothing is left behind.
    let x = t.l.add_transaction(&xfer(t.chk, t.sav, d(1, 6), -2_500)).unwrap();
    t.l.edit_transaction(x, &xfer(t.sav2, t.sav, d(1, 6), -2_500), false).unwrap();
    assert!(t.l.register(t.chk).unwrap().is_empty());
    assert_eq!(t.l.register(t.sav).unwrap().len(), 1);
    assert_eq!((t.l.ending_balance(t.sav2).unwrap(), t.l.ending_balance(t.sav).unwrap()), (-2_500, 2_500));
    assert_eq!(mirror_txn(&t.l, x, 0).splits[0].transfer_account_id, Some(t.sav2));
    t.l.check_consistency().unwrap();
    // A reconciled entry asks first.
    t.l.set_cleared(a, Cleared::Reconciled).unwrap();
    assert!(matches!(t.l.edit_transaction(a, &simple(t.chk, d(1, 5), "Shop", -1_000), false), Err(Error::Reconciled)));
}

#[test]
fn a_transfer_becomes_a_split_and_back() {
    let mut t = setup();
    let id = t.l.add_transaction(&xfer(t.chk, t.sav, d(2, 1), -3_000)).unwrap();
    let mirror = mirror_txn(&t.l, id, 0).id;
    t.l.set_cleared(mirror, Cleared::Cleared).unwrap();
    let mut split = xfer(t.chk, t.sav, d(2, 1), -3_000);
    split.splits.push(SplitInput { amount_cents: -700, ..Default::default() });
    t.l.edit_transaction(id, &split, false).unwrap();
    assert_eq!((t.l.ending_balance(t.chk).unwrap(), t.l.ending_balance(t.sav).unwrap()), (-3_700, 3_000));
    t.l.check_consistency().unwrap();
    t.l.edit_transaction(id, &xfer(t.chk, t.sav, d(2, 1), -3_000), false).unwrap();
    let m = mirror_txn(&t.l, id, 0);
    assert_eq!((m.id, m.cleared), (mirror, Cleared::Cleared), "the other side keeps its own entry and Clr");
    assert_eq!((t.l.ending_balance(t.chk).unwrap(), t.l.ending_balance(t.sav).unwrap()), (-3_000, 3_000));
    t.l.check_consistency().unwrap();
    // Back to a plain entry: the other side goes.
    t.l.edit_transaction(id, &simple(t.chk, d(2, 1), "Shop", -3_000), false).unwrap();
    assert!(t.l.register(t.sav).unwrap().is_empty());
}

#[test]
fn deleting_and_voiding_a_split_transfer_only_from_the_split() {
    let mut t = setup();
    let mut input = simple(t.chk, d(3, 1), "Bank", 0);
    input.splits = vec![
        SplitInput { transfer_account_id: Some(t.sav), amount_cents: -10_000, ..Default::default() },
        SplitInput { transfer_account_id: Some(t.sav2), amount_cents: -15_000, ..Default::default() },
        SplitInput { amount_cents: -5_000, ..Default::default() },
    ];
    let id = t.l.add_transaction(&input).unwrap();
    let side = mirror_txn(&t.l, id, 0).id;
    // From one side it would change the whole entry in the other account (Chris, 2026-12-24). A reconciled one says so
    // too, before any question about Reconciled.
    for cleared in [Cleared::None, Cleared::Reconciled] {
        t.l.set_cleared(side, cleared).unwrap();
        for r in [t.l.set_void(side, true, false), t.l.delete_transaction(side, false), t.l.delete_transaction(side, true)] {
            assert_eq!(r.unwrap_err().to_string(), "This is part of a split transfer. Edit it from the split in the other account (entry dated 2026-03-01).");
        }
        assert_eq!([t.chk, t.sav, t.sav2].map(|a| t.l.ending_balance(a).unwrap()), [-30_000, 10_000, 15_000]);
    }
    t.l.set_cleared(side, Cleared::None).unwrap();
    // From the split itself both work, on every side. Unvoid works from either.
    for unvoid in [id, side] {
        t.l.set_void(id, true, false).unwrap();
        for a in [t.chk, t.sav, t.sav2] {
            assert_eq!(t.l.ending_balance(a).unwrap(), 0);
            assert!(t.l.register(a).unwrap().iter().all(|r| r.txn.is_void));
        }
        t.l.check_consistency().unwrap();
        t.l.set_void(unvoid, false, false).unwrap();
        assert_eq!([t.chk, t.sav, t.sav2].map(|a| t.l.ending_balance(a).unwrap()), [-30_000, 10_000, 15_000]);
    }
    t.l.delete_transaction(id, false).unwrap();
    assert!([t.chk, t.sav, t.sav2].iter().all(|a| t.l.register(*a).unwrap().is_empty()));
    // A plain transfer still goes from either side.
    let plain = t.l.add_transaction(&xfer(t.chk, t.sav, d(3, 2), -500)).unwrap();
    t.l.delete_transaction(mirror_txn(&t.l, plain, 0).id, false).unwrap();
    assert!(t.l.register(t.chk).unwrap().is_empty());
}

#[test]
fn a_deleted_entry_is_said_to_be_deleted() {
    let mut t = setup();
    let id = t.l.add_transaction(&simple(t.chk, d(1, 1), "Shop", -100)).unwrap();
    t.l.delete_transaction(id, false).unwrap();
    for r in [t.l.set_void(id, true, false), t.l.delete_transaction(id, false), t.l.toggle_cleared(id).map(|_| ()), t.l.transaction(id).map(|_| ())] {
        assert_eq!(r.unwrap_err().to_string(), "This entry was deleted.");
    }
    assert_eq!(t.l.account(99).unwrap_err().to_string(), "not found", "only entries say that");
}

#[test]
fn undo_goes_back_50_steps_and_no_further() {
    let mut t = setup();
    for i in 0..60 {
        t.l.add_transaction(&simple(t.chk, d(1, 1), "Shop", -(i + 1))).unwrap();
    }
    for _ in 0..50 {
        assert!(t.l.can_undo().unwrap());
        t.l.undo().unwrap();
    }
    assert!(!t.l.can_undo().unwrap());
    let left: Vec<i64> = t.l.register(t.chk).unwrap().iter().map(|r| -r.txn.amount_cents).collect();
    assert_eq!(left, (1..=10).collect::<Vec<_>>());
}

#[test]
fn repointing_a_transfer_asks_about_a_reconciled_other_side() {
    let mut t = setup();
    let a = t.l.add_transaction(&xfer(t.chk, t.sav, d(1, 5), -100)).unwrap();
    let m = mirror_txn(&t.l, a, 0);
    t.l.set_cleared(m.id, Cleared::Reconciled).unwrap();
    // To another account, and to no account: both would delete the reconciled entry in Savings.
    let repointed = xfer(t.chk, t.sav2, d(1, 5), -100);
    for input in [&repointed, &simple(t.chk, d(1, 5), "Transfer", -100)] {
        assert!(matches!(t.l.edit_transaction(a, input, false), Err(Error::Reconciled)));
        assert_eq!(t.l.transaction(m.id).unwrap().cleared, Cleared::Reconciled, "still there");
        assert_eq!(t.l.transaction(a).unwrap().splits[0].transfer_account_id, Some(t.sav), "nothing changed");
        t.l.check_consistency().unwrap();
    }
    // Payee and memo edits still don't ask, and a confirmed change goes through.
    let mut memo = xfer(t.chk, t.sav, d(1, 5), -100);
    memo.memo = "note".into();
    t.l.edit_transaction(a, &memo, false).unwrap();
    t.l.edit_transaction(a, &repointed, true).unwrap();
    assert!(t.l.register(t.sav).unwrap().is_empty());
    assert_eq!(t.l.ending_balance(t.sav2).unwrap(), 100);
    // With only the edited side reconciled, its amount stays put, so it doesn't ask (like a category edit).
    t.l.set_cleared(a, Cleared::Reconciled).unwrap();
    let mut back = xfer(t.chk, t.sav, d(1, 5), -100);
    back.cleared = Cleared::Reconciled;
    t.l.edit_transaction(a, &back, false).unwrap();
}

#[test]
fn swapping_split_amounts_asks_about_a_reconciled_transfer_side() {
    let mut t = setup();
    let lines = |xfer_cents, food_cents| {
        let mut s = simple(t.chk, d(1, 5), "Mixed", 0);
        s.splits = vec![
            SplitInput { transfer_account_id: Some(t.sav), amount_cents: xfer_cents, ..Default::default() },
            SplitInput { amount_cents: food_cents, ..Default::default() },
        ];
        s
    };
    let a = t.l.add_transaction(&lines(-6_000, -4_000)).unwrap();
    let m = mirror_txn(&t.l, a, 0);
    t.l.set_cleared(m.id, Cleared::Reconciled).unwrap();
    // Same total, same amounts by position, but the transfer line now carries 40 instead of 60.
    let mut swapped = lines(-6_000, -4_000);
    swapped.splits.swap(0, 1);
    swapped.splits[0].amount_cents = -6_000;
    swapped.splits[1].amount_cents = -4_000;
    assert!(matches!(t.l.edit_transaction(a, &swapped, false), Err(Error::Reconciled)));
    assert_eq!(t.l.ending_balance(t.sav).unwrap(), 6_000, "reconciled side untouched");
    // Confirmed, it goes through.
    t.l.edit_transaction(a, &swapped, true).unwrap();
    assert_eq!(t.l.ending_balance(t.sav).unwrap(), 4_000);
}

/// Deep hunt 2: a row left open in the register while Reconcile finished saved its entry as not reconciled, unasked.
#[test]
fn leaving_reconciled_is_guarded() {
    let mut t = setup();
    let input = simple(t.chk, d(1, 5), "City Water", -8_420);
    let id = t.l.add_transaction(&input).unwrap();
    t.l.set_cleared(id, Cleared::Reconciled).unwrap();
    let mut payee = input.clone();
    payee.payee = "City Water Dept".into();
    assert!(matches!(t.l.edit_transaction(id, &payee, false), Err(Error::Reconciled)));
    assert_eq!(t.l.transaction(id).unwrap().cleared, Cleared::Reconciled);
    t.l.edit_transaction(id, &payee, true).unwrap();
    assert_eq!(t.l.transaction(id).unwrap().cleared, Cleared::None, "after the question, it is the user's choice");
    // Kept as reconciled, other fields change without a question, as before.
    t.l.set_cleared(id, Cleared::Reconciled).unwrap();
    payee.cleared = Cleared::Reconciled;
    payee.memo = "note".into();
    t.l.edit_transaction(id, &payee, false).unwrap();
}

/// Deep hunt 7: "Gas" and "gas" were two categories, and the apps, which look names up without capitals, saw one.
#[test]
fn names_in_other_capitals_are_taken() {
    let mut t = setup();
    let taken = |r: std::result::Result<i64, Error>, what: &str| assert_eq!(r.unwrap_err().to_string(), format!("There’s already {what}."));
    let gas = t.l.create_category(None, "Gas", false, "").unwrap();
    taken(t.l.create_category(None, "gas", false, ""), "a category named gas");
    let auto = t.l.create_category(None, "Auto", false, "").unwrap();
    let fuel = t.l.create_category(Some(auto), "gas", false, "").unwrap();
    t.l.edit_category(fuel, "GAS", false, "", false).unwrap(); // under another parent: its full name differs
    t.l.edit_category(gas, "GAS", false, "", false).unwrap();
    taken(t.l.edit_category(auto, "gAs", false, "", false).map(|_| 0), "a category named gAs");
    taken(t.l.create_account("checking", AccountKind::Cash), "an account named checking");
    taken(t.l.rename_account(t.sav, "CHECKING").map(|_| 0), "an account named CHECKING");
    t.l.rename_account(t.chk, "CHECKING").unwrap();

    // A file that holds such a pair already (Quicken's export had both) keeps working: only a new clash is refused.
    let dir = tempfile::tempdir().unwrap();
    let qif = "!Type:Cat\nNGas\nE\n^\nNgas\nE\n^\n!Account\nNHome\nTBank\n^\nNhome\nTBank\n^\n";
    let (mut l, _) = ledger_core::import::import_bytes(qif.as_bytes(), &dir.path().join("Q.ldg"), None, d(1, 1)).unwrap();
    let cats = l.categories("", ledger_core::categories::CategoryFilter::All).unwrap();
    let pair: Vec<_> = cats.iter().filter(|c| c.full_name.to_lowercase() == "gas").collect();
    assert_eq!(pair.len(), 2);
    l.edit_category(pair[0].id, &pair[0].full_name, false, "at the pump", true).unwrap();
    let home = l.accounts().unwrap().into_iter().find(|a| a.name == "home").unwrap();
    l.rename_account(home.id, "home").unwrap();
    l.rename_account(home.id, "Cabin").unwrap();
}
