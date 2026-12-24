//! Card statement import. Every row here is made up.
use chrono::NaiveDate;
use ledger_core::statement::{read_card_csv, PayeeMatch};
use ledger_core::{AccountKind, Cleared, Error, Ledger, SplitInput, TxnInput};

fn ymd(y: i32, m: u32, d: u32) -> NaiveDate {
    NaiveDate::from_ymd_opt(y, m, d).unwrap()
}

const AMEX: &str = "Date,Description,Amount\n\
10/15/2026,AplPay PADDLE.NET* XYZTOWN             NY,30.00\n\
10/14/2026,SHOP               SMALLTOWN           MI,5.07\n\
10/14/2026,BIG MARKET NA  PA,102.73\n\
10/13/2026,NEW PLACE 123      OTHERTOWN           MI,9.99\n\
10/05/2026,MOBILE PAYMENT - THANK YOU,-500.00\n\
10/04/2026,BIG MARKET NA  PA,-12.50";

const CAPONE: &str = "Transaction Date,Posted Date,Card No.,Description,Category,Debit,Credit\n\
2026-09-28,2026-09-28,0000,CAPITAL ONE AUTOPAY PYMT,Payment/Credit,,200.00\n\
2026-09-22,2026-09-22,0000,DESIGNAPP,Internet,20.00,\n\
2026-09-08,2026-09-09,0000,CLOUDHOST,Merchandise,10.46,\n\
2026-09-08,2026-09-09,0000,CLOUDHOST,Merchandise,10.46,\n\
2026-09-05,2026-09-06,0000,DESIGNAPP,Merchandise,,20.00\n";

struct F {
    _d: tempfile::TempDir,
    l: Ledger,
    card: i64,
    food: i64,
    home: i64,
}

fn setup() -> F {
    let d = tempfile::tempdir().unwrap();
    let mut l = Ledger::create(d.path().join("T.ldg")).unwrap();
    let card = l.create_account("Card", AccountKind::Credit).unwrap();
    let food = l.create_category(None, "Food", false, "").unwrap();
    let home = l.create_category(None, "Home", false, "").unwrap();
    let mut add = |payee: &str, cat: i64| {
        l.add_transaction(&TxnInput {
            account_id: card,
            date: ymd(2026, 8, 1),
            chk_no: String::new(),
            payee: payee.into(),
            memo: String::new(),
            cleared: Cleared::Cleared,
            splits: vec![SplitInput { category_id: Some(cat), amount_cents: -100, ..Default::default() }],
        })
        .unwrap();
    };
    add("Paddle", home);
    add("Paddle", home);
    add("Big Market", food);
    add("Big Market", home);
    add("Burger Spot", food);
    F { _d: d, l, card, food, home }
}

#[test]
fn the_filled_category_is_the_only_one_ever_used() {
    let mut f = setup();
    let other = f.l.create_account("Checking", AccountKind::Checking).unwrap();
    let mut add = |payee: &str, split: SplitInput| {
        f.l.add_transaction(&TxnInput {
            account_id: f.card, date: ymd(2026, 8, 2), chk_no: String::new(), payee: payee.into(), memo: String::new(), cleared: Cleared::None, splits: vec![split],
        }).unwrap()
    };
    add("BURGER SPOT", SplitInput { category_id: Some(f.food), amount_cents: -1, ..Default::default() });
    add("Burger Spot", SplitInput { amount_cents: -1, ..Default::default() });
    add("Paddle", SplitInput { transfer_account_id: Some(other), amount_cents: -1, ..Default::default() });
    let voided = add("Burger Spot", SplitInput { category_id: Some(f.home), amount_cents: -1, ..Default::default() });
    f.l.set_void(voided, true, false).unwrap();
    let p = f.l.preview_statement_text(f.card, "Date,Description,Amount\n10/01/2026,BURGER SPOT NY,5.00\n10/02/2026,PADDLE NY,5.00\n10/03/2026,NOBODY,5.00\n").unwrap();
    let got: Vec<_> = p.lines.iter().map(|l| l.category_id).collect();
    assert_eq!(got, [Some(f.food), None, None], "other capitals, uncategorized and void entries don't count; a transfer does");
    assert_eq!(f.l.payee_category(" burger spot ").unwrap(), Some(f.food));
    assert_eq!(f.l.payee_category("Paddle").unwrap(), None);
}

