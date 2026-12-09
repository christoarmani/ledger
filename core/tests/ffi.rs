use chrono::NaiveDate;
use ledger_core::ffi::LedgerFile;
use ledger_core::*;

#[test]
fn register_lines_name_categories_transfers_and_splits() {
    let dir = tempfile::tempdir().unwrap();
    let f = LedgerFile::create(dir.path().join("t.ldg").to_string_lossy().into()).unwrap();
    let chk = f.create_account("Checking".into(), AccountKind::Checking).unwrap();
    let sav = f.create_account("Savings".into(), AccountKind::Savings).unwrap();
    let auto = f.create_category(None, "Auto".into(), false, String::new()).unwrap();
    let fuel = f.create_category(Some(auto), "Fuel".into(), false, String::new()).unwrap();
    let d = NaiveDate::from_ymd_opt(2026, 3, 1).unwrap();
    let txn = |splits: Vec<SplitInput>| TxnInput {
        account_id: chk, date: d, chk_no: String::new(), payee: "P".into(), memo: String::new(), cleared: Cleared::None, splits,
    };
    let line = |c: Option<i64>, t: Option<i64>, a: i64| SplitInput { category_id: c, transfer_account_id: t, amount_cents: a, memo: String::new() };
    f.add_transaction(txn(vec![line(Some(fuel), None, -4000)])).unwrap();
    f.add_transaction(txn(vec![line(None, Some(sav), -1000)])).unwrap();
    f.add_transaction(txn(vec![line(Some(fuel), None, -500), line(None, Some(sav), -500)])).unwrap();
    f.add_transaction(txn(vec![line(None, None, 10_000)])).unwrap();
    let lines = f.register_lines(chk).unwrap();
    let cats: Vec<&str> = lines.iter().map(|l| l.category.as_str()).collect();
    assert_eq!(cats, ["Auto:Fuel", "[Savings]", "--Split--", ""]);
    assert_eq!(lines.last().unwrap().balance_cents, 4_000);
    assert_eq!(lines.len(), f.register(chk).unwrap().len());
}

#[test]
fn dashboard_export_uses_the_formula_guard() {
    let dir = tempfile::tempdir().unwrap();
    let path = dir.path().join("card.csv");
    let row = |a: &str, b: &str| vec![a.to_string(), b.to_string()];
    let rows = vec![row("Payee", "Spending"), row("=1+1", "-1,234.56"), row("\tTAB", "5.00"), row("\rCR", "-x"), row("Café, \"Ltd\"", "0.00")];
    ledger_core::ffi::write_csv(path.to_string_lossy().into(), rows).unwrap();
    let text = std::fs::read_to_string(&path).unwrap();
    assert_eq!(
        text,
        "\u{feff}Payee,Spending\r\n'=1+1,\"-1,234.56\"\r\n'\tTAB,5.00\r\n\"'\rCR\",'-x\r\n\"Café, \"\"Ltd\"\"\",0.00\r\n"
    );
}
