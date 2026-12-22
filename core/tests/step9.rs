use chrono::NaiveDate;
use ledger_core::categories::CategoryFilter;
use ledger_core::payees::PayeeFill;
use ledger_core::schedules::{Frequency, ScheduleInput, ScheduleLine};
use ledger_core::*;

fn ymd(y: i32, m: u32, d: u32) -> NaiveDate {
    NaiveDate::from_ymd_opt(y, m, d).unwrap()
}

fn setup() -> (tempfile::TempDir, Ledger, i64, i64) {
    let dir = tempfile::tempdir().unwrap();
    let mut l = Ledger::create(dir.path().join("S.ldg")).unwrap();
    let chk = l.create_account("Checking", AccountKind::Checking).unwrap();
    let sav = l.create_account("Savings", AccountKind::Savings).unwrap();
    (dir, l, chk, sav)
}

fn entry(acc: i64, date: NaiveDate, payee: &str, splits: Vec<SplitInput>) -> TxnInput {
    TxnInput { account_id: acc, date, chk_no: String::new(), payee: payee.into(), memo: String::new(), cleared: Cleared::None, splits }
}

fn amt(c: i64) -> SplitInput {
    SplitInput { amount_cents: c, ..Default::default() }
}

fn bill(acc: i64, next_due: NaiveDate, anchor: u32) -> ScheduleInput {
    ScheduleInput {
        name: "Rent".into(),
        kind: "bill".into(),
        frequency: Frequency::Monthly,
        anchor_day: anchor,
        next_due,
        active: true,
        lines: vec![ScheduleLine { account_id: acc, payee: "Landlord".into(), chk_no: String::new(), memo: String::new(), splits: vec![amt(-120_000)] }],
    }
}

// ---- 9a schedules ----

#[test]
fn resuming_counts_missed_entries_and_can_start_from_today() {
    use ledger_core::schedules::{schedule_catch_up_count, schedule_due_from};
    // Paused since June on the 31st; resumed on December 4.
    let mut s = bill(1, ymd(2026, 6, 30), 31);
    let today = ymd(2026, 12, 4);
    assert_eq!(schedule_catch_up_count(s.clone(), today), 6); // 6/30, 7/31, 8/31, 9/30, 10/31, 11/30
    assert_eq!(schedule_due_from(s.clone(), today), ymd(2026, 12, 31));
    assert_eq!(schedule_due_from(s.clone(), ymd(2026, 11, 30)), ymd(2026, 11, 30), "due today stays today");
    s.lines.push(s.lines[0].clone());
    assert_eq!(schedule_catch_up_count(s.clone(), today), 12, "a Group counts each line");
    s.active = false;
    assert_eq!(schedule_catch_up_count(s.clone(), today), 0);
    s.active = true;
    s.next_due = ymd(2026, 12, 5);
    assert_eq!(schedule_catch_up_count(s, today), 0);
}

#[test]
fn schedule_catch_up_and_second_run_does_nothing() {
    let (_d, mut l, chk, _) = setup();
    let id = l.create_schedule(&bill(chk, ymd(2026, 9, 1), 1)).unwrap();
    // App wasn't opened in October: on Nov 15 both Sep, Oct and Nov are entered.
    assert_eq!(l.run_due_schedules(ymd(2026, 11, 15)).unwrap(), 3);
    assert_eq!(l.run_due_schedules(ymd(2026, 11, 15)).unwrap(), 0);
    assert_eq!(l.schedule(id).unwrap().input.next_due, ymd(2026, 12, 1));
    assert_eq!(l.ending_balance(chk).unwrap(), -360_000);
    let last = l.schedule_last_entries(id).unwrap();
    assert_eq!(last.iter().map(|t| t.date).collect::<Vec<_>>(), [ymd(2026, 11, 1)]);
    assert_eq!(l.schedule_of(last[0].id).unwrap(), Some(id));
    let m = l.schedules_this_month(2026, 10).unwrap();
    assert_eq!((m.transactions.len(), m.payments_cents, m.deposits_cents), (1, -120_000, 0));
    // Not offered for Undo, and nothing before it can be undone either (N3).
    assert!(!l.can_undo().unwrap());
    assert!(matches!(l.undo(), Err(LedgerError::NothingToUndo)));
    assert_eq!(l.ending_balance(chk).unwrap(), -360_000);
}