#[test]
fn reads_both_layouts() {
    let a = read_card_csv(AMEX).unwrap();
    assert_eq!(a.len(), 6);
    assert_eq!((a[0].date, a[0].amount_cents, a[0].bank_name.as_str()), (ymd(2026, 10, 15), -3000, "AplPay PADDLE.NET* XYZTOWN NY"));
    assert!(a[4].is_payment);
    assert_eq!((a[5].amount_cents, a[5].is_payment), (1250, false), "a refund is money back, kept");
    let c = read_card_csv(CAPONE).unwrap();
    assert_eq!(c.len(), 5);
    assert!(c[0].is_payment);
    assert_eq!((c[1].date, c[1].amount_cents), (ymd(2026, 9, 22), -2000), "Transaction Date, Debit is a charge");
    assert_eq!(c[4].amount_cents, 2000, "Credit is a refund");
    let other = read_card_csv("Date,Description,Amount\n10/01/2026,AUTOPAY PAYMENT - THANK YOU,-9.00\n10/01/2026,ONLINE PAYMENT - THANK YOU,-9.00\n\
        Transaction Date,x,x\n").err();
    assert!(other.is_some(), "a second header line is not a statement line");
    let p = read_card_csv("Date,Description,Amount\n10/01/2026,AUTOPAY PAYMENT - THANK YOU,-9.00\n10/01/2026,ONLINE PAYMENT - THANK YOU,-9.00\n").unwrap();
    assert!(p.iter().all(|r| r.is_payment), "Amex's other payment wordings");
    // Without the dash too (Chris, 2026-12-24), at the end of the name only.
    let p = read_card_csv("Date,Description,Amount\n10/01/2026,Payment Thank You,-9.00\n10/01/2026,PAYMENT  THANK YOU,-9.00\n10/02/2026,PAYMENT THANK YOU CARDS,9.00\n10/02/2026,CITY WATER PAYMENT THANK YOU,45.00\n").unwrap();
    assert_eq!(p.iter().map(|r| r.is_payment).collect::<Vec<_>>(), [true, true, false, false], "a charge with that name is kept");
    let c1 = read_card_csv("Transaction Date,Posted Date,Card No.,Description,Category,Debit,Credit\n2026-09-01,,0,CAPITAL ONE MOBILE PYMT,Payment/Credit,,9.00\n").unwrap();
    assert!(c1[0].is_payment);
    assert!(matches!(read_card_csv("Name,Total\nx,1"), Err(Error::Invalid(_))));
    assert!(matches!(read_card_csv("Date,Description,Amount\n13/45/2026,X,1.00"), Err(Error::Invalid(m)) if m.contains("Line 2")));
}

#[test]
fn preview_matches_payees_and_fills_only_single_categories() {
    let mut f = setup();
    let p = f.l.preview_statement_text(f.card, AMEX).unwrap();
    assert_eq!((p.payments_skipped, p.duplicates_skipped, p.lines.len()), (1, 0, 5));
    let paddle = &p.lines[0];
    assert_eq!((paddle.payee.as_str(), paddle.matched, paddle.category_id), ("Paddle", PayeeMatch::Suggested, Some(f.home)));
    assert_eq!(paddle.link_name, "PADDLE.NET* XYZTOWN");
    let shop = &p.lines[1];
    assert_eq!((shop.payee.as_str(), shop.matched, shop.category_id), ("", PayeeMatch::New, None));
    let market = &p.lines[2];
    assert_eq!((market.payee.as_str(), market.category_id), ("Big Market", None), "used two categories: left for Chris");

    // Add needs every line answered.
    assert!(f.l.add_statement(f.card, &p.lines).is_err());
    let mut lines = p.lines.clone();
    lines[1].payee = "Burger Spot".into();
    lines[1].category_id = f.l.payee_category("Burger Spot").unwrap();
    assert_eq!(lines[1].category_id, Some(f.food));
    for l in &mut lines {
        l.payee = if l.payee.is_empty() { "New Place".into() } else { l.payee.clone() };
        l.category_id = l.category_id.or(Some(f.food));
    }
    let before = f.l.register(f.card).unwrap().len();
    assert_eq!(f.l.add_statement(f.card, &lines).unwrap(), 5);
    let reg = f.l.register(f.card).unwrap();
    assert_eq!(reg.len(), before + 5);
    assert!(reg.iter().filter(|r| r.txn.date >= ymd(2026, 10, 1)).all(|r| r.txn.cleared == Cleared::None), "added uncleared");
    assert_eq!(f.l.undo_label().unwrap().as_deref(), Some("Import Statement"));

    // Next time: links are Known, the same lines are skipped.
    let again = f.l.preview_statement_text(f.card, AMEX).unwrap();
    assert_eq!((again.duplicates_skipped, again.lines.len()), (5, 0));
    let later = "Date,Description,Amount\n11/02/2026,SHOP               SMALLTOWN           MI,3.71\n";
    let p2 = f.l.preview_statement_text(f.card, later).unwrap();
    assert_eq!((p2.lines[0].payee.as_str(), p2.lines[0].matched), ("Burger Spot", PayeeMatch::Known));
    let burger = f.l.payees("Burger Spot").unwrap()[0].id;
    assert_eq!(f.l.payee_bank_names(burger).unwrap(), ["SHOP SMALLTOWN"]);

    // One undo takes back the entries, links and history.
    f.l.undo().unwrap();
    assert_eq!(f.l.register(f.card).unwrap().len(), before);
    assert_eq!(f.l.preview_statement_text(f.card, AMEX).unwrap().lines.len(), 5);
    assert!(f.l.payee_bank_names(burger).unwrap().is_empty());
}

