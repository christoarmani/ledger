use chrono::NaiveDate;
use ledger_core::reports::*;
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

fn ymd(s: &str) -> NaiveDate {
    s.parse().unwrap()
}

/// A row as text: kind's first letter, indent, name, amounts.
fn show(r: &ReportTableRow) -> String {
    format!("{}{} {} {:?}", &format!("{:?}", r.kind)[..1], r.depth, r.name, r.cents)
}

fn shown(t: &ReportTable) -> Vec<String> {
    t.rows.iter().map(show).collect()
}

fn labels(t: &ReportTable) -> Vec<(String, String, String)> {
    t.columns.iter().map(|c| (c.label.clone(), c.from.to_string(), c.to.to_string())).collect()
}

struct Books {
    _dir: tempfile::TempDir,
    l: Ledger,
    chk: i64,
    card: i64,
    old: i64,
    auto: i64,
}

/// Two years with a card, a closed account, subcategories, a split, a transfer, a void entry and lines with no category.
fn books() -> Books {
    let dir = tempfile::tempdir().unwrap();
    let mut l = Ledger::create(dir.path().join("T.ldg")).unwrap();
    let chk = l.create_account("Checking", AccountKind::Checking).unwrap();
    let card = l.create_account("Visa", AccountKind::Credit).unwrap();
    let old = l.create_account("Old Savings", AccountKind::Savings).unwrap();
    let pay = l.create_category(None, "Paycheck", true, "").unwrap();
    let auto = l.create_category(None, "Auto", false, "").unwrap();
    let fuel = l.create_category(Some(auto), "Fuel", false, "").unwrap();
    let food = l.create_category(None, "food", false, "").unwrap();
    let mut add = |a, date: &str, payee: &str, splits| l.add_transaction(&txn(a, ymd(date), payee, "entry memo", splits)).unwrap();

    add(chk, "2024-11-15", "Acme", vec![line(Some(pay), 100_000, "")]);
    add(old, "2024-12-01", "Bank", vec![line(None, 5_000, "")]);
    add(chk, "2024-12-31", "Shell", vec![line(Some(fuel), -4_000, "")]);
    add(chk, "2025-01-01", "Acme", vec![line(Some(pay), 120_000, "")]);
    // One entry, three lines, two categories and none.
    add(card, "2025-02-10", "Store", vec![line(Some(food), -3_000, "bread"), line(Some(auto), -1_000, ""), line(None, -500, "")]);
    add(card, "2025-04-02", "Shell", vec![line(Some(fuel), -6_000, "")]);
    add(chk, "2025-04-03", "", vec![line(Some(food), -200, "")]);
    let v = add(chk, "2025-04-04", "Store", vec![line(Some(food), -77_777, "")]);
    l.set_void(v, true, false).unwrap();
    // The closed account is emptied; the card is paid more than is owed.
    l.transfer_money(old, chk, 5_000, ymd("2025-03-01"), "").unwrap();
    l.transfer_money(chk, card, 12_000, ymd("2025-05-05"), "").unwrap();
    l.set_account_closed(old, true).unwrap();
    Books { _dir: dir, l, chk, card, old, auto }
}