/// Release blocker 6: with the computer's year at 2126, one monthly schedule made 1,200 entries that can't be undone.
#[test]
fn a_catch_up_of_more_than_a_year_is_told_first() {
    let (_d, mut l, chk, _) = setup();
    l.create_schedule(&bill(chk, ymd(2026, 9, 1), 1)).unwrap();
    assert_eq!(l.long_catch_up(ymd(2026, 8, 1)).unwrap(), 0);
    assert_eq!(l.long_catch_up(ymd(2027, 9, 1)).unwrap(), 0, "a year to the day");
    assert_eq!(l.long_catch_up(ymd(2027, 9, 2)).unwrap(), 13);
    assert_eq!(l.long_catch_up(ymd(2126, 8, 31)).unwrap(), 1200);
    assert_eq!(l.run_due_schedules(ymd(2027, 9, 2)).unwrap(), 13);
}

#[test]
fn month_end_rule() {
    use ledger_core::schedules::advance;
    assert_eq!(advance(ymd(2026, 1, 31), Frequency::Monthly, 31), ymd(2026, 2, 28));
    assert_eq!(advance(ymd(2028, 1, 31), Frequency::Monthly, 31), ymd(2028, 2, 29));
    assert_eq!(advance(ymd(2026, 2, 28), Frequency::Monthly, 31), ymd(2026, 3, 31));
    assert_eq!(advance(ymd(2026, 11, 30), Frequency::Quarterly, 31), ymd(2027, 2, 28));
    assert_eq!(advance(ymd(2026, 12, 25), Frequency::Biweekly, 25), ymd(2027, 1, 8));
    let (_d, mut l, chk, _) = setup();
    l.create_schedule(&bill(chk, ymd(2026, 1, 31), 31)).unwrap();
    l.run_due_schedules(ymd(2026, 3, 31)).unwrap();
    let dates: Vec<_> = l.register(chk).unwrap().into_iter().map(|r| r.txn.date).collect();
    assert_eq!(dates, [ymd(2026, 1, 31), ymd(2026, 2, 28), ymd(2026, 3, 31)]);
}

#[test]
fn group_schedule_makes_13_transfers_with_mirrors() {
    let (_d, mut l, chk, _) = setup();
    let targets: Vec<i64> = (1..=13).map(|i| l.create_account(&format!("Envelope {i}"), AccountKind::Savings).unwrap()).collect();
    let lines = targets
        .iter()
        .map(|t| ScheduleLine {
            account_id: chk,
            payee: "Monthly savings".into(),
            chk_no: "TXFR".into(),
            memo: String::new(),
            splits: vec![SplitInput { transfer_account_id: Some(*t), amount_cents: -1_000, ..Default::default() }],
        })
        .collect();
    let id = l.create_schedule(&ScheduleInput { name: "Envelopes".into(), kind: "group".into(), frequency: Frequency::Monthly, anchor_day: 4, next_due: ymd(2026, 11, 4), active: true, lines })
        .unwrap();
    assert!(l.schedule_last_entries(id).unwrap().is_empty());
    assert_eq!(l.run_due_schedules(ymd(2026, 11, 4)).unwrap(), 13);
    assert_eq!(l.schedule_last_entries(id).unwrap().len(), 13);
    for t in &targets {
        assert_eq!(l.ending_balance(*t).unwrap(), 1_000);
    }
    assert_eq!(l.ending_balance(chk).unwrap(), -13_000);
    assert_eq!(l.check_consistency().unwrap().unmatched_transfers, 0);
    assert_eq!(l.run_due_schedules(ymd(2026, 11, 4)).unwrap(), 0);
}

// ---- 9b payees ----

#[test]
fn payees_memorized_on_save_and_defaults() {
    let (_d, mut l, chk, _) = setup();
    let food = l.create_category(None, "Food", false, "").unwrap();
    l.add_transaction(&entry(chk, ymd(2026, 1, 1), "Grocer", vec![SplitInput { category_id: Some(food), amount_cents: -4_000, ..Default::default() }])).unwrap();
    l.add_transaction(&entry(chk, ymd(2026, 1, 9), "Grocer", vec![SplitInput { category_id: Some(food), amount_cents: -5_500, ..Default::default() }])).unwrap();
    let p = l.payee_defaults("Grocer").unwrap().unwrap();
    assert_eq!((p.amount_cents, p.category_id, p.is_split), (Some(-5_500), Some(food), false));
    l.add_transaction(&entry(chk, ymd(2026, 1, 10), "Big Box", vec![amt(-100), amt(-200)])).unwrap();
    let s = l.payee_defaults("Big Box").unwrap().unwrap();
    assert_eq!((s.amount_cents, s.category_id, s.is_split), (Some(-300), None, true));
}