#[test]
fn twin_charges_in_one_file_both_come_in_once() {
    let mut f = setup();
    let p = f.l.preview_statement_text(f.card, CAPONE).unwrap();
    assert_eq!((p.payments_skipped, p.lines.len()), (1, 4));
    let lines: Vec<_> = p.lines.into_iter().map(|mut l| {
        l.payee = "Host".into();
        l.category_id = Some(f.home);
        l
    }).collect();
    f.l.add_statement(f.card, &lines[..2]).unwrap(); // DESIGNAPP and the first CLOUDHOST
    let again = f.l.preview_statement_text(f.card, CAPONE).unwrap();
    assert_eq!(again.duplicates_skipped, 2);
    assert_eq!(again.lines.iter().map(|l| l.bank_name.as_str()).collect::<Vec<_>>(), ["CLOUDHOST", "DESIGNAPP"], "the second twin still comes in");
    // A second window still holding the first preview can't add the same lines again.
    assert!(matches!(f.l.add_statement(f.card, &lines), Err(Error::Invalid(_))));
    f.l.add_statement(f.card, &lines[2..]).unwrap();
}

#[test]
fn links_follow_merge_and_go_with_delete() {
    let mut f = setup();
    let p = f.l.preview_statement_text(f.card, "Date,Description,Amount\n10/01/2026,SHOP     SMALLTOWN    MI,1.00\n").unwrap();
    let mut line = p.lines[0].clone();
    (line.payee, line.category_id) = ("Burger Place".into(), Some(f.food));
    f.l.add_statement(f.card, &[line]).unwrap();
    let place = f.l.payees("Burger Place").unwrap()[0].id;
    f.l.merge_payee(place, "Burger Spot").unwrap();
    let spot = f.l.payees("Burger Spot").unwrap()[0].id;
    assert_eq!(f.l.payee_bank_names(spot).unwrap(), ["SHOP SMALLTOWN"]);
    f.l.remove_bank_name("SHOP SMALLTOWN").unwrap();
    assert!(f.l.payee_bank_names(spot).unwrap().is_empty());
    f.l.undo().unwrap();
    f.l.delete_payee(spot).unwrap();
    assert!(f.l.payee_bank_names(spot).unwrap().is_empty());
    f.l.undo().unwrap();
    assert_eq!(f.l.payee_bank_names(spot).unwrap(), ["SHOP SMALLTOWN"]);
}

fn line_error(r: Result<Vec<ledger_core::statement::CardRow>, Error>) -> String {
    match r {
        Err(Error::Invalid(m)) => m,
        other => panic!("expected an error, got {other:?}"),
    }
}

