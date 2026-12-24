use chrono::NaiveDate;
use ledger_core::qif::{self, AccountKind, Cleared, QifAccount, QifFile, QifTarget};

fn sample() -> QifFile {
    qif::parse(include_bytes!("fixtures/sample.qif"))
}

fn acct<'a>(f: &'a QifFile, name: &str) -> &'a QifAccount {
    f.accounts.iter().find(|a| a.name == name).unwrap()
}

fn d(y: i32, m: u32, day: u32) -> NaiveDate {
    NaiveDate::from_ymd_opt(y, m, day).unwrap()
}

fn xfer(name: &str) -> QifTarget {
    QifTarget::Transfer(name.into())
}

#[test]
fn accounts_kinds_counts_and_balances() {
    let f = sample();
    let expected = [
        ("Checking", AccountKind::Bank, 16, 25_294),
        ("Rainy Day Savings", AccountKind::Bank, 4, 80_125),
        ("Vacation Savings", AccountKind::Bank, 5, 30_000),
        ("Visa Card", AccountKind::CCard, 4, -14_347),
        ("Wallet", AccountKind::Cash, 2, 5_525),
        ("House", AccountKind::OthA, 2, 25_100_000),
        ("Brokerage IRA", AccountKind::Invst, 0, 0),
    ];
    assert_eq!(f.accounts.len(), expected.len());
    for (a, (name, kind, n, bal)) in f.accounts.iter().zip(expected) {
        assert_eq!(a.name, name);
        assert_eq!(a.kind, kind, "{name}");
        assert_eq!(a.transactions.len(), n, "{name}");
        assert_eq!(a.transactions.iter().map(|t| t.amount_cents).sum::<i64>(), bal, "{name}");
    }
}

#[test]
fn categories_memorized_unknowns() {
    let f = sample();
    assert_eq!(f.categories.len(), 15);
    assert_eq!(f.categories.iter().filter(|c| c.income).count(), 2);
    let prem = f.categories.iter().find(|c| c.name == "Auto:Fuel:Premium").unwrap();
    assert!(!prem.income);
    assert_eq!(prem.description.as_deref(), Some("Top-grade fuel"));

    assert_eq!(f.memorized.len(), 4);
    let kinds: Vec<_> = f.memorized.iter().map(|m| m.kind.as_str()).collect();
    assert_eq!(kinds, ["P", "C", "D", "P"]);
    let split = &f.memorized[3];
    assert_eq!(split.payee.as_deref(), Some("Split Mart"));
    assert_eq!(split.amount_cents, -8000);
    assert_eq!(split.splits.len(), 2);
    assert_eq!(split.splits[0].target, QifTarget::Category("Groceries".into()));
    assert_eq!(split.splits[0].amount_cents, -6000);
    assert_eq!(f.memorized[2].amount_cents, 250_000);

    let unk: Vec<_> = f.unknown_sections.iter().map(|(k, v)| (k.as_str(), *v)).collect();
    assert_eq!(unk, [("Type:Class", 1), ("Type:Invst", 2)]);
    let ign: Vec<_> = f.ignored_fields.iter().map(|(k, v)| (k.as_str(), *v)).collect();
    assert_eq!(ign, [("Account:L", 1), ("Type:Bank:A", 2), ("Type:Cat:T", 1)]);
    assert_eq!(f.warnings.len(), 1, "{:?}", f.warnings);
    assert!(f.warnings[0].contains(": The two amounts differ ("), "{:?}", f.warnings);
}

