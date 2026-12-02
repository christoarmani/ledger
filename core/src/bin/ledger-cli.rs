//! Dev CLI for step 6 (real-data check). Prints only counts and match/mismatch, never names or amounts:
//! its output may be pasted into a chat. Details go to the --details file, for Chris to open himself.
//!
//!   ledger-cli import <file.qif> <out.ldg> --details private/import-details.txt [--expected private/expected.txt]
//!
//! expected.txt, one per line (blank lines and # comments ignored):
//!   <Account name exactly as in Quicken> = <ending balance, e.g. -1,234.56>
//!   payees = <memorized payee count>
//!   categories = <Quicken category count>

use ledger_core::import::import_qif;
use ledger_core::Money;
use std::path::PathBuf;
use std::time::Instant;

fn main() {
    if let Err(e) = run() {
        eprintln!("error: {e}");
        std::process::exit(1);
    }
}

fn run() -> Result<(), String> {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let usage = "usage: ledger-cli import <file.qif> <out.ldg> --details <file.txt> [--expected <file.txt>]";
    if args.len() < 3 || args[0] != "import" {
        return Err(usage.into());
    }
    let flag = |name: &str| args.iter().position(|a| a == name).and_then(|i| args.get(i + 1)).map(PathBuf::from);
    let details = flag("--details").ok_or(usage)?;
    let expected = flag("--expected");
    let today = chrono::Local::now().date_naive();

    let start = Instant::now();
    let (ledger, r) = import_qif(args[1].as_ref(), args[2].as_ref(), Some(&details), today).map_err(|e| e.to_string())?;
    println!("Imported in {:.1} s", start.elapsed().as_secs_f32());
    let real: Vec<_> = r.accounts.iter().filter(|a| !a.placeholder).collect();
    println!("Accounts imported: {}", real.len());
    println!("Accounts skipped (unsupported types): {}", r.skipped_accounts.len());
    println!("Placeholder accounts: {}", r.accounts.len() - real.len());
    println!("Transactions: {}", real.iter().map(|a| a.txn_count).sum::<i64>());
    println!("Transfer pairs: {}", r.transfer_pairs);
    println!("Unmatched transfers: to unsupported accounts {}, to missing accounts {}, other {}", r.transfers_to_unsupported, r.transfers_to_missing, r.transfers_unmatched_other);
    println!("Distinct payees: {}  Memorized payees: {}  Categories (incl. Opening Balance): {}", r.distinct_payees, r.memorized_payees, r.categories);
    println!("Parser warnings: {}", r.warnings.len());
    for (k, v) in &r.unknown_sections {
        println!("Ignored section {k}: {v}");
    }
    for (k, v) in &r.ignored_fields {
        println!("Ignored field {k}: {v}");
    }

    // Speed check (plan step 6.7).
    if let Some(big) = real.iter().max_by_key(|a| a.txn_count) {
        let t = Instant::now();
        let rows = ledger.register(big.id).map_err(|e| e.to_string())?;
        let ms = t.elapsed().as_secs_f64() * 1000.0;
        println!("Largest account: {} transactions, full register query {:.0} ms{}", rows.len(), ms, if ms > 100.0 { "  ** over 100 ms: add paging **" } else { "" });
    }

    let Some(exp) = expected else {
        println!("Balances: written to {} (no --expected file given)", details.display());
        return Ok(());
    };
    let text = std::fs::read_to_string(&exp).map_err(|e| format!("{}: {e}", exp.display()))?;
    let (mut ok, mut bad) = (0, 0);
    for (n, line) in text.lines().enumerate() {
        let line = line.trim();
        if line.is_empty() || line.starts_with('#') {
            continue;
        }
        let Some((name, value)) = line.rsplit_once('=') else {
            println!("expected.txt line {}: no '='", n + 1);
            continue;
        };
        let (name, value) = (name.trim(), value.trim());
        let label = format!("expected.txt line {}", n + 1);
        let matched = match name {
            "payees" => value.parse::<i64>().ok().map(|v| v == r.memorized_payees),
            "categories" => value.parse::<i64>().ok().map(|v| v == r.categories - 1),
            _ => match (real.iter().find(|a| a.name == name), Money::parse(value)) {
                (Some(a), Some(m)) => Some(a.ending_balance_cents == m.0),
                (None, _) => {
                    println!("{label}: account not found in the import");
                    bad += 1;
                    continue;
                }
                (_, None) => None,
            },
        };
        match matched {
            Some(true) => {
                ok += 1;
                println!("{label}: match");
            }
            Some(false) => {
                bad += 1;
                println!("{label}: MISMATCH");
            }
            None => println!("{label}: can't read the number"),
        }
    }
    println!("{ok} match, {bad} mismatch");
    Ok(())
}