#[test]
fn other_banks_layouts_are_refused() {
    // Same column names, other signs: these would come in with every amount backwards (R3-1).
    let chase = "Transaction Date,Post Date,Description,Category,Type,Amount,Memo\n10/01/2026,10/02/2026,GROCERY STORE,Groceries,Sale,-45.67,\n";
    let citi = "Status,Date,Description,Debit,Credit\nCleared,10/01/2026,GROCERY STORE,45.67,\n";
    for f in [chase, citi] {
        assert!(line_error(read_card_csv(f)).contains("isn’t one of those"), "{f}");
    }
}

#[test]
fn broken_lines_are_errors() {
    // A quote left open would swallow the rest of the file into one line (R3-2).
    let open = "Date,Description,Amount\n10/01/2026,SHOP,1.00\n10/02/2026,\"OPEN SHOP,2.00\n10/03/2026,OTHER,3.00\n";
    assert!(line_error(read_card_csv(open)).contains("Line 3"));
    assert!(line_error(read_card_csv("Date,Description,Amount\n10/01/2026,SHOP,\n")).contains("Line 2"), "a blank Amex amount");
    let both_blank = "Transaction Date,Posted Date,Card No.,Description,Category,Debit,Credit\n2026-09-22,2026-09-22,0000,DESIGNAPP,Internet,,\n";
    assert!(line_error(read_card_csv(both_blank)).contains("Line 2"), "Capital One with no Debit and no Credit");
    // A two-digit year is refused, not read as the year 26 (R3-3).
    assert!(line_error(read_card_csv("Date,Description,Amount\n10/15/26,SHOP,1.00\n")).contains("Line 2"));
}

#[test]
fn lines_of_only_commas_are_skipped() {
    // What a spreadsheet leaves at the end after a row is cleared (R3-4).
    let rows = read_card_csv("Date,Description,Amount\n10/01/2026,SHOP,1.00\n,,\n , , \n").unwrap();
    assert_eq!(rows.len(), 1);
}

#[test]
fn a_payee_in_other_capitals_is_the_existing_one() {
    let mut f = setup();
    let p = f.l.preview_statement_text(f.card, "Date,Description,Amount\n10/01/2026,SOMEWHERE NEW,1.00\n").unwrap();
    let mut line = p.lines[0].clone();
    (line.payee, line.category_id) = ("  paddle ".into(), Some(f.home));
    f.l.add_statement(f.card, &[line]).unwrap();
    let names: Vec<String> = f.l.payees("paddle").unwrap().into_iter().map(|p| p.name).collect();
    assert_eq!(names, ["Paddle"], "no second payee");
    let reg = f.l.register(f.card).unwrap();
    assert!(reg.iter().any(|r| r.txn.date == ymd(2026, 10, 1) && r.txn.payee == "Paddle"));
    let paddle = f.l.payees("Paddle").unwrap()[0].id;
    assert_eq!(f.l.payee_bank_names(paddle).unwrap(), ["SOMEWHERE NEW"], "the link goes to the existing payee");
}

fn typed_again(f: &mut F, day: u32) {
    let splits = vec![SplitInput { category_id: Some(f.food), amount_cents: -600, ..Default::default() }];
    f.l.add_transaction(&TxnInput { account_id: f.card, date: ymd(2026, 10, day), chk_no: String::new(), payee: "Typed".into(), memo: String::new(), cleared: Cleared::None, splits }).unwrap();
}