#[test]
fn merge_keeps_transaction_counts() {
    let (_d, mut l, chk, _) = setup();
    for (i, p) in ["Shell", "SHELL OIL", "Shell", "Other"].iter().enumerate() {
        l.add_transaction(&entry(chk, ymd(2026, 1, i as u32 + 1), p, vec![amt(-100)])).unwrap();
    }
    let before = l.register(chk).unwrap().len();
    let src = l.payee_defaults("SHELL OIL").unwrap().unwrap().id;
    l.merge_payee(src, "Shell").unwrap();
    let reg = l.register(chk).unwrap();
    assert_eq!(reg.len(), before);
    assert_eq!(reg.iter().filter(|r| r.txn.payee == "Shell").count(), 3);
    assert!(l.payee_defaults("SHELL OIL").unwrap().is_none());
    assert_eq!(l.payees("").unwrap().len(), 2);
    // Rename to a new name.
    let other = l.payee_defaults("Other").unwrap().unwrap().id;
    l.merge_payee(other, "Another").unwrap();
    assert_eq!(l.payee_defaults("Another").unwrap().unwrap().id, other);
    assert_eq!(l.search("Another", None).unwrap().len(), 1);
}

#[test]
fn merge_carries_the_newer_defaults_to_the_kept_payee() {
    let (_d, mut l, chk, _) = setup();
    let food = l.create_category(None, "Food", false, "").unwrap();
    let fuel = l.create_category(None, "Fuel", false, "").unwrap();
    l.add_transaction(&entry(chk, ymd(2026, 1, 1), "Shell", vec![SplitInput { category_id: Some(food), amount_cents: -100, ..Default::default() }])).unwrap();
    l.add_transaction(&entry(chk, ymd(2026, 3, 1), "SHELL OIL", vec![SplitInput { category_id: Some(fuel), amount_cents: -4_200, ..Default::default() }])).unwrap();
    let src = l.payee_defaults("SHELL OIL").unwrap().unwrap().id;
    l.merge_payee(src, "Shell").unwrap();
    let p = l.payee_defaults("Shell").unwrap().unwrap();
    assert_eq!((p.last_used_on, p.amount_cents, p.category_id), (Some(ymd(2026, 3, 1)), Some(-4_200), Some(fuel)));
    // Merging an older payee into a newer one keeps the newer defaults.
    l.add_transaction(&entry(chk, ymd(2025, 1, 1), "Old Shell", vec![amt(-7)])).unwrap();
    let old = l.payee_defaults("Old Shell").unwrap().unwrap().id;
    l.merge_payee(old, "Shell").unwrap();
    let p = l.payee_defaults("Shell").unwrap().unwrap();
    assert_eq!((p.last_used_on, p.amount_cents, p.category_id), (Some(ymd(2026, 3, 1)), Some(-4_200), Some(fuel)));
    for _ in 0..3 {
        l.undo().unwrap(); // second merge, the Old Shell entry, first merge
    }
    let p = l.payee_defaults("Shell").unwrap().unwrap();
    assert_eq!((p.last_used_on, p.amount_cents), (Some(ymd(2026, 1, 1)), Some(-100)), "Undo puts it back");
}

