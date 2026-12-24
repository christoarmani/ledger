//! Pure QIF parser (Quicken for Windows exports). No database. See docs/QIF.md.
use chrono::NaiveDate;
use std::collections::BTreeMap;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum AccountKind {
    Bank,
    CCard,
    Cash,
    OthA,
    OthL,
    Invst,
    Unknown,
}

impl AccountKind {
    fn from_qif(s: &str) -> Self {
        match s.trim() {
            "Bank" => Self::Bank,
            "CCard" => Self::CCard,
            "Cash" => Self::Cash,
            "Oth A" => Self::OthA,
            "Oth L" => Self::OthL,
            "Invst" | "Port" => Self::Invst,
            _ => Self::Unknown,
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub enum Cleared {
    #[default]
    None,
    Cleared,
    Reconciled,
}

#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub enum QifTarget {
    #[default]
    None,
    Category(String),
    Transfer(String),
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct QifSplit {
    pub target: QifTarget,
    pub memo: Option<String>,
    pub amount_cents: i64,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct QifTxn {
    pub date: NaiveDate,
    pub amount_cents: i64,
    pub cleared: Cleared,
    pub chk_no: Option<String>,
    pub payee: Option<String>,
    pub memo: Option<String>,
    pub category: QifTarget,
    pub void: bool,
    pub splits: Vec<QifSplit>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct QifAccount {
    pub name: String,
    pub kind: AccountKind,
    pub transactions: Vec<QifTxn>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct QifCategory {
    /// Full path, e.g. "Auto:Fuel:Premium".
    pub name: String,
    pub income: bool,
    pub description: Option<String>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct QifMemorized {
    /// Letter(s) after `K`: "C" check, "D" deposit, "P" payment, "E" electronic, "I" invest.
    pub kind: String,
    pub payee: Option<String>,
    pub amount_cents: i64,
    pub category: QifTarget,
    pub splits: Vec<QifSplit>,
}

#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct QifFile {
    pub accounts: Vec<QifAccount>,
    pub categories: Vec<QifCategory>,
    pub memorized: Vec<QifMemorized>,
    /// Header (e.g. "Type:Invst") -> number of records skipped.
    pub unknown_sections: BTreeMap<String, usize>,
    /// "Header:Code" (e.g. "Type:Bank:A") -> number of lines skipped.
    pub ignored_fields: BTreeMap<String, usize>,
    pub warnings: Vec<String>,
}

/// Decode and parse. Never fails; problems land in `warnings`.
/// Quicken writes Windows-1252, other programs often UTF-8. Real Windows-1252 accents are almost never valid UTF-8.
pub fn parse(bytes: &[u8]) -> QifFile {
    let bytes = bytes.strip_prefix(b"\xEF\xBB\xBF").unwrap_or(bytes);
    let text = std::str::from_utf8(bytes).map_or_else(|_| encoding_rs::WINDOWS_1252.decode(bytes).0, Into::into);
    Parser::default().run(&text)
}

#[derive(Default)]
struct Parser {
    out: QifFile,
    header: String,
    current: Option<usize>,
}

type Rec<'a> = Vec<(char, &'a str, usize)>;

impl Parser {
    fn run(mut self, text: &str) -> QifFile {
        let mut rec: Rec = Vec::new();
        for (i, raw) in text.lines().enumerate() {
            let line = raw.trim_end_matches(['\r', ' ', '\t']);
            let lineno = i + 1;
            let Some(code) = line.chars().next() else { continue };
            match code {
                '!' => {
                    if !rec.is_empty() {
                        self.warn(lineno, "This entry isn’t closed properly in the file.");
                        self.record(std::mem::take(&mut rec));
                    }
                    self.set_header(line[1..].trim());
                }
                '^' => self.record(std::mem::take(&mut rec)),
                _ => rec.push((code, &line[code.len_utf8()..], lineno)),
            }
        }
        if !rec.is_empty() {
            self.record(rec);
        }
        self.out
    }

    /// Shown to the user after the import, in Chris's words (2026-12-23).
    fn warn(&mut self, line: usize, msg: &str) {
        self.out.warnings.push(format!("Line {line}: {msg}"));
    }

    fn ignore(&mut self, code: char) {
        *self.out.ignored_fields.entry(format!("{}:{code}", self.header)).or_default() += 1;
    }

    fn set_header(&mut self, h: &str) {
        match h {
            "Option:AutoSwitch" => {}
            // End of the account list: its last account isn't the one the next transactions belong to.
            "Clear:AutoSwitch" => self.current = None,
            _ => self.header = h.to_string(),
        }
    }

    fn record(&mut self, rec: Rec) {
        if rec.is_empty() {
            return;
        }
        match self.header.as_str() {
            "Account" => self.account(rec),
            "Type:Cat" => self.category(rec),
            "Type:Memorized" => self.memorized(rec),
            "Type:Bank" | "Type:CCard" | "Type:Cash" | "Type:Oth A" | "Type:Oth L" => self.txn(rec),
            h => *self.out.unknown_sections.entry(h.to_string()).or_default() += 1,
        }
    }

    fn account(&mut self, rec: Rec) {
        let first = rec[0].2;
        let (mut name, mut kind) = (None, AccountKind::Unknown);
        for (c, v, _) in rec {
            match c {
                'N' => name = non_empty(v),
                'T' => kind = AccountKind::from_qif(v),
                'D' => {} // the account's description: read, not kept
                _ => self.ignore(c),
            }
        }
        let Some(name) = name else {
            // Its entries aren't the account before it's: they get an account without a name.
            self.warn(first, "This account has no name.");
            self.current = None;
            return;
        };
        let idx = match self.out.accounts.iter().position(|a| a.name == name) {
            Some(i) => i,
            None => {
                self.out.accounts.push(QifAccount { name, kind, transactions: vec![] });
                self.out.accounts.len() - 1
            }
        };
        let a = &mut self.out.accounts[idx];
        if a.kind == AccountKind::Unknown {
            a.kind = kind;
        }
        self.current = Some(idx);
    }

    fn category(&mut self, rec: Rec) {
        let (mut name, mut income, mut desc) = (None, false, None);
        for (c, v, _) in rec {
            match c {
                'N' => name = Some(v.trim().to_string()),
                'I' => income = true,
                'E' => income = false,
                'D' => desc = non_empty(v),
                _ => self.ignore(c),
            }
        }
        if let Some(name) = name {
            self.out.categories.push(QifCategory { name, income, description: desc });
        }
    }

    fn memorized(&mut self, rec: Rec) {
        let first = rec[0].2;
        let mut m = QifMemorized {
            kind: String::new(),
            payee: None,
            amount_cents: 0,
            category: QifTarget::None,
            splits: vec![],
        };
        for (c, v, line) in rec {
            match c {
                'K' => m.kind = v.trim().to_string(),
                'P' => m.payee = non_empty(v),
                'T' => m.amount_cents = self.amount(v, line),
                'L' => m.category = target(v),
                'M' => {} // a memorized payee's memo: read, not kept
                'S' | 'E' | '$' => split_field(&mut m.splits, c, v, line, self),
                _ => self.ignore(c),
            }
        }
        if m.kind.is_empty() {
            self.warn(first, "This memorized payee has no type.");
        }
        self.out.memorized.push(m);
    }

    fn txn(&mut self, rec: Rec) {
        let first = rec[0].2;
        let (mut date, mut t, mut u) = (None, None, None);
        let mut x = QifTxn {
            date: NaiveDate::MIN,
            amount_cents: 0,
            cleared: Cleared::None,
            chk_no: None,
            payee: None,
            memo: None,
            category: QifTarget::None,
            void: false,
            splits: vec![],
        };
        for (c, v, line) in rec {
            match c {
                'D' => match parse_date(v) {
                    Some(d) => date = Some(d),
                    None => self.warn(line, &format!("The date “{}” can’t be read.", v.trim())),
                },
                'T' => t = Some(self.amount(v, line)),
                'U' => u = Some(self.amount(v, line)),
                'C' => {
                    x.cleared = match v.trim() {
                        "*" | "c" => Cleared::Cleared,
                        "X" | "R" => Cleared::Reconciled,
                        _ => Cleared::None,
                    }
                }
                'N' => x.chk_no = non_empty(v),
                'P' => {
                    let p = v.trim();
                    if let Some(rest) = p.strip_prefix("**VOID**") {
                        x.void = true;
                        x.payee = non_empty(rest);
                    } else {
                        x.payee = non_empty(p);
                    }
                }
                'M' => x.memo = non_empty(v),
                'L' => x.category = target(v),
                'S' | 'E' | '$' => split_field(&mut x.splits, c, v, line, self),
                _ => self.ignore(c),
            }
        }
        let Some(date) = date else {
            self.warn(first, "This entry has no valid date, so it was left out.");
            return;
        };
        x.date = date;
        x.amount_cents = match (t, u) {
            (Some(t), Some(u)) if t != u => {
                self.warn(first, &format!("The two amounts differ ({} and {}). Ledger used {}.", crate::Money(t), crate::Money(u), crate::Money(t)));
                t
            }
            (Some(t), _) => t,
            (None, Some(u)) => u,
            (None, None) => 0,
        };
        if !x.splits.is_empty() {
            let rest = x.amount_cents - x.splits.iter().map(|s| s.amount_cents).sum::<i64>();
            if rest != 0 {
                x.splits.push(QifSplit { target: QifTarget::None, memo: None, amount_cents: rest });
            }
        }
        let idx = match self.current {
            Some(i) => i,
            None => {
                let kind = AccountKind::from_qif(self.header.trim_start_matches("Type:"));
                // Its own name: the import tells accounts apart by it.
                let name = (1..)
                    .map(|n| if n == 1 { "Unnamed Account".to_string() } else { format!("Unnamed Account {n}") })
                    .find(|n| self.out.accounts.iter().all(|a| a.name != *n))
                    .expect("endless");
                self.warn(first, &format!("This entry comes before any account, so it went into “{name}”."));
                self.out.accounts.push(QifAccount { name, kind, transactions: vec![] });
                let i = self.out.accounts.len() - 1;
                self.current = Some(i);
                i
            }
        };
        let a = &mut self.out.accounts[idx];
        if a.kind == AccountKind::Unknown {
            // An account record without a type line: its entries' own header says what it is.
            a.kind = AccountKind::from_qif(self.header.trim_start_matches("Type:"));
        }
        a.transactions.push(x);
    }

    fn amount(&mut self, v: &str, line: usize) -> i64 {
        crate::Money::parse(v).map(|m| m.0).unwrap_or_else(|| {
            self.warn(line, &format!("The amount “{}” can’t be read, so it was entered as 0.", v.trim()));
            0
        })
    }
}

fn split_field(splits: &mut Vec<QifSplit>, c: char, v: &str, line: usize, p: &mut Parser) {
    if c == 'S' || splits.is_empty() {
        splits.push(QifSplit { target: QifTarget::None, memo: None, amount_cents: 0 });
    }
    let s = splits.last_mut().expect("pushed above");
    match c {
        'S' => s.target = target(v),
        'E' => s.memo = non_empty(v),
        _ => s.amount_cents = p.amount(v, line),
    }
}

fn non_empty(v: &str) -> Option<String> {
    let v = v.trim();
    (!v.is_empty()).then(|| v.to_string())
}

/// `L`/`S` value: `[Account]` is a transfer; a `/Class` suffix is dropped.
pub fn target(v: &str) -> QifTarget {
    let v = v.trim();
    if let Some(rest) = v.strip_prefix('[') {
        return match rest.find(']') {
            Some(end) if end > 0 => QifTarget::Transfer(rest[..end].trim().to_string()),
            _ => QifTarget::None,
        };
    }
    let cat = v.split('/').next().unwrap_or("").trim();
    if cat.is_empty() { QifTarget::None } else { QifTarget::Category(cat.to_string()) }
}

/// `11/27'26` -> 2026, `11/27/26` and `11/ 7/96` -> 19xx, `11/27/2026`.
pub fn parse_date(v: &str) -> Option<NaiveDate> {
    let v = v.trim();
    let cut = v.rfind(['/', '\''])?;
    let (md, year) = (&v[..cut], v[cut + 1..].trim());
    let (m, d) = md.split_once('/')?;
    let (m, d): (u32, u32) = (m.trim().parse().ok()?, d.trim().parse().ok()?);
    let y: i32 = year.parse().ok()?;
    let y = match (year.len(), &v[cut..cut + 1]) {
        (4, _) => y,
        (1 | 2, "'") => 2000 + y,
        (1 | 2, _) => 1900 + y,
        _ => return None,
    };
    NaiveDate::from_ymd_opt(y, m, d)
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Some Quicken exports turn AutoSwitch on again after the account list, or never turn it off.
    #[test]
    fn accounts_are_selected_while_autoswitch_is_on() {
        let list = "!Option:AutoSwitch\n!Account\nNOne\nTBank\n^\nNTwo\nTCCard\n^\n";
        let txns = "!Account\nNOne\nTBank\n^\n!Type:Bank\nD1/ 2'26\nT5.00\n^\n!Account\nNTwo\nTCCard\n^\n!Type:CCard\nD1/ 3'26\nT-7.00\n^\n";
        for between in ["", "!Clear:AutoSwitch\n", "!Clear:AutoSwitch\n!Option:AutoSwitch\n"] {
            let f = parse(format!("{list}{between}{txns}").as_bytes());
            let got: Vec<_> = f.accounts.iter().map(|a| (a.name.as_str(), a.transactions.iter().map(|t| t.amount_cents).collect::<Vec<_>>())).collect();
            assert_eq!(got, [("One", vec![500]), ("Two", vec![-700])], "between: {between:?}");
            assert!(f.warnings.is_empty(), "{:?}", f.warnings);
        }
    }

    #[test]
    fn amounts() {
        // QIF amounts go through Money::parse, the same parser as the apps' amount fields.
        let parse_amount = |v: &str| crate::Money::parse(v).map(|m| m.0);
        assert_eq!(parse_amount("-1,234.56"), Some(-123456));
        assert_eq!(parse_amount("250,000.00"), Some(25000000));
        assert_eq!(parse_amount("1,234.5"), Some(123450));
        assert_eq!(parse_amount("-.01"), Some(-1));
        assert_eq!(parse_amount("12"), Some(1200));
        assert_eq!(parse_amount("1.234"), None);
        assert_eq!(parse_amount("abc"), None);
        assert_eq!(parse_amount(""), None);
    }

    #[test]
    fn dates() {
        let d = |y, m, d| NaiveDate::from_ymd_opt(y, m, d);
        assert_eq!(parse_date("11/27'26"), d(2026, 11, 27));
        assert_eq!(parse_date("1/ 5'26"), d(2026, 1, 5));
        assert_eq!(parse_date("11/27/26"), d(1926, 11, 27));
        assert_eq!(parse_date("11/ 7/96"), d(1996, 11, 7));
        assert_eq!(parse_date("11/27/2026"), d(2026, 11, 27));
        assert_eq!(parse_date("13/01/2026"), None);
        assert_eq!(parse_date("junk"), None);
    }

    #[test]
    fn targets() {
        assert_eq!(target("Auto:Fuel/Business"), QifTarget::Category("Auto:Fuel".into()));
        assert_eq!(target("[Checking]"), QifTarget::Transfer("Checking".into()));
        assert_eq!(target("[Checking]/Class"), QifTarget::Transfer("Checking".into()));
        assert_eq!(target(""), QifTarget::None);
    }

    #[test]
    fn utf8_and_windows_1252_names() {
        let qif = "!Account\nNCafé\nTBank\n^\n!Type:Bank\nD1/5'26\nT-3.50\nPJosé’s\n^\n";
        let (ansi, _, _) = encoding_rs::WINDOWS_1252.encode(qif);
        let bom = [b"\xEF\xBB\xBF", qif.as_bytes()].concat();
        for bytes in [qif.as_bytes(), &ansi, &bom] {
            let f = parse(bytes);
            assert_eq!(f.accounts.len(), 1);
            assert_eq!(f.accounts[0].name, "Café");
            assert_eq!(f.accounts[0].transactions[0].payee.as_deref(), Some("José’s"));
        }
    }

    #[test]
    fn an_account_without_a_name_keeps_its_entries_out_of_the_one_before() {
        let f = parse(b"!Account\nNA\nTBank\n^\n!Type:Bank\nD1/5'26\nT1.00\n^\n!Account\nTBank\n^\n!Type:Bank\nD1/6'26\nT2.00\n^\n!Account\nTOth L\n^\n!Type:Oth L\nD1/6'26\nT2.00\n^\n");
        assert_eq!(f.accounts.iter().map(|a| (a.name.as_str(), a.transactions.len())).collect::<Vec<_>>(), [("A", 1), ("Unnamed Account", 1), ("Unnamed Account 2", 1)]);
        assert!(f.warnings.iter().any(|w| w.contains("This account has no name")), "{:?}", f.warnings);
    }
}
