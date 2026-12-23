use chrono::NaiveDate;
use ledger_core::import::import_qif;
use ledger_core::*;
use std::path::Path;

fn fixture() -> &'static Path {
    Path::new(concat!(env!("CARGO_MANIFEST_DIR"), "/tests/fixtures/sample.qif"))
}

fn today() -> NaiveDate {
    NaiveDate::from_ymd_opt(2026, 12, 1).unwrap()
}

fn import(dir: &tempfile::TempDir, name: &str) -> (Ledger, ledger_core::import::ImportReport) {
    import_qif(fixture(), &dir.path().join(name), Some(&dir.path().join(format!("{name}.txt"))), today()).unwrap()
}

#[test]
fn fixture_import_balances_pairs_and_placeholders() {
    let dir = tempfile::tempdir().unwrap();
    let (l, r) = import(&dir, "A.ldg");
    let bal = |name: &str| r.accounts.iter().find(|a| a.name == name).unwrap_or_else(|| panic!("{name}"));
    // Hand-computed in docs/QIF.md (sum of T per account).
    assert_eq!(bal("Checking").ending_balance_cents, 25_294);
    assert_eq!(bal("Rainy Day Savings").ending_balance_cents, 80_125);
    assert_eq!(bal("Vacation Savings").ending_balance_cents, 30_000);
    assert_eq!(bal("Visa Card").ending_balance_cents, -14_347);
    assert_eq!(bal("Wallet").ending_balance_cents, 5_525);
    assert_eq!(bal("Rainy Day Savings").kind, "savings");
    assert_eq!(bal("Visa Card").kind, "credit");
    // 1/10 one pair, 1/15 three identical pairs, 1/20 two split lines, 1/27 card payment.
    assert_eq!(r.transfer_pairs, 7);
    assert!(bal("House").placeholder && bal("Old Brokerage").placeholder);
    assert_eq!(r.transfers_to_unsupported, 1);
    assert_eq!(r.transfers_to_missing, 1);
    assert_eq!(r.transfers_unmatched_other, 0);
    assert_eq!(bal("Checking").unmatched_transfers, 2);
    assert_eq!(r.skipped_accounts.len(), 2, "House (Oth A) and Brokerage IRA (Invst)");
    assert!(l.accounts().unwrap().iter().any(|a| a.name == "House" && a.closed));
    assert_eq!(l.check_consistency().unwrap().unmatched_transfers, 2);
    assert_eq!(r.memorized_payees, 4);
    assert!(r.categories >= 16, "15 from the list plus Opening Balance");
    // Placeholder registers hold nothing of their own; Checking still counts the transfers out.
    assert_eq!(bal("House").ending_balance_cents, 0);
    assert!(dir.path().join("A.ldg.txt").exists());
}

#[test]
fn importing_twice_gives_identical_registers() {
    let dir = tempfile::tempdir().unwrap();
    let (a, _) = import(&dir, "A.ldg");
    let (b, _) = import(&dir, "B.ldg");
    type Row = (String, String, i64, i64, String);
    let regs = |l: &Ledger| -> Vec<Vec<Row>> {
        l.accounts()
            .unwrap()
            .iter()
            .map(|acc| {
                l.register(acc.id)
                    .unwrap()
                    .into_iter()
                    .map(|r| (r.txn.date.to_string(), r.txn.payee, r.txn.amount_cents, r.balance_cents, r.txn.chk_no))
                    .collect()
            })
            .collect()
    };
    assert_eq!(regs(&a), regs(&b));
}

#[test]
fn import_refuses_existing_file() {
    let dir = tempfile::tempdir().unwrap();
    let _ = import(&dir, "A.ldg");
    assert!(import_qif(fixture(), &dir.path().join("A.ldg"), None, today()).is_err());
}

#[test]
fn imported_payees_remember_their_transfer_account() {
    let dir = tempfile::tempdir().unwrap();
    let qif = "!Option:AutoSwitch\n!Account\nNChecking\nTBank\n^\nNSavings\nTBank\n^\n!Clear:AutoSwitch\n!Account\nNChecking\nTBank\n^\n\
               !Type:Bank\nD1/5/2026\nT-50.00\nPMonthly Transfer\nL[Savings]\n^\nD1/6/2026\nT-20.00\nPUsed Transfer\nL[Savings]\n^\n\
               !Type:Memorized\nKP\nPMonthly Transfer\nT-50.00\nL[Savings]\n^\n";
    let (l, _) = ledger_core::import::import_bytes(qif.as_bytes(), &dir.path().join("T.ldg"), None, today()).unwrap();
    let savings = l.accounts().unwrap().into_iter().find(|a| a.name == "Savings").unwrap().id;
    for name in ["Monthly Transfer", "Used Transfer"] {
        assert_eq!(l.payee_defaults(name).unwrap().unwrap().transfer_account_id, Some(savings), "{name}");
    }
}

#[test]
fn a_failed_import_leaves_no_file_behind() {
    let dir = tempfile::tempdir().unwrap();
    let out = dir.path().join("A.ldg");
    assert!(import_qif(fixture(), &out, Some(&dir.path().join("missing").join("details.txt")), today()).is_err());
    assert!(!out.exists());
    import_qif(fixture(), &out, None, today()).unwrap();
}

fn import_text(qif: &str) -> (tempfile::TempDir, Ledger, ledger_core::import::ImportReport) {
    let dir = tempfile::tempdir().unwrap();
    let (l, r) = ledger_core::import::import_bytes(qif.as_bytes(), &dir.path().join("T.ldg"), None, today()).unwrap();
    (dir, l, r)
}

/// Deep hunt 4: a file that isn't Quicken's own writes 12/15/26 for 2026. It comes in as 1926, and the check window says so.
#[test]
fn entries_dated_long_ago_are_pointed_out() {
    let (_d, l, r) = import_text("!Account\nNChecking\nTBank\n^\n!Type:Bank\nD12/15/26\nT-4.00\nPCoffee\n^\nD1/5/88\nT-1.00\nPOld\n^\n");
    assert_eq!(l.register(l.accounts().unwrap()[0].id).unwrap()[0].txn.date, NaiveDate::from_ymd_opt(1926, 12, 15).unwrap());
    assert_eq!(r.warnings, ["1 entry is dated before 1946. A date like 12/15/26 is read as 1926, as Quicken writes it."]);
    let (_d, _l, r) = import_text("!Account\nNChecking\nTBank\n^\n!Type:Bank\nD12/15'26\nT-4.00\nPCoffee\n^\n");
    assert!(r.warnings.is_empty(), "Quicken's own way of writing 2026");
}

/// Deep hunt 6: an account record without its type line was left out of the import.
#[test]
fn an_account_without_a_type_line_takes_it_from_its_entries() {
    let (_d, l, r) = import_text("!Account\nNChecking\n^\n!Type:Bank\nD12/15'26\nT-4.00\nPCoffee\n^\n!Account\nNVisa\n^\n!Type:CCard\nD12/15'26\nT-9.00\nPShop\n^\n");
    assert!(r.skipped_accounts.is_empty());
    let kinds: Vec<_> = l.accounts().unwrap().into_iter().map(|a| (a.name, a.kind)).collect();
    assert_eq!(kinds, [("Checking".to_string(), AccountKind::Checking), ("Visa".to_string(), AccountKind::Credit)]);
    assert_eq!(l.ending_balance(l.accounts().unwrap()[0].id).unwrap(), -400);
}