#[test]
fn delete_unused_payees_respects_window_and_keeps_transaction_text() {
    let (_d, mut l, chk, _) = setup();
    l.add_transaction(&entry(chk, ymd(2024, 1, 5), "Old Shop", vec![amt(-100)])).unwrap();
    l.add_transaction(&entry(chk, ymd(2026, 6, 5), "Recent Shop", vec![amt(-100)])).unwrap();
    let today = ymd(2026, 12, 1);
    assert_eq!(l.delete_unused_payees(36, today).unwrap(), 0, "both used within 36 months");
    assert_eq!(l.delete_unused_payees(12, today).unwrap(), 1);
    l.undo().unwrap();
    assert!(l.payee_defaults("Old Shop").unwrap().is_some(), "Undo brings it back");
    assert_eq!(l.delete_unused_payees(12, today).unwrap(), 1);
    assert!(l.payee_defaults("Old Shop").unwrap().is_none());
    assert!(l.payee_defaults("Recent Shop").unwrap().is_some());
    let reg = l.register(chk).unwrap();
    assert_eq!(reg[0].txn.payee, "Old Shop", "transaction keeps its payee text");
    // Deleting a memorized payee by hand doesn't touch transactions either.
    let id = l.payee_defaults("Recent Shop").unwrap().unwrap().id;
    l.delete_payee(id).unwrap();
    assert_eq!(l.register(chk).unwrap()[1].txn.payee, "Recent Shop");
}

// ---- 9c categories ----

#[test]
fn categories_nest_three_levels_and_delete_with_replacement() {
    let (_d, mut l, chk, _) = setup();
    let auto = l.create_category(None, "Auto", false, "").unwrap();
    let fuel = l.create_category(Some(auto), "Fuel", false, "").unwrap();
    let prem = l.create_category(Some(fuel), "Premium", false, "").unwrap();
    assert!(l.create_category(Some(prem), "Too deep", false, "").is_err());
    let misc = l.create_category(None, "Misc", false, "").unwrap();
    let pay = l.create_category(None, "Salary", true, "").unwrap();
    l.add_transaction(&entry(chk, ymd(2026, 1, 1), "Gas", vec![SplitInput { category_id: Some(prem), amount_cents: -3_000, ..Default::default() }])).unwrap();
    assert!(l.category_in_use(prem).unwrap() && !l.category_in_use(misc).unwrap());
    assert!(l.delete_category(prem, None).is_err(), "in use needs a replacement");
    assert!(l.delete_category(fuel, Some(misc)).is_err(), "has subcategories");
    l.delete_category(prem, Some(misc)).unwrap();
    assert_eq!(l.register(chk).unwrap()[0].txn.splits[0].category_id, Some(misc));
    assert_eq!(l.payee_defaults("Gas").unwrap().unwrap().category_id, Some(misc));
    let names: Vec<_> = l.categories("", CategoryFilter::Expense).unwrap().into_iter().map(|c| c.full_name).collect();
    assert_eq!(names, ["Auto", "Auto:Fuel", "Misc"]);
    assert_eq!(l.categories("sal", CategoryFilter::All).unwrap()[0].id, pay);
    let xf: Vec<_> = l.categories("", CategoryFilter::Transfer).unwrap().into_iter().map(|c| c.full_name).collect();
    assert_eq!(xf, ["[Checking]", "[Savings]"]);
    l.undo().unwrap(); // undo the delete
    assert_eq!(l.register(chk).unwrap()[0].txn.splits[0].category_id, Some(prem));
}

// ---- 9d search ----

#[test]
fn search_finds_transfer_with_register_position() {
    let (_d, mut l, chk, sav) = setup();
    for day in 1..=5 {
        l.add_transaction(&entry(chk, ymd(2026, 1, day), "Coffee", vec![amt(-450)])).unwrap();
    }
    l.transfer_money(chk, sav, 25_000, ymd(2026, 1, 3), "college fund").unwrap();
    let hits = l.search("college", None).unwrap();
    assert_eq!(hits.len(), 2, "both sides");
    let c = hits.iter().find(|h| h.txn.account_id == chk).unwrap();
    assert_eq!(c.register_position, 3);
    assert_eq!(l.search("250.00", Some(sav)).unwrap().len(), 1);
    assert_eq!(l.search("4.50", None).unwrap().len(), 5);
    assert_eq!(l.search("TXFR", None).unwrap().len(), 2);
}

// ---- 9e CSV ----

