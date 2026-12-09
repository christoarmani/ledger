use chrono::NaiveDate;
use ledger_core::*;

fn d(m: u32, day: u32) -> NaiveDate {
    NaiveDate::from_ymd_opt(2026, m, day).unwrap()
}

fn txn(account: i64, date: NaiveDate, payee: &str, splits: Vec<SplitInput>) -> TxnInput {
    TxnInput { account_id: account, date, chk_no: String::new(), payee: payee.into(), memo: String::new(), cleared: Cleared::None, splits }
}

fn line(cat: Option<i64>, cents: i64) -> SplitInput {
    SplitInput { category_id: cat, amount_cents: cents, ..Default::default() }
}

#[test]
fn dashboard_figures() {
    let dir = tempfile::tempdir().unwrap();
    let mut l = Ledger::create(dir.path().join("T.ldg")).unwrap();
    let chk = l.create_account("Checking", AccountKind::Checking).unwrap();
    let card = l.create_account("Visa", AccountKind::Credit).unwrap();
    let food = l.create_category(None, "Food", false, "").unwrap();
    let groc = l.create_category(Some(food), "Groceries", false, "").unwrap();
    let rent = l.create_category(None, "Rent", false, "").unwrap();
    let pay = l.create_category(None, "Salary", true, "").unwrap();

    l.add_transaction(&txn(chk, d(1, 1), "Job", vec![line(Some(pay), 300_000)])).unwrap();
    l.add_transaction(&txn(chk, d(1, 3), "Landlord", vec![line(Some(rent), -100_000)])).unwrap();
    l.add_transaction(&txn(card, d(2, 4), "Market", vec![line(Some(groc), -5_000), line(Some(food), -1_000)])).unwrap();
    l.add_transaction(&txn(card, d(2, 5), "Market", vec![line(Some(groc), -2_000)])).unwrap();
    l.add_transaction(&txn(chk, d(2, 6), "Mystery", vec![line(None, -700)])).unwrap();

    let all = &[];
    let s = l.spending_by_category(d(1, 1), d(2, 28), all).unwrap();
    assert_eq!(s.iter().map(|c| (c.name.as_str(), c.count, c.cents)).collect::<Vec<_>>(), vec![("Rent", 1, 100_000), ("Food", 2, 8_000)]);
    // One account only.
    assert_eq!(l.spending_by_category(d(1, 1), d(2, 28), &[card]).unwrap().len(), 1);

    let m = l.income_expense_by_month(d(1, 1), d(3, 1), all).unwrap();
    assert_eq!(m.iter().map(|f| (f.month, f.income_cents, f.expense_cents)).collect::<Vec<_>>(),
               vec![(d(1, 1), 300_000, 100_000), (d(2, 1), 0, 8_000), (d(3, 1), 0, 0)]);

    // Weeks back from Feb 28: the oldest is cut at Jan 25, so every entry counts once.
    let w = l.income_expense_by_week(d(1, 25), d(2, 28), all).unwrap();
    assert_eq!(w.iter().map(|f| f.month).collect::<Vec<_>>(), vec![d(1, 25), d(2, 1), d(2, 8), d(2, 15), d(2, 22)]);
    assert_eq!((w[1].income_cents, w[1].expense_cents), (0, 8_000));
    // 59 days: nine weeks, the oldest cut at Jan 1 and holding January's pay and rent.
    let w9 = l.income_expense_by_week(d(1, 1), d(2, 28), all).unwrap();
    assert_eq!((w9.len(), w9[0].month, w9[0].income_cents, w9[0].expense_cents), (9, d(1, 1), 300_000, 100_000));
    let (inc, exp) = w.iter().fold((0, 0), |a, f| (a.0 + f.income_cents, a.1 + f.expense_cents));
    let m2 = l.income_expense_by_month(d(1, 25), d(2, 28), all).unwrap();
    assert_eq!((inc, exp), m2.iter().fold((0, 0), |a, f| (a.0 + f.income_cents, a.1 + f.expense_cents)));

    let b = l.balance_history(&[d(1, 31), d(2, 28)], all).unwrap();
    assert_eq!((b[0].assets_cents, b[0].liabilities_cents), (200_000, 0));
    assert_eq!((b[1].assets_cents, b[1].liabilities_cents), (199_300, -8_000));
    // Dates in any order, before the first entry, on an entry's day, and one account only.
    let b = l.balance_history(&[d(2, 28), d(1, 2), NaiveDate::from_ymd_opt(2025, 12, 31).unwrap(), d(2, 4), d(1, 3)], all).unwrap();
    assert_eq!(b.iter().map(|p| (p.date, p.assets_cents, p.liabilities_cents)).collect::<Vec<_>>(), vec![
        (d(2, 28), 199_300, -8_000), (d(1, 2), 300_000, 0), (NaiveDate::from_ymd_opt(2025, 12, 31).unwrap(), 0, 0),
        (d(2, 4), 200_000, -6_000), (d(1, 3), 200_000, 0)]);
    let b = l.balance_history(&[d(2, 28)], &[card]).unwrap();
    assert_eq!((b[0].assets_cents, b[0].liabilities_cents), (0, -8_000));
    assert!(l.balance_history(&[], all).unwrap().is_empty());

    let p = l.top_payees(d(1, 1), d(2, 28), all, 10).unwrap();
    assert_eq!(p.iter().map(|x| (x.payee.as_str(), x.cents)).collect::<Vec<_>>(), vec![("Landlord", 100_000), ("Market", 8_000)]);

    let u = l.dashboard_transactions(d(1, 1), d(2, 28), all, true).unwrap();
    assert_eq!(u.iter().map(|t| (t.payee.as_str(), t.account_name.as_str())).collect::<Vec<_>>(), vec![("Mystery", "Checking")]);
    let r = l.dashboard_transactions(d(1, 1), d(2, 28), all, false).unwrap();
    assert_eq!(r.len(), 5);
    assert_eq!((r[0].payee.as_str(), r[1].category.as_str(), r[4].category.as_str()), ("Mystery", "Food:Groceries", "Salary"));
}