/// Release blocker 4: a charge already typed by hand came in a second time.
#[test]
fn marks_lines_typed_by_hand_already() {
    let mut f = setup();
    let mut typed = |day: u32, cents: i64| {
        let split = |c| SplitInput { category_id: Some(f.food), amount_cents: c, ..Default::default() };
        f.l.add_transaction(&TxnInput {
            account_id: f.card, date: ymd(2026, 10, day), chk_no: String::new(), payee: "Typed".into(), memo: String::new(), cleared: Cleared::None,
            splits: vec![split(cents + 100), split(-100)],
        }).unwrap()
    };
    typed(10, -500); // one entry, two lines of the same amount: only the closer one is marked
    typed(12, -700); // three days off
    typed(12, -800); // four days off
    let void = typed(20, -900);
    f.l.set_void(void, true, false).unwrap();
    let card = f.card;
    let marks = |l: &Ledger, text: &str| l.preview_statement_text(card, text).unwrap().lines.iter().map(|x| x.in_register).collect::<Vec<_>>();
    let text = "Date,Description,Amount\n10/08/2026,A,5.00\n10/11/2026,A,5.00\n10/15/2026,B,7.00\n10/16/2026,C,8.00\n10/20/2026,D,9.00\n10/10/2026,E,-5.00\n";
    assert_eq!(marks(&f.l, text), [false, true, true, false, false, false], "a refund isn't the charge");

    // Left out once, a line is remembered, and its entry (typed a day later here) doesn't stand for the next statement's charge.
    typed_again(&mut f, 28);
    let first = "Date,Description,Amount\n10/27/2026,G,6.00\n10/27/2026,H,1.00\n";
    let mut p = f.l.preview_statement_text(f.card, first).unwrap().lines;
    assert!(p[0].in_register && !p[1].in_register);
    let left = p.remove(0);
    (p[0].payee, p[0].category_id) = ("Shop".into(), Some(f.food));
    assert_eq!(f.l.add_statement_except(f.card, &p, &[left]).unwrap(), 1);
    assert_eq!(marks(&f.l, "Date,Description,Amount\n10/29/2026,G,6.00\n"), [false]);
    assert_eq!(f.l.preview_statement_text(f.card, first).unwrap().duplicates_skipped, 2);
    f.l.undo().unwrap();
    assert_eq!(marks(&f.l, first), [true, false]);

    // What an import made is no typed entry: the same amount the next day still comes in.
    let mut line = f.l.preview_statement_text(f.card, "Date,Description,Amount\n10/25/2026,F,3.00\n").unwrap().lines.remove(0);
    (line.payee, line.category_id) = ("Shop".into(), Some(f.food));
    f.l.add_statement(f.card, &[line]).unwrap();
    assert_eq!(marks(&f.l, "Date,Description,Amount\n10/26/2026,F,3.00\n"), [false]);
}

fn typed(f: &mut F, day: u32, cents: i64) -> i64 {
    let splits = vec![SplitInput { category_id: Some(f.food), amount_cents: cents, ..Default::default() }];
    f.l.add_transaction(&TxnInput { account_id: f.card, date: ymd(2026, 10, day), chk_no: String::new(), payee: "Typed".into(), memo: String::new(), cleared: Cleared::None, splits }).unwrap()
}

fn marks(f: &F, text: &str) -> Vec<bool> {
    f.l.preview_statement_text(f.card, text).unwrap().lines.iter().map(|x| x.in_register).collect()
}

/// Second review L2: four coffees typed on the 1st to the 4th, posted a day later each. The fourth came in again.
#[test]
fn a_run_of_equal_charges_posted_a_day_late_is_all_recognized() {
    let mut f = setup();
    for day in 1..=4 {
        typed(&mut f, day, -400);
    }
    let text = "Date,Description,Amount\n10/02/2026,COFFEE,4.00\n10/03/2026,COFFEE,4.00\n10/04/2026,COFFEE,4.00\n10/05/2026,COFFEE,4.00\n";
    assert_eq!(marks(&f, text), [true; 4]);
    // The other way round, and with one more line than entries: the one too far from any entry is the new one.
    assert_eq!(marks(&f, "Date,Description,Amount\n10/12/2026,COFFEE,4.00\n10/03/2026,COFFEE,4.00\n10/05/2026,COFFEE,4.00\n10/04/2026,COFFEE,4.00\n10/02/2026,COFFEE,4.00\n"), [false, true, true, true, true]);
}

/// Second review L10: an earlier statement's line at the edge of the dates read took the entry typed for this statement's
/// line, because its own entry was just outside them.
#[test]
fn an_entry_at_the_edge_of_the_dates_belongs_to_the_right_line() {
    let mut f = setup();
    typed(&mut f, 1, -400);
    let old = "Date,Description,Amount\n10/04/2026,COFFEE,4.00\n";
    let p = f.l.preview_statement_text(f.card, old).unwrap().lines;
    assert!(p[0].in_register);
    let mut other = f.l.preview_statement_text(f.card, "Date,Description,Amount\n10/04/2026,OTHER,1.00\n").unwrap().lines;
    (other[0].payee, other[0].category_id) = ("Shop".into(), Some(f.food));
    f.l.add_statement_except(f.card, &other, &p).unwrap();
    typed(&mut f, 7, -400);
    assert_eq!(marks(&f, "Date,Description,Amount\n10/10/2026,COFFEE,4.00\n"), [true]);
}