#[test]
fn csv_export_rows_sum_and_quoting() {
    let (d, mut l, chk, sav) = setup();
    let food = l.create_category(None, "Food", false, "").unwrap();
    l.add_transaction(&entry(chk, ymd(2026, 1, 1), "Opening", vec![amt(100_000)])).unwrap();
    l.add_transaction(&entry(
        chk,
        ymd(2026, 1, 2),
        "Smith, \"Bob\" & Co",
        vec![SplitInput { category_id: Some(food), amount_cents: -4_820, memo: "line, one".into(), ..Default::default() }, amt(-180)],
    ))
    .unwrap();
    l.transfer_money(chk, sav, 1_000, ymd(2026, 1, 3), "").unwrap();
    let path = d.path().join("out.csv");
    let n = l.export_csv(&path, Some(chk), ymd(2026, 1, 1), ymd(2026, 12, 31)).unwrap();
    let split_count: usize = l.register(chk).unwrap().iter().map(|r| r.txn.splits.len()).sum();
    assert_eq!(n, split_count);
    let text = std::fs::read_to_string(&path).unwrap();
    assert!(text.starts_with("\u{feff}Date,"), "UTF-8 marker for Excel");
    let mut sum = 0i64;
    let mut found_payee = false;
    for rec in parse_csv(&text).into_iter().skip(1) {
        sum += Money::parse(&rec[6]).unwrap().0;
        found_payee |= rec[3] == "Smith, \"Bob\" & Co";
    }
    assert_eq!(sum, l.ending_balance(chk).unwrap());
    assert!(found_payee, "payee with comma and quotes round-trips");
    assert!(text.contains("1/2/2026,Checking,,\"Smith, \"\"Bob\"\" & Co\",Food,\"line, one\",-48.20,"));
    assert!(text.contains(",[Savings],"));
}

/// Minimal RFC 4180 reader for the test.
fn parse_csv(s: &str) -> Vec<Vec<String>> {
    let mut rows = vec![];
    let mut row = vec![];
    let mut f = String::new();
    let mut q = false;
    let mut it = s.chars().peekable();
    while let Some(c) = it.next() {
        match (q, c) {
            (true, '"') if it.peek() == Some(&'"') => {
                f.push('"');
                it.next();
            }
            (true, '"') => q = false,
            (true, c) => f.push(c),
            (false, '"') => q = true,
            (false, ',') => row.push(std::mem::take(&mut f)),
            (false, '\r') => {}
            (false, '\n') => {
                row.push(std::mem::take(&mut f));
                rows.push(std::mem::take(&mut row));
            }
            (false, c) => f.push(c),
        }
    }
    rows
}

#[test]
fn a_bad_schedule_line_is_refused_when_saved() {
    let (_d, mut l, chk, sav) = setup();
    let mut s = bill(chk, ymd(2026, 9, 1), 1);
    s.lines[0].splits[0].transfer_account_id = Some(chk);
    assert!(matches!(l.create_schedule(&s), Err(LedgerError::Invalid(_))));
    s.lines[0].splits[0].transfer_account_id = Some(sav);
    let id = l.create_schedule(&s).unwrap();
    s.lines[0].account_id = sav;
    assert!(matches!(l.edit_schedule(id, &s), Err(LedgerError::Invalid(_))));
    assert_eq!(l.run_due_schedules(ymd(2026, 9, 1)).unwrap(), 1);
}

#[test]
fn a_group_is_entered_again_after_one_entry_was_deleted() {
    let (_d, mut l, chk, _) = setup();
    let mut s = bill(chk, ymd(2026, 9, 1), 1);
    s.kind = "group".into();
    s.lines.push(ScheduleLine { payee: "Water".into(), splits: vec![amt(-2_000)], ..s.lines[0].clone() });
    let id = l.create_schedule(&s).unwrap();
    assert_eq!(l.run_due_schedules(ymd(2026, 9, 1)).unwrap(), 2);
    let first = l.register(chk).unwrap()[0].txn.id;
    l.delete_transaction(first, false).unwrap();
    l.edit_schedule(id, &s).unwrap(); // due again on 9/1
    assert_eq!(l.run_due_schedules(ymd(2026, 9, 1)).unwrap(), 1, "only the missing one");
    assert_eq!(l.ending_balance(chk).unwrap(), -122_000);
}

#[test]
fn duplicate_names_say_so() {
    let (_d, mut l, _, sav) = setup();
    let food = l.create_category(None, "Food", false, "").unwrap();
    let pets = l.create_category(None, "Pets", false, "").unwrap();
    let told = |r: Result<()>, what: &str| assert!(matches!(&r, Err(LedgerError::Invalid(m)) if m.contains(what)), "{r:?}");
    told(l.create_account("Checking", AccountKind::Cash).map(|_| ()), "already an account named Checking");
    told(l.rename_account(sav, "Checking"), "already an account named Checking");
    told(l.create_category(None, "Food", false, "").map(|_| ()), "already a category named Food");
    told(l.edit_category(pets, "Food", false, "", false), "already a category named Food");
    l.create_category(Some(food), "Food", false, "").unwrap(); // under another parent it's fine
}