#[test]
fn checking_details() {
    let f = sample();
    let t = &acct(&f, "Checking").transactions;
    // opening balance
    assert_eq!(t[0].category, xfer("Checking"));
    assert_eq!(t[0].cleared, Cleared::Reconciled);
    // é decoded, T wins over U
    assert_eq!(t[1].payee.as_deref(), Some("Café Olé"));
    assert_eq!(t[1].amount_cents, -1250);
    assert_eq!(t[1].cleared, Cleared::Cleared);
    assert_eq!(t[1].date, d(2026, 1, 5));
    // three identical same-day transfers
    for x in &t[3..6] {
        assert_eq!((x.date, x.amount_cents, &x.category), (d(2026, 1, 15), -5000, &xfer("Vacation Savings")));
    }
    // split with two transfer lines
    let s = &t[6].splits;
    assert_eq!(s.len(), 3);
    assert_eq!((&s[0].target, s[0].amount_cents), (&xfer("Rainy Day Savings"), -10_000));
    assert_eq!((&s[1].target, s[1].amount_cents), (&xfer("Vacation Savings"), -15_000));
    assert_eq!(s[1].memo.as_deref(), Some("Beach trip"));
    assert_eq!(t[7].cleared, Cleared::Cleared); // "c"
    // void
    assert!(t[8].void);
    assert_eq!(t[8].payee.as_deref(), Some("Hardware Barn"));
    assert_eq!(t[8].chk_no.as_deref(), Some("1001"));
    assert_eq!(t[8].amount_cents, 0);
    // short split gets uncategorized remainder
    let s = &t[9].splits;
    assert_eq!(s.len(), 3);
    assert_eq!((&s[2].target, s[2].amount_cents), (&QifTarget::None, -1000));
    assert_eq!(s.iter().map(|x| x.amount_cents).sum::<i64>(), t[9].amount_cents);
    // transfer to missing account
    assert_eq!(t[12].category, xfer("Old Brokerage"));
    assert!(f.accounts.iter().all(|a| a.name != "Old Brokerage"));
    // class stripped, 3 deep
    assert_eq!(t[13].category, QifTarget::Category("Auto:Fuel:Premium".into()));
    // pre-2000 and 4-digit year, comma amount
    assert_eq!(t[14].date, d(1999, 12, 31));
    assert_eq!((t[15].date, t[15].amount_cents), (d(2026, 2, 1), -123_456));
}

#[test]
fn transfers_present_from_both_sides() {
    let f = sample();
    let has = |a: &str, date, cents, other: &str| {
        acct(&f, a).transactions.iter().filter(|t| t.date == date && t.amount_cents == cents && t.category == xfer(other)).count()
    };
    assert_eq!(has("Checking", d(2026, 1, 10), -20_000, "Rainy Day Savings"), 1);
    assert_eq!(has("Rainy Day Savings", d(2026, 1, 10), 20_000, "Checking"), 1);
    assert_eq!(has("Checking", d(2026, 1, 15), -5_000, "Vacation Savings"), 3);
    assert_eq!(has("Vacation Savings", d(2026, 1, 15), 5_000, "Checking"), 3);
    assert_eq!(has("Checking", d(2026, 1, 27), -15_000, "Visa Card"), 1);
    assert_eq!(has("Visa Card", d(2026, 1, 27), 15_000, "Checking"), 1);
    assert_eq!(has("Checking", d(2026, 1, 28), -100_000, "House"), 1);
    assert_eq!(has("House", d(2026, 1, 28), 100_000, "Checking"), 1);
    // mirrors of the split's transfer lines
    assert_eq!(has("Rainy Day Savings", d(2026, 1, 20), 10_000, "Checking"), 1);
    assert_eq!(has("Vacation Savings", d(2026, 1, 20), 15_000, "Checking"), 1);
}

#[test]
fn garbage_is_not_fatal() {
    let f = qif::parse(b"!Type:Bank\nDnot a date\nT1\n^\nD1/1'26\nTabc\nZx\n^\n!Type:Weird\nNx\n^\n");
    assert_eq!(f.accounts.len(), 1);
    assert_eq!(f.accounts[0].transactions.len(), 1);
    assert_eq!(f.unknown_sections["Type:Weird"], 1);
    assert_eq!(f.ignored_fields["Type:Bank:Z"], 1);
    assert_eq!(f.warnings.len(), 4);
}

/// The lines a person reads after an import, in the words Chris approved (2026-12-23).
#[test]
fn warnings_are_plain_english() {
    let f = qif::parse(
        b"!Type:Bank\nD13/45/20\nT1\n^\nD1/1'26\nT12x.50\n^\nD1/2'26\nT1,012.50\nU12.00\n!Account\nTBank\n^\n!Type:Memorized\nPShop\n^\n",
    );
    assert_eq!(
        f.warnings,
        [
            "Line 2: The date \u{201c}13/45/20\u{201d} can\u{2019}t be read.",
            "Line 2: This entry has no valid date, so it was left out.",
            "Line 6: The amount \u{201c}12x.50\u{201d} can\u{2019}t be read, so it was entered as 0.",
            "Line 5: This entry comes before any account, so it went into \u{201c}Unnamed Account\u{201d}.",
            "Line 11: This entry isn\u{2019}t closed properly in the file.",
            "Line 8: The two amounts differ (1,012.50 and 12.00). Ledger used 1,012.50.",
            "Line 12: This account has no name.",
            "Line 15: This memorized payee has no type.",
        ]
    );
}