/// Second review L4: the register changed while the Import Statement window was open.
#[test]
fn add_checks_the_register_again() {
    let mut f = setup();
    typed(&mut f, 10, -500);
    let text = "Date,Description,Amount\n10/10/2026,A,5.00\n10/20/2026,B,7.00\n";
    let preview = |f: &F| {
        let mut p = f.l.preview_statement_text(f.card, text).unwrap().lines;
        assert_eq!((p[0].in_register, p[1].in_register), (true, false));
        let left = p.remove(0);
        (p[0].payee, p[0].category_id) = ("Shop".into(), Some(f.food));
        (p, left)
    };
    let changed = |r: Result<u32, Error>| assert!(r.unwrap_err().to_string().starts_with("The register changed while this window was open."));
    let entries = |f: &F| f.l.register(f.card).unwrap().len();

    // B typed by hand meanwhile: adding it would enter it twice.
    let (add, left) = preview(&f);
    let b = typed(&mut f, 21, -700);
    let n = entries(&f);
    changed(f.l.add_statement_except(f.card, &add, std::slice::from_ref(&left)));
    assert_eq!(entries(&f), n, "nothing was added");
    f.l.delete_transaction(b, true).unwrap();

    // A's entry deleted meanwhile: A would be remembered as entered, and never come in again.
    let a = f.l.register(f.card).unwrap().iter().find(|r| r.txn.payee == "Typed").unwrap().txn.id;
    f.l.delete_transaction(a, true).unwrap();
    changed(f.l.add_statement_except(f.card, &add, std::slice::from_ref(&left)));
    assert_eq!(marks(&f, text), [false, false], "A comes in with the next import");
    f.l.undo().unwrap();

    // Changes that don't touch these lines are fine, and so is adding a marked line anyway.
    typed(&mut f, 12, -4200);
    assert_eq!(f.l.add_statement_except(f.card, &add, &[left]).unwrap(), 1);
    let mut marked = f.l.preview_statement_text(f.card, "Date,Description,Amount\n10/12/2026,C,42.00\n").unwrap().lines;
    assert!(marked[0].in_register);
    (marked[0].payee, marked[0].category_id) = ("Shop".into(), Some(f.food));
    assert_eq!(f.l.add_statement(f.card, &marked).unwrap(), 1);
}

/// Deep hunt 3: another bank's file with Amex's three column names has charges as minus. Every amount came in backwards.
#[test]
fn a_file_that_is_mostly_refunds_is_pointed_out() {
    let f = setup();
    let ask = |text: &str| f.l.preview_statement_text(f.card, text).unwrap().mostly_refunds;
    let mostly = "Date,Description,Amount\n12/10/2026,COFFEE,-4.00\n12/11/2026,GAS,-30.00\n12/12/2026,REFUND,5.00\n";
    assert!(ask(mostly));
    // Import anyway: the lines are there, as an Amex file has them (Chris, 2026-12-23).
    let cents: Vec<i64> = f.l.preview_statement_text(f.card, mostly).unwrap().lines.iter().map(|x| x.amount_cents).collect();
    assert_eq!(cents, [400, 3000, -500]);
    // An app that doesn't ask yet (Windows) still gets a refusal, not amounts that may be backwards.
    let path = f._d.path().join("mostly.csv");
    std::fs::write(&path, mostly).unwrap();
    assert!(matches!(f.l.preview_statement(f.card, &path), Err(Error::Invalid(m)) if m.starts_with("Ledger reads American Express")));
    assert!(f.l.preview_statement_asking(f.card, &path).unwrap().mostly_refunds);
    // Payments don't count, and neither does a refund or two among charges.
    assert!(!ask("Date,Description,Amount\n12/10/2026,COFFEE,4.00\n12/11/2026,GAS,-30.00\n12/12/2026,MOBILE PAYMENT - THANK YOU,-500.00\n"));
    let capital_one = "Transaction Date,Description,Debit,Credit\n2026-12-10,A,,1.00\n2026-12-11,B,,2.00\n2026-12-12,C,,3.00\n";
    assert!(!ask(capital_one), "Capital One says which is which in its own columns");
    assert!(!ask("Date,Description,Amount\n12/10/2026,SHOP,-12.50\n"), "a month with only a refund");
}