#[test]
fn search_finds_a_check_number_in_any_capitals() {
    let (_d, mut l, chk, _) = setup();
    l.add_transaction(&TxnInput { chk_no: "TXFR".into(), ..entry(chk, ymd(2026, 1, 1), "Someone", vec![amt(-100)]) }).unwrap();
    assert_eq!(l.search("txfr", None).unwrap().len(), 1);
}

#[test]
fn weekly_quarterly_and_yearly_schedules() {
    for (frequency, first, until, dates) in [
        (Frequency::Weekly, ymd(2026, 12, 22), ymd(2027, 1, 5), vec![ymd(2026, 12, 22), ymd(2026, 12, 29), ymd(2027, 1, 5)]),
        (Frequency::Quarterly, ymd(2026, 8, 31), ymd(2027, 5, 31), vec![ymd(2026, 8, 31), ymd(2026, 11, 30), ymd(2027, 2, 28), ymd(2027, 5, 31)]),
        (Frequency::Yearly, ymd(2028, 2, 29), ymd(2032, 2, 29), vec![ymd(2028, 2, 29), ymd(2029, 2, 28), ymd(2030, 2, 28), ymd(2031, 2, 28), ymd(2032, 2, 29)]),
    ] {
        let (_d, mut l, chk, _) = setup();
        let mut s = bill(chk, first, chrono::Datelike::day(&first));
        s.frequency = frequency;
        l.create_schedule(&s).unwrap();
        assert_eq!(l.run_due_schedules(until).unwrap(), dates.len());
        let got: Vec<_> = l.register(chk).unwrap().into_iter().map(|r| r.txn.date).collect();
        assert_eq!(got, dates);
    }
}

#[test]
fn csv_export_never_overwrites_the_open_file() {
    let (_d, mut l, chk, _sav) = setup();
    l.add_transaction(&entry(chk, ymd(2026, 1, 1), "Opening", vec![amt(100_000)])).unwrap();
    let path = l.path().to_path_buf();
    assert!(matches!(l.export_csv(&path, None, ymd(2026, 1, 1), ymd(2026, 12, 31)), Err(Error::Invalid(_))));
    drop(l);
    assert_eq!(Ledger::open(&path).unwrap().ending_balance(chk).unwrap(), 100_000);
}

#[test]
fn an_absurd_amount_is_refused_and_balances_still_work() {
    let (_d, mut l, chk, sav) = setup();
    for a in [i64::MAX, i64::MIN, 1_000_000_000_000_001] {
        let r = l.add_transaction(&entry(chk, ymd(2026, 1, 1), "Typo", vec![amt(a)]));
        assert!(matches!(r, Err(Error::Invalid(m)) if m == "That amount is too large."), "{a}");
        assert!(l.transfer_money(chk, sav, a, ymd(2026, 1, 1), "").is_err(), "{a}");
    }
    for a in [1_000_000_000_000_000, -999_999_999_999_999] {
        l.add_transaction(&entry(chk, ymd(2026, 1, 1), "Huge", vec![amt(a)])).unwrap();
    }
    assert_eq!(l.ending_balance(chk).unwrap(), 1);
    assert!(l.net_worth().is_ok());
}

#[test]
fn csv_export_keeps_to_its_dates_and_account() {
    let (d, mut l, chk, sav) = setup();
    for day in 1..=5 {
        l.add_transaction(&entry(chk, ymd(2026, 1, day), "Shop", vec![amt(-100)])).unwrap();
    }
    l.add_transaction(&entry(sav, ymd(2026, 1, 3), "Bank", vec![amt(5)])).unwrap();
    let path = d.path().join("range.csv");
    // Both end dates are included.
    assert_eq!(l.export_csv(&path, Some(chk), ymd(2026, 1, 2), ymd(2026, 1, 4)).unwrap(), 3);
    let text = std::fs::read_to_string(&path).unwrap();
    let dates: Vec<String> = parse_csv(&text).into_iter().skip(1).map(|r| r[0].clone()).collect();
    assert_eq!(dates, ["1/2/2026", "1/3/2026", "1/4/2026"]);
    assert_eq!(l.export_csv(&path, None, ymd(2026, 1, 3), ymd(2026, 1, 3)).unwrap(), 2);
    assert_eq!(l.export_csv(&path, None, ymd(2026, 2, 1), ymd(2026, 2, 28)).unwrap(), 0);
    // From after To is refused and writes nothing.
    let none = d.path().join("backwards.csv");
    assert!(matches!(l.export_csv(&none, None, ymd(2026, 2, 1), ymd(2026, 1, 1)), Err(Error::Invalid(m)) if m == "The From date is after the To date."));
    assert!(!none.exists());
}

