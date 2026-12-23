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
    assert_eq!(l.reconcile_items(a).unwrap().len(), 3, "t3 is after the statement, so it's left out");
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

#[test]
fn update_details_mid_reconcile() {
    let (_d, mut l, a) = setup();
    let line = |cents, day| Some(StatementLine { amount_cents: cents, date: d(day), category_id: None });
    let t1 = txn(&mut l, a, 1, 10_000);
    assert!(l.update_reconcile(a, d(20), None, 0, None, None).is_err(), "nothing to update");
    l.start_reconcile(a, d(20), None, 9_000, line(500, 20), None).unwrap();
    l.toggle_cleared(t1).unwrap();
    let before = l.reconcile_session(a).unwrap().unwrap();
    assert_eq!((before.service_charge.clone(), before.interest.clone()), (line(500, 20), None));

    // Change the charge, add interest, change the date and ending balance; the tick stays.
    l.update_reconcile(a, d(21), Some(0), 9_407, line(600, 19), line(7, 21)).unwrap();
    let s = l.reconcile_session(a).unwrap().unwrap();
    assert_eq!((s.statement_date, s.ending_balance_cents), (d(21), 9_407));
    assert_eq!((s.service_charge, s.interest), (line(600, 19), line(7, 21)));
    assert_eq!(l.register(a).unwrap().len(), 3, "the charge was edited, not added again");
    assert_eq!(l.transaction(t1).unwrap().cleared, Cleared::Cleared);
    assert_eq!(l.reconcile_status(a).unwrap().difference_cents, 0);

    // One undo op.
    l.undo().unwrap();
    assert_eq!(l.reconcile_session(a).unwrap().unwrap(), before);
    assert_eq!(l.register(a).unwrap().len(), 2);

    // A charge deleted in the register comes back when entered again; clearing one removes its entry.
    let charge = l.register(a).unwrap().iter().find(|r| r.txn.payee == "Service Charge").unwrap().txn.id;
    l.delete_transaction(charge, false).unwrap();
    assert_eq!(l.reconcile_session(a).unwrap().unwrap().service_charge, None);
    l.update_reconcile(a, d(20), Some(0), 9_000, line(500, 20), line(7, 20)).unwrap();
    l.update_reconcile(a, d(20), Some(0), 9_000, None, line(7, 20)).unwrap();
    assert_eq!(l.register(a).unwrap().len(), 2);
    l.cancel_reconcile(a).unwrap();
    assert_eq!(l.register(a).unwrap().len(), 1);
    assert_eq!(l.transaction(t1).unwrap().cleared, Cleared::None);
    l.check_consistency().unwrap();
}

#[test]
fn update_details_keeps_register_changes() {
    let (_d, mut l, a) = setup();
    let line = |cents| Some(StatementLine { amount_cents: cents, date: d(20), category_id: None });
    l.start_reconcile(a, d(20), None, -500, line(500), None).unwrap();
    let x = l.register(a).unwrap()[0].txn.clone();
    let half = SplitInput { amount_cents: -250, ..Default::default() };
    l.edit_transaction(
        x.id,
        &TxnInput { account_id: a, date: x.date, chk_no: x.chk_no, payee: "Bank fee".into(), memo: "m".into(), cleared: x.cleared, splits: vec![half.clone(), half] },
        false,
    )
    .unwrap();
    // Same line: the entry is left alone. A new amount can't be spread over its splits.
    l.update_reconcile(a, d(21), None, -500, line(500), None).unwrap();
    let y = l.transaction(x.id).unwrap();
    assert_eq!((y.payee.as_str(), y.memo.as_str(), y.splits.len()), ("Bank fee", "m", 2));
    assert!(l.update_reconcile(a, d(22), None, -600, line(600), None).is_err());
    assert_eq!(l.reconcile_session(a).unwrap().unwrap().statement_date, d(21), "nothing changed");
}