#[test]
fn transactions_in_groups() {
    let b = books();
    let (from, to) = (ymd("2024-01-01"), ymd("2025-12-31"));
    let run = |by, accounts: &[i64]| {
        let r = b.l.transactions_report(by, from, to, accounts).unwrap();
        assert_eq!(r.total_cents, r.groups.iter().map(|g| g.total_cents).sum::<i64>());
        for g in &r.groups {
            assert_eq!(g.total_cents, g.lines.iter().map(|l| l.amount_cents).sum::<i64>());
        }
        (r.total_cents, r.groups.iter().map(|g| format!("{} {} {}", g.name, g.total_cents, g.lines.len())).collect::<Vec<_>>())
    };
    // Transfers and the void entry are left out; the split is three lines.
    let total = 100_000 + 5_000 - 4_000 + 120_000 - 4_500 - 6_000 - 200;
    assert_eq!(run(TransactionsBy::Category, &[]), (total, vec!["Auto -1000 1".into(), "Auto:Fuel -10000 2".into(), "food -3200 2".into(), "Paycheck 220000 2".into(), "Uncategorized 4500 2".into()]));
    assert_eq!(run(TransactionsBy::Account, &[]), (total, vec!["Checking 215800 4".into(), "Old Savings 5000 1".into(), "Visa -10500 4".into()]));
    assert_eq!(run(TransactionsBy::Payee, &[]), (total, vec!["Acme 220000 2".into(), "Bank 5000 1".into(), "No Payee -200 1".into(), "Shell -10000 2".into(), "Store -4500 3".into()]));
    // In date order, not by name: April would lead.
    assert_eq!(
        run(TransactionsBy::Month, &[]).1,
        ["November 2024 100000 1", "December 2024 1000 2", "January 2025 120000 1", "February 2025 -4500 3", "April 2025 -6200 2"]
    );
    assert_eq!(run(TransactionsBy::Account, &[b.card]), (-10_500, vec!["Visa -10500 4".into()]));

    let r = b.l.transactions_report(TransactionsBy::Account, ymd("2025-02-10"), ymd("2025-02-10"), &[]).unwrap();
    let l = &r.groups[0].lines;
    assert_eq!((l[0].category.as_str(), l[0].memo.as_str(), l[0].account.as_str(), l[0].payee.as_str()), ("food", "bread", "Visa", "Store"));
    assert_eq!((l[1].category.as_str(), l[1].memo.as_str(), l[2].category.as_str()), ("Auto", "entry memo", "Uncategorized"));
}

#[test]
fn summary_rolls_up_subcategories() {
    let b = books();
    let (from, to) = (ymd("2024-12-15"), ymd("2025-12-31"));
    let r = b.l.summary_report(SummaryBy::Category, ReportInterval::Year, from, to, &[]).unwrap();
    // The first year is short.
    assert_eq!(labels(&r)[0], ("2024".into(), "2024-12-15".into(), "2024-12-31".into()));
    assert_eq!(
        shown(&r),
        [
            "H0 Income []",
            "E1 Paycheck [0, 120000, 120000]",
            "S0 Total Income [0, 120000, 120000]",
            "H0 Expenses []",
            "E1 Auto [-4000, -7000, -11000]",
            "E2 Fuel [-4000, -6000, -10000]",
            "E1 food [0, -3200, -3200]",
            "E1 Uncategorized [0, -500, -500]",
            "S0 Total Expenses [-4000, -10700, -14700]",
            "T0 Total [-4000, 109300, 105300]",
        ]
    );
    assert_eq!(r.rows[5].full_name, "Auto:Fuel");
    assert_eq!(r.chart_cents, [4_000, 10_700]);

    // The three reports agree, for all accounts and for one.
    for accounts in [vec![], vec![b.chk], vec![b.card]] {
        let r = b.l.summary_report(SummaryBy::Category, ReportInterval::Total, from, to, &accounts).unwrap();
        assert_eq!(labels(&r), [("Amount".into(), from.to_string(), to.to_string())]);
        let auto = r.rows.iter().find(|r| r.name == "Auto").unwrap().cents[0];
        assert_eq!(auto, b.l.category_report(b.auto, from, to, &accounts).unwrap().total_cents);
        let t = b.l.transactions_report(TransactionsBy::Category, from, to, &accounts).unwrap();
        assert_eq!(auto, t.groups.iter().filter(|g| g.name.starts_with("Auto")).map(|g| g.total_cents).sum::<i64>());
        assert_eq!(r.rows.last().unwrap().cents, [t.total_cents]);
    }

    // By payee: the same blocks and totals; Store and Shell are spending, the payee-less line is a row of its own.
    let p = b.l.summary_report(SummaryBy::Payee, ReportInterval::Total, from, to, &[]).unwrap();
    assert_eq!(
        shown(&p),
        [
            "H0 Income []",
            "E1 Acme [120000]",
            "S0 Total Income [120000]",
            "H0 Expenses []",
            "E1 No Payee [-200]",
            "E1 Shell [-10000]",
            "E1 Store [-4500]",
            "S0 Total Expenses [-14700]",
            "T0 Total [105300]",
        ]
    );

    // Uncategorized lines that add up to money in are income. No lines: no rows.
    let r = b.l.summary_report(SummaryBy::Category, ReportInterval::Total, ymd("2024-12-01"), to, &[]).unwrap();
    assert_eq!(show(&r.rows[2]), "E1 Uncategorized [4500]");
    assert!(b.l.summary_report(SummaryBy::Category, ReportInterval::Month, ymd("2020-01-01"), ymd("2020-02-01"), &[]).unwrap().rows.is_empty());
}