#[test]
fn a_bad_schedule_can_be_paused_but_not_turned_on() {
    let (_d, mut l, chk, _) = setup();
    let mut s = bill(chk, ymd(2026, 1, 1), 1);
    s.lines[0].splits[0].transfer_account_id = Some(chk);
    s.active = false;
    let id = l.create_schedule(&s).unwrap();
    assert_eq!(l.run_due_schedules(ymd(2026, 3, 1)).unwrap(), 0);
    s.active = true;
    assert!(matches!(l.edit_schedule(id, &s), Err(Error::Invalid(_))));
}

/// Every table but the undo log, row by row, from a backup copy (the open file is locked to its one connection).
fn snapshot(l: &Ledger, dir: &std::path::Path) -> String {
    let copy = dir.join("snapshot.ldg");
    let _ = std::fs::remove_file(&copy);
    l.backup_to(&copy).unwrap();
    let c = rusqlite::Connection::open(&copy).unwrap();
    let tables: Vec<String> = c
        .prepare("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT IN ('undo_log', 'sqlite_sequence') ORDER BY name")
        .unwrap()
        .query_map([], |r| r.get(0))
        .unwrap()
        .collect::<rusqlite::Result<_>>()
        .unwrap();
    let mut out = String::new();
    for t in tables {
        let mut st = c.prepare(&format!("SELECT * FROM {t} ORDER BY rowid")).unwrap();
        let n = st.column_count();
        let rows = st
            .query_map([], |r| (0..n).map(|i| r.get::<_, rusqlite::types::Value>(i).map(|v| format!("{v:?}"))).collect::<rusqlite::Result<Vec<_>>>())
            .unwrap();
        for row in rows {
            out += &format!("{t}: {}\n", row.unwrap().join(" | "));
        }
    }
    out
}

#[test]
fn undo_puts_every_table_back_exactly() {
    let (d, mut l, chk, sav) = setup();
    let food = l.create_category(None, "Food", false, "").unwrap();
    for (i, p) in ["Shell", "SHELL OIL", "Grocer"].iter().enumerate() {
        l.add_transaction(&entry(chk, ymd(2026, 1, i as u32 + 1), p, vec![SplitInput { category_id: Some(food), amount_cents: -100 * (i as i64 + 1), ..Default::default() }])).unwrap();
    }
    l.add_transaction(&entry(chk, ymd(2026, 1, 9), "To savings", vec![SplitInput { transfer_account_id: Some(sav), amount_cents: -500, ..Default::default() }])).unwrap();
    let sched = l.create_schedule(&bill(chk, ymd(2026, 2, 1), 1)).unwrap();
    l.start_reconcile(chk, ymd(2026, 1, 31), None, -1_100, None, None).unwrap();

    let shell_oil = l.payee_defaults("SHELL OIL").unwrap().unwrap().id;
    let grocer = l.payee_defaults("Grocer").unwrap().unwrap().id;
    let mut edited = bill(chk, ymd(2026, 3, 1), 1);
    edited.name = "Rent, moved".into();
    type Op = Box<dyn Fn(&mut Ledger)>;
    let ops: Vec<(&str, Op)> = vec![
        ("merge payee", Box::new(move |l| l.merge_payee(shell_oil, "Shell").unwrap())),
        ("edit schedule", Box::new(move |l| l.edit_schedule(sched, &edited).unwrap())),
        ("delete schedule", Box::new(move |l| l.delete_schedule(sched).unwrap())),
        ("mark all", Box::new(move |l| l.mark_all(chk).unwrap())),
        ("edit payee", Box::new(move |l| l.edit_payee(grocer, Some(-999), None, Some(sav)).unwrap())),
    ];
    for (what, op) in ops {
        let before = snapshot(&l, d.path());
        op(&mut l);
        assert_ne!(snapshot(&l, d.path()), before, "{what} changed something");
        l.undo().unwrap();
        assert_eq!(snapshot(&l, d.path()), before, "{what}: undo puts every table back");
    }
}