#[test]
fn suggested_statement_date() {
    let (_d, mut l, chk) = setup();
    let card = l.create_account("Visa", AccountKind::Credit).unwrap();
    let day = |s: &str| s.parse::<NaiveDate>().unwrap();
    // Never reconciled.
    assert_eq!(l.suggested_statement_date(chk, day("2026-12-02")).unwrap(), day("2026-11-30"));
    assert_eq!(l.suggested_statement_date(chk, day("2026-12-31")).unwrap(), day("2026-12-31"));
    assert_eq!(l.suggested_statement_date(chk, day("2027-01-05")).unwrap(), day("2026-12-31"));
    assert_eq!(l.suggested_statement_date(card, day("2026-12-02")).unwrap(), day("2026-12-02"));
    // A month after the last statement.
    for (last, next) in [
        ("2026-11-30", "2026-12-31"),
        ("2027-01-31", "2027-02-28"),
        ("2027-02-28", "2027-03-31"),
        ("2027-12-14", "2028-01-14"),
        ("2028-01-30", "2028-02-29"),
    ] {
        l.start_reconcile(card, day(last), None, 0, None, None).unwrap();
        l.finish_reconcile(card, false).unwrap();
        assert_eq!(l.suggested_statement_date(card, day("2026-12-02")).unwrap(), day(next), "after {last}");
    }
}

#[test]
fn cancel_puts_back_entries_that_were_already_cleared() {
    let (_d, mut l, chk) = setup();
    let was_c = txn(&mut l, chk, 1, -500);
    let blank = txn(&mut l, chk, 2, -700);
    let both = txn(&mut l, chk, 3, -900);
    l.set_cleared(was_c, Cleared::Cleared).unwrap();
    l.set_cleared(both, Cleared::Cleared).unwrap();
    l.start_reconcile(chk, d(31), None, 0, None, None).unwrap();
    l.toggle_cleared(was_c).unwrap(); // c → blank
    l.toggle_cleared(blank).unwrap(); // blank → c
    l.toggle_cleared(both).unwrap(); // c → blank → c: as it was
    l.toggle_cleared(both).unwrap();
    l.cancel_reconcile(chk).unwrap();
    let c = |id| l.transaction(id).unwrap().cleared;
    assert_eq!(c(was_c), Cleared::Cleared, "unticked during the session, c again");
    assert_eq!(c(blank), Cleared::None);
    assert_eq!(c(both), Cleared::Cleared);
}

#[test]
fn statement_day_is_remembered() {
    let (_d, mut l, chk) = setup();
    let day = |s: &str| s.parse::<NaiveDate>().unwrap();
    // A 30th stays the 30th through February and April; picking a month-end then makes it month-ends.
    for (statement, next) in [
        ("2027-01-30", "2027-02-28"),
        ("2027-02-28", "2027-03-30"),
        ("2027-03-30", "2027-04-30"),
        ("2027-04-30", "2027-05-30"),
        ("2027-05-31", "2027-06-30"),
        ("2027-06-30", "2027-07-31"),
        ("2027-07-14", "2027-08-14"),
    ] {
        l.start_reconcile(chk, day(statement), None, 0, None, None).unwrap();
        l.finish_reconcile(chk, false).unwrap();
        assert_eq!(l.suggested_statement_date(chk, day("2027-01-01")).unwrap(), day(next), "after {statement}");
    }
}

#[test]
fn statement_categories_are_remembered() {
    let (_d, mut l, chk) = setup();
    let sav = l.create_account("Savings", AccountKind::Savings).unwrap();
    let interest = l.create_category(None, "Interest", true, "").unwrap();
    let other = l.create_category(None, "Other", true, "").unwrap();
    let fees = l.create_category(None, "Fees", false, "").unwrap();
    let line = |day, cat| Some(StatementLine { amount_cents: 100, date: d(day), category_id: Some(cat) });
    let got = |l: &Ledger, a| {
        let c = l.statement_categories(a).unwrap();
        (c.interest, c.service_charge)
    };
    assert_eq!(got(&l, chk), (None, None));

    l.start_reconcile(chk, d(10), None, 0, line(10, fees), line(10, interest)).unwrap();
    l.finish_reconcile(chk, false).unwrap();
    assert_eq!(got(&l, chk), (Some(interest), Some(fees)));
    assert_eq!(got(&l, sav), (Some(interest), Some(fees)), "another account's, until it has its own");

    l.start_reconcile(sav, d(20), None, 100, None, line(20, other)).unwrap();
    l.finish_reconcile(sav, false).unwrap();
    assert_eq!(got(&l, sav), (Some(other), Some(fees)));
    assert_eq!(got(&l, chk), (Some(interest), Some(fees)), "its own comes before a later one elsewhere");

    l.edit_category(fees, "Fees", false, "", true).unwrap();
    assert_eq!(got(&l, chk), (Some(interest), None), "hidden");
}

