use chrono::NaiveDate;
use ledger_core::*;

fn d(m: u32, day: u32) -> NaiveDate {
    NaiveDate::from_ymd_opt(2025, m, day).unwrap()
}

fn txn(account: i64, date: NaiveDate, payee: &str, memo: &str, splits: Vec<SplitInput>) -> TxnInput {
    TxnInput { account_id: account, date, chk_no: String::new(), payee: payee.into(), memo: memo.into(), cleared: Cleared::None, splits }
}

fn line(cat: Option<i64>, cents: i64, memo: &str) -> SplitInput {
    SplitInput { category_id: cat, amount_cents: cents, memo: memo.into(), ..Default::default() }
}

#[test]
fn category_report_groups_subcategories() {
    let dir = tempfile::tempdir().unwrap();
    let mut l = Ledger::create(dir.path().join("T.ldg")).unwrap();
    let chk = l.create_account("Checking", AccountKind::Checking).unwrap();
    let card = l.create_account("Visa", AccountKind::Credit).unwrap();
    let util = l.create_category(None, "Utilities", false, "").unwrap();
    let elec = l.create_category(Some(util), "Electric", false, "").unwrap();
    let gas = l.create_category(Some(util), "Gas", false, "").unwrap();
    let food = l.create_category(None, "Food", false, "").unwrap();

    l.add_transaction(&txn(chk, d(2, 13), "Power Co", "feb", vec![line(Some(elec), -2_000, "")])).unwrap();
    l.add_transaction(&txn(chk, d(1, 13), "Power Co", "jan", vec![line(Some(elec), -1_500, "")])).unwrap();
    l.add_transaction(&txn(card, d(1, 29), "Gas Co", "", vec![line(Some(gas), -700, "meter")])).unwrap();
    // A split: only the utility line counts.
    l.add_transaction(&txn(card, d(3, 1), "Store", "", vec![line(Some(util), -300, ""), line(Some(food), -900, "")])).unwrap();
    // Outside the range, and voided: left out.
    l.add_transaction(&txn(chk, NaiveDate::from_ymd_opt(2024, 12, 31).unwrap(), "Power Co", "", vec![line(Some(elec), -9_999, "")])).unwrap();
    let v = l.add_transaction(&txn(chk, d(4, 1), "Power Co", "", vec![line(Some(elec), -5_000, "")])).unwrap();
    l.set_void(v, true, false).unwrap();

    let r = l.category_report(util, d(1, 1), d(12, 31), &[]).unwrap();
    assert_eq!((r.name.as_str(), r.total_cents), ("Utilities", -4_500));
    let g: Vec<_> = r.groups.iter().map(|g| (g.name.as_str(), g.total_cents, g.lines.len())).collect();
    assert_eq!(g, vec![("Utilities", -300, 1), ("Electric", -3_500, 2), ("Gas", -700, 1)]);
    // Oldest first; split memo wins over the entry's.
    let e = &r.groups[1].lines;
    assert_eq!((e[0].memo.as_str(), e[1].memo.as_str()), ("jan", "feb"));
    assert_eq!(r.groups[2].lines[0].memo, "meter");

    // One account only.
    let r = l.category_report(util, d(1, 1), d(12, 31), &[chk]).unwrap();
    assert_eq!((r.total_cents, r.groups.len()), (-3_500, 1));
}