#[test]
fn uncategorized_is_not_a_category_of_that_name() {
    let mut b = books();
    let c = b.l.create_category(None, "Uncategorized", false, "").unwrap();
    b.l.add_transaction(&txn(b.chk, ymd("2025-06-01"), "X", "", vec![line(Some(c), -100, "")])).unwrap();
    b.l.add_transaction(&txn(b.chk, ymd("2025-06-01"), "X", "", vec![line(None, -25, "")])).unwrap();
    let r = b.l.summary_report(SummaryBy::Category, ReportInterval::Total, ymd("2025-06-01"), ymd("2025-06-30"), &[]).unwrap();
    let mut got: Vec<_> = r.rows.iter().filter(|r| r.name == "Uncategorized").map(|r| r.cents[0]).collect();
    got.sort();
    assert_eq!(got, [-100, -25]);
}

#[test]
fn columns_follow_the_calendar() {
    let b = books();
    let run = |i, from: &str, to: &str| {
        let r = b.l.net_worth_report(i, ymd(from), ymd(to), &[]).unwrap();
        labels(&r).into_iter().map(|(l, f, t)| format!("{l} {f} {t}")).collect::<Vec<_>>()
    };
    assert_eq!(run(ReportInterval::Month, "2024-01-15", "2024-03-10"), ["Jan 2024 2024-01-15 2024-01-31", "Feb 2024 2024-02-01 2024-02-29", "Mar 2024 2024-03-01 2024-03-10"]);
    assert_eq!(run(ReportInterval::Quarter, "2024-11-30", "2025-04-01"), ["Q4 2024 2024-11-30 2024-12-31", "Q1 2025 2025-01-01 2025-03-31", "Q2 2025 2025-04-01 2025-04-01"]);
    assert_eq!(run(ReportInterval::Year, "2024-12-31", "2026-01-01"), ["2024 2024-12-31 2024-12-31", "2025 2025-01-01 2025-12-31", "2026 2026-01-01 2026-01-01"]);
    assert_eq!(run(ReportInterval::Month, "2025-05-05", "2025-05-05"), ["May 2025 2025-05-05 2025-05-05"]);
    assert!(run(ReportInterval::Month, "2025-05-05", "2025-05-04").is_empty());

    // Entries on the first and last day of a period count in it.
    let r = b.l.summary_report(SummaryBy::Category, ReportInterval::Month, ymd("2024-12-01"), ymd("2025-01-31"), &[]).unwrap();
    assert_eq!(show(r.rows.last().unwrap()), "T0 Total [1000, 120000, 121000]");

    // A mistyped year: thousands of months come back as columns only, with nothing worked out.
    for r in [
        b.l.summary_report(SummaryBy::Category, ReportInterval::Month, ymd("0202-01-01"), ymd("2025-01-31"), &[]).unwrap(),
        b.l.net_worth_report(ReportInterval::Month, ymd("0202-01-01"), ymd("2025-01-31"), &[]).unwrap(),
    ] {
        assert!(r.columns.len() > 241 && r.rows.is_empty());
    }

    let all = b.l.all_dates(ymd("2025-12-24")).unwrap();
    assert_eq!((all.from, all.to), (ymd("2024-11-15"), ymd("2025-12-24")));
    assert_eq!(b.l.all_dates(ymd("2025-01-31")).unwrap().to, ymd("2025-05-05"));
}