#[test]
fn an_off_prior_balance_gets_an_opening_adjustment() {
    let (_d, mut l, a) = setup();
    let t1 = txn(&mut l, a, 1, 100_000);
    l.start_reconcile(a, d(10), None, 100_000, None, None).unwrap();
    l.toggle_cleared(t1).unwrap();
    l.finish_reconcile(a, false).unwrap();
    // An old reconciled entry is changed later, so the next statement's prior balance no longer matches.
    let mut changed = l.transaction(t1).unwrap();
    changed.splits[0].amount_cents = 95_000;
    l.edit_transaction(t1, &TxnInput { account_id: a, date: changed.date, chk_no: String::new(), payee: changed.payee.clone(), memo: String::new(),
        cleared: Cleared::Reconciled, splits: vec![SplitInput { amount_cents: 95_000, ..Default::default() }] }, true).unwrap();
    assert_eq!(l.opening_difference(a, 100_000).unwrap(), 5_000);
    assert_eq!(l.add_opening_adjustment(a, 100_000, d(20)).unwrap(), 5_000);
    let adj = l.register(a).unwrap().into_iter().find(|r| r.txn.payee == "Opening Balance Adjustment").unwrap().txn;
    assert_eq!((adj.date, adj.cleared, adj.amount_cents), (d(10), Cleared::Reconciled, 5_000), "dated the last reconcile, already reconciled");
    assert_eq!(l.opening_difference(a, 100_000).unwrap(), 0);
    assert_eq!(l.add_opening_adjustment(a, 100_000, d(20)).unwrap(), 0, "nothing more to add");
    // With it, the next statement's Difference covers only its own entries.
    l.start_reconcile(a, d(20), Some(100_000), 100_000, None, None).unwrap();
    assert_eq!(l.reconcile_status(a).unwrap().difference_cents, 0);
    l.cancel_reconcile(a).unwrap();
    l.undo().unwrap(); // the cancel
    l.undo().unwrap(); // the start
    l.undo().unwrap(); // the adjustment, as one step
    assert_eq!(l.opening_difference(a, 100_000).unwrap(), 5_000);
    l.check_consistency().unwrap();
}

#[test]
fn cancel_leaves_an_entry_that_reused_a_deleted_id() {
    let (_d, mut l, a) = setup();
    let line = Some(StatementLine { amount_cents: 500, date: d(20), category_id: None });
    l.start_reconcile(a, d(20), None, 0, line, None).unwrap();
    let charge = l.register(a).unwrap()[0].txn.id;
    // The charge is deleted while the reconcile is paused; SQLite gives its id to the next entry.
    l.delete_transaction(charge, false).unwrap();
    let other = txn(&mut l, a, 3, -7_777);
    assert_eq!(other, charge, "the id is reused");
    assert_eq!(l.reconcile_session(a).unwrap().unwrap().service_charge, None, "not shown as the charge");
    l.cancel_reconcile(a).unwrap();
    assert_eq!(l.transaction(other).unwrap().amount_cents, -7_777);
    l.check_consistency().unwrap();
}

#[test]
fn cancel_leaves_the_tick_of_an_entry_that_reused_a_deleted_id() {
    let (_d, mut l, a) = setup();
    let keep = txn(&mut l, a, 1, 100);
    let gone = txn(&mut l, a, 2, 200);
    l.start_reconcile(a, d(20), None, 0, None, None).unwrap();
    l.toggle_cleared(keep).unwrap();
    l.toggle_cleared(gone).unwrap();
    l.delete_transaction(gone, false).unwrap();
    let other = txn(&mut l, a, 3, 300);
    assert_eq!(other, gone, "the id is reused");
    l.set_cleared(other, Cleared::Cleared).unwrap();
    l.cancel_reconcile(a).unwrap();
    assert_eq!(l.transaction(other).unwrap().cleared, Cleared::Cleared, "not ticked in the reconcile");
    assert_eq!(l.transaction(keep).unwrap().cleared, Cleared::None);
}

#[test]
fn undoing_a_delete_gives_the_charge_back_to_the_reconcile() {
    let (_d, mut l, a) = setup();
    let line = Some(StatementLine { amount_cents: 500, date: d(20), category_id: None });
    l.start_reconcile(a, d(20), None, 0, line.clone(), None).unwrap();
    let charge = l.register(a).unwrap()[0].txn.id;
    l.delete_transaction(charge, false).unwrap();
    l.undo().unwrap();
    assert_eq!(l.reconcile_session(a).unwrap().unwrap().service_charge, line);
    l.cancel_reconcile(a).unwrap();
    assert!(l.register(a).unwrap().is_empty());
}