#[test]
fn payee_autofill_ignores_capitals_and_keeps_a_typed_category() {
    use ledger_core::payees::payee_fill;
    let (_d, mut l, chk, sav) = setup();
    let food = l.create_category(None, "Food", false, "").unwrap();
    l.add_transaction(&entry(chk, ymd(2026, 1, 1), "Café", vec![SplitInput { category_id: Some(food), amount_cents: -450, ..Default::default() }])).unwrap();
    l.add_transaction(&entry(chk, ymd(2026, 1, 2), "To savings", vec![SplitInput { transfer_account_id: Some(sav), amount_cents: -500, ..Default::default() }])).unwrap();
    let cafe = l.payee_defaults("CAFÉ").unwrap().expect("capitals, accents too, are ignored");
    assert_eq!(cafe.name, "Café");
    assert_eq!(payee_fill(cafe.clone(), chk, false, false), PayeeFill { amount_cents: Some(-450), category_id: Some(food), transfer_account_id: None });
    assert_eq!(payee_fill(cafe.clone(), chk, false, true), PayeeFill { amount_cents: Some(-450), category_id: None, transfer_account_id: None }, "a typed category stays");
    assert_eq!(payee_fill(cafe, chk, true, false), PayeeFill::default(), "an entry with an amount is left alone");
    let to_sav = l.payee_defaults("to savings").unwrap().unwrap();
    assert_eq!(payee_fill(to_sav.clone(), chk, false, false).transfer_account_id, Some(sav));
    assert_eq!(payee_fill(to_sav, sav, false, false).transfer_account_id, None, "never the register's own account");
}

#[test]
fn net_worth_never_counts_closed_accounts() {
    let (_d, mut l, chk, sav) = setup();
    let card = l.create_account("Visa", AccountKind::Credit).unwrap();
    l.add_transaction(&entry(chk, ymd(2026, 1, 1), "Pay", vec![amt(10_000)])).unwrap();
    l.add_transaction(&entry(card, ymd(2026, 1, 2), "Shop", vec![amt(-2_500)])).unwrap();
    l.add_transaction(&entry(sav, ymd(2027, 1, 1), "Later", vec![amt(1_000)])).unwrap(); // post-dated counts
    assert_eq!(l.net_worth().unwrap(), 8_500);
    l.set_account_closed(sav, true).unwrap();
    assert_eq!(l.net_worth().unwrap(), 7_500);
}

#[test]
fn search_finds_what_the_register_filter_finds() {
    let (_d, mut l, chk, sav) = setup();
    let fuel = l.create_category(None, "Fuel", false, "").unwrap();
    let premium = l.create_category(Some(fuel), "Premium", false, "").unwrap();
    l.add_transaction(&TxnInput { chk_no: "1042".into(), ..entry(chk, ymd(2026, 1, 1), "Café Rouge", vec![amt(-123_456)]) }).unwrap();
    l.add_transaction(&entry(chk, ymd(2026, 1, 2), "Station", vec![SplitInput { category_id: Some(premium), amount_cents: -3_000, ..Default::default() }])).unwrap();
    l.add_transaction(&entry(chk, ymd(2026, 1, 3), "Move", vec![SplitInput { transfer_account_id: Some(sav), amount_cents: -700, ..Default::default() }])).unwrap();
    let found = |q: &str| l.search(q, Some(chk)).unwrap().into_iter().map(|h| h.txn.payee).collect::<Vec<_>>();
    assert_eq!(found("CAFÉ"), ["Café Rouge"], "accented capitals");
    assert_eq!(found("104"), ["Café Rouge"], "part of a check number");
    assert_eq!(found("1,234"), ["Café Rouge"], "part of the amount as shown");
    assert_eq!(found("fuel:prem"), ["Station"], "the category's full name");
    assert_eq!(found("[savings"), ["Move"], "a transfer's account");
    assert_eq!(found("7"), ["Move"]);
}