#[test]
fn comparison_difference_and_percent() {
    let b = books();
    let run = |c, today: &str| b.l.comparison_report(SummaryBy::Category, c, ymd(today), &[]).unwrap();
    let r = run(ReportCompare::LastYearToYearBefore, "2026-02-03");
    assert_eq!(labels(&r), [("".into(), "2024-01-01".into(), "2024-12-31".into()), ("".into(), "2025-01-01".into(), "2025-12-31".into())]);
    let got: Vec<_> = r.rows.iter().filter_map(|r| r.change.as_ref().map(|c| format!("{} {:?} {} {}", r.name, r.cents, c.cents, c.percent))).collect();
    assert_eq!(
        got,
        [
            "Paycheck [100000, 120000] 20000 20.0%",
            "Uncategorized [5000, -500] -5500 -110.0%",
            "Total Income [105000, 119500] 14500 13.8%",
            // Spending went up: below 0 for the wallet, up in percent.
            "Auto [-4000, -7000] -3000 75.0%",
            "Fuel [-4000, -6000] -2000 50.0%",
            "food [0, -3200] -3200 –",
            "Total Expenses [-4000, -10200] -6200 155.0%",
            "Total [101000, 109300] 8300 8.2%",
        ]
    );
    assert!(r.rows.iter().all(|r| r.change.is_none() == (r.kind == ReportTableRowKind::Heading)));

    let r = run(ReportCompare::MonthToLastMonth, "2025-01-10");
    assert_eq!(labels(&r), [("".into(), "2024-12-01".into(), "2024-12-31".into()), ("".into(), "2025-01-01".into(), "2025-01-10".into())]);
    // Less spending is good and a smaller percent.
    let fuel = r.rows.iter().find(|r| r.name == "Fuel").unwrap();
    assert_eq!(fuel.change, Some(ReportChange { cents: 4_000, percent: "-100.0%".into() }));

    let r = run(ReportCompare::YearToDateToLastYear, "2024-02-29");
    assert_eq!(labels(&r), [("".into(), "2023-01-01".into(), "2023-02-28".into()), ("".into(), "2024-01-01".into(), "2024-02-29".into())]);
    assert!(r.rows.is_empty());
}

#[test]
fn net_worth_at_the_end_of_each_period() {
    let b = books();
    let run = |from: &str, to: &str, accounts: &[i64]| b.l.net_worth_report(ReportInterval::Quarter, ymd(from), ymd(to), accounts).unwrap();
    let r = run("2024-10-01", "2025-05-31", &[]);
    assert_eq!(
        shown(&r),
        [
            "H0 Assets []",
            "H1 Bank Accounts []",
            "E2 Checking [96000, 221000, 208800]",
            // Closed since, but it had a balance.
            "E2 Old Savings [5000, 0, 0]",
            "S1 Total Bank Accounts [101000, 221000, 208800]",
            // The card with a balance in your favor at the end.
            "H1 Credit Card Accounts []",
            "E2 Visa [0, 0, 1500]",
            "S1 Total Credit Card Accounts [0, 0, 1500]",
            "S0 Total Assets [101000, 221000, 210300]",
            "H0 Liabilities []",
            "H1 Credit Card Accounts []",
            "E2 Visa [0, -4500, 0]",
            "S1 Total Credit Card Accounts [0, -4500, 0]",
            "S0 Total Liabilities [0, -4500, 0]",
            "T0 Net Worth [101000, 216500, 210300]",
        ]
    );
    assert_eq!(r.chart_cents, [101_000, 216_500, 210_300]);
    // The same as the Dashboard on every day, and as Balances on the last one.
    let days: Vec<_> = r.columns.iter().map(|c| c.to).collect();
    for (i, p) in b.l.balance_history(&days, &[]).unwrap().iter().enumerate() {
        let total = |name: &str| r.rows.iter().find(|r| r.name == name).unwrap().cents[i];
        assert_eq!((total("Total Assets"), total("Total Liabilities")), (p.assets_cents, p.liabilities_cents));
    }
    let sum: i64 = [b.chk, b.card, b.old].iter().map(|a| b.l.balance_as_of(*a, days[2]).unwrap()).sum();
    assert_eq!(r.rows.last().unwrap().cents[2], sum);

    // Once it is empty in every column, the closed account is gone. One account only: the others are gone too.
    assert!(!run("2025-04-01", "2025-05-31", &[]).rows.iter().any(|r| r.name == "Old Savings"));
    let r = run("2025-04-01", "2025-05-31", &[b.chk]);
    assert_eq!(r.rows.iter().filter(|r| r.depth == 2).map(show).collect::<Vec<_>>(), ["E2 Checking [208800]"]);
}