#[test]
fn mark_all_then_cancel_puts_every_tick_back() {
    let (_d, mut l, a) = setup();
    let was_cleared = txn(&mut l, a, 1, 1_000);
    let fresh = txn(&mut l, a, 2, -300);
    l.set_cleared(was_cleared, Cleared::Cleared).unwrap();
    l.start_reconcile(a, d(20), None, 700, None, None).unwrap();
    l.toggle_cleared(was_cleared).unwrap(); // unticked in this session, then ticked back by Mark All
    l.mark_all(a).unwrap();
    assert_eq!(l.transaction(fresh).unwrap().cleared, Cleared::Cleared);
    l.cancel_reconcile(a).unwrap();
    assert_eq!(l.transaction(was_cleared).unwrap().cleared, Cleared::Cleared, "was cleared before the session");
    assert_eq!(l.transaction(fresh).unwrap().cleared, Cleared::None, "ticked by Mark All, so unticked by Cancel");
}

#[test]
fn unmark_all_starts_over_and_cancel_still_restores() {
    let (_d, mut l, a) = setup();
    let was_cleared = txn(&mut l, a, 1, 1_000);
    let fresh = txn(&mut l, a, 2, -300);
    l.set_cleared(was_cleared, Cleared::Cleared).unwrap();
    let sc = StatementLine { amount_cents: 100, date: d(20), category_id: None };
    l.start_reconcile(a, d(20), None, 600, Some(sc), None).unwrap();
    l.mark_all(a).unwrap();
    l.unmark_all(a).unwrap();
    assert_eq!(l.transaction(was_cleared).unwrap().cleared, Cleared::None);
    assert_eq!(l.transaction(fresh).unwrap().cleared, Cleared::None);
    let charge = l.reconcile_session(a).unwrap().unwrap().service_charge_txn_id.unwrap();
    assert_eq!(l.transaction(charge).unwrap().cleared, Cleared::Cleared, "the statement's own line stays");
    let label = |l: &Ledger| l.undo_label().unwrap();
    l.undo().unwrap(); // the Un-Mark All above
    assert_eq!(label(&l).as_deref(), Some("Mark All Cleared"));
    l.unmark_all(a).unwrap();
    l.create_account("Marker", AccountKind::Cash).unwrap();
    l.unmark_all(a).unwrap(); // nothing left to untick
    assert_ne!(label(&l).as_deref(), Some("Unmark All"), "no Undo step for no change");
    l.cancel_reconcile(a).unwrap();
    assert_eq!(l.transaction(was_cleared).unwrap().cleared, Cleared::Cleared, "was cleared before the session");
    assert_eq!(l.transaction(fresh).unwrap().cleared, Cleared::None);
}

/// Every mix of single ticks, Mark All and Un-Mark All must leave Cancel able to put each entry back.
#[test]
fn cancel_restores_after_any_mix_of_ticks() {
    let (_d, mut l, a) = setup();
    let ids: Vec<i64> = (1..=6).map(|i| txn(&mut l, a, i, -100)).collect();
    for id in &ids[..3] {
        l.set_cleared(*id, Cleared::Cleared).unwrap();
    }
    let state = |l: &Ledger| ids.iter().map(|i| l.transaction(*i).unwrap().cleared).collect::<Vec<_>>();
    let before = state(&l);
    // Base 3, four digits: tick entry n, Mark All or Un-Mark All, in every order.
    for mix in 0..81usize {
        l.start_reconcile(a, d(20), None, 0, None, None).unwrap();
        for step in 0..4u32 {
            match mix / 3usize.pow(step) % 3 {
                0 => l.toggle_cleared(ids[(mix + step as usize) % 6]).unwrap(),
                1 => l.mark_all(a).unwrap(),
                _ => l.unmark_all(a).unwrap(),
            }
        }
        l.cancel_reconcile(a).unwrap();
        assert_eq!(state(&l), before, "mix {mix}");
    }
}

#[test]
fn a_credit_cards_interest_is_a_charge() {
    let (_d, mut l, _) = setup();
    let card = l.create_account("Visa", AccountKind::Credit).unwrap();
    let fees = l.create_category(None, "Card Interest", false, "").unwrap();
    let t1 = txn(&mut l, card, 1, -10_000);
    // Statement: 100.00 of charges plus 2.50 interest, so the card owes 102.50.
    let int = StatementLine { amount_cents: 250, date: d(20), category_id: Some(fees) };
    l.start_reconcile(card, d(20), Some(0), -10_250, None, Some(int.clone())).unwrap();
    l.toggle_cleared(t1).unwrap();
    assert_eq!(l.reconcile_status(card).unwrap().difference_cents, 0);
    let id = l.reconcile_session(card).unwrap().unwrap().interest_txn_id.unwrap();
    let x = l.transaction(id).unwrap();
    assert_eq!((x.payee.as_str(), x.amount_cents), ("Interest Charged", -250));
    // Editing the statement keeps it a charge, and the reconcile window shows it as a positive line.
    l.update_reconcile(card, d(20), Some(0), -10_300, None, Some(StatementLine { amount_cents: 300, ..int })).unwrap();
    assert_eq!(l.transaction(id).unwrap().amount_cents, -300);
    assert_eq!(l.reconcile_session(card).unwrap().unwrap().interest.unwrap().amount_cents, 300);
    assert_eq!(l.statement_categories(card).unwrap().interest, Some(fees));
}

#[test]
fn entries_after_the_statement_left_out_until_ticked() {
    let (_d, mut l, a) = setup();
    txn(&mut l, a, 1, 100);
    let late = txn(&mut l, a, 25, -50);
    l.start_reconcile(a, d(20), None, 100, None, None).unwrap();
    assert_eq!(l.reconcile_items(a).unwrap().len(), 1);
    l.toggle_cleared(late).unwrap();
    assert_eq!(l.reconcile_items(a).unwrap().len(), 2, "a ticked later entry still shows, so it can be unticked");
}

#[test]
fn record_payment_finishes_and_pays_in_one_undo_step() {
    let (_d, mut l, chk) = setup();
    let card = l.create_account("Visa", AccountKind::Credit).unwrap();
    let c1 = txn(&mut l, card, 3, -4_000);
    l.start_reconcile(card, d(20), None, -4_000, None, None).unwrap();
    l.toggle_cleared(c1).unwrap();
    l.finish_reconcile_and_pay(card, false, chk, card, 4_000, d(25), "").unwrap();
    assert!(l.reconcile_session(card).unwrap().is_none());
    assert_eq!((l.ending_balance(card).unwrap(), l.ending_balance(chk).unwrap()), (0, -4_000));
    assert_eq!(l.undo_label().unwrap().as_deref(), Some("Record Payment"));
    // One Undo: the reconcile is open again and there is no transfer.
    l.undo().unwrap();
    assert!(l.reconcile_session(card).unwrap().is_some());
    assert_eq!(l.transaction(c1).unwrap().cleared, Cleared::Cleared);
    assert!(l.register(chk).unwrap().is_empty());
    assert_eq!(l.ending_balance(card).unwrap(), -4_000);
    // A bad amount changes nothing.
    assert!(l.finish_reconcile_and_pay(card, false, chk, card, 0, d(25), "").is_err());
    assert!(l.reconcile_session(card).unwrap().is_some());
    l.check_consistency().unwrap();
}

/// Deep hunt 5: the interest entry voided in the register, then entered again in Statement Details, was there twice.
#[test]
fn a_voided_statement_entry_is_replaced() {
    let (_d, mut l, a) = setup();
    let line = |cents| Some(StatementLine { amount_cents: cents, date: d(20), category_id: None });
    l.start_reconcile(a, d(20), None, 125, None, line(125)).unwrap();
    let id = l.register(a).unwrap()[0].txn.id;
    l.set_void(id, true, false).unwrap();
    l.update_reconcile(a, d(20), None, 130, None, line(130)).unwrap();
    let r = l.register(a).unwrap();
    assert_eq!(r.len(), 1, "exactly one interest entry");
    assert_eq!((r[0].txn.amount_cents, r[0].txn.is_void), (130, false));
    assert_eq!(l.reconcile_session(a).unwrap().unwrap().interest, line(130));
    l.undo().unwrap();
    assert!(l.register(a).unwrap()[0].txn.is_void, "one undo step puts the voided one back");
    l.check_consistency().unwrap();
}
