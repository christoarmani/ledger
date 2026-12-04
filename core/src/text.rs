//! Text rules both apps share, so they can't drift apart: money and typed dates, what the payee and category boxes
//! suggest, and which payee names look like the same payee written twice.

use crate::Money;
use chrono::{Datelike, NaiveDate};

/// 123456 → "1,234.56", -84217 → "-842.17". The same whatever the computer's region.
#[uniffi::export]
pub fn format_money(cents: i64) -> String {
    Money(cents).to_string()
}

/// A typed date: M/D/YYYY, M/D/YY, M/D or YYYY/M/D. With `year_first`, three short parts are YY/M/D.
/// No year: the one that puts the date nearest `today` (on 2 January, "12/30" is three days ago).
/// Two digits: 20YY, or 19YY when that would be more than 10 years after `today` ("1/4/99" is 1999).
#[uniffi::export]
pub fn parse_date(text: String, today: NaiveDate, year_first: bool) -> Option<NaiveDate> {
    let mut p: Vec<&str> = text.trim().split('/').collect();
    if !(2..=3).contains(&p.len()) || !p.iter().all(|s| (1..=4).contains(&s.len()) && s.bytes().all(|b| b.is_ascii_digit())) {
        return None;
    }
    if p.len() == 3 && (p[0].len() == 4 || (year_first && p[2].len() <= 2)) {
        p = vec![p[1], p[2], p[0]];
    }
    let (m, d): (u32, u32) = (p[0].parse().ok()?, p[1].parse().ok()?);
    if p.len() == 2 {
        let ty = today.year();
        return [ty, ty - 1, ty + 1]
            .into_iter()
            .filter_map(|y| NaiveDate::from_ymd_opt(y, m, d))
            .min_by_key(|date| (*date - today).num_days().abs());
    }
    let mut y: i32 = p[2].parse().ok()?;
    if p[2].len() <= 2 {
        y += 2000;
        if y > today.year() + 10 {
            y -= 100;
        }
    }
    if !(1900..=9999).contains(&y) {
        return None;
    }
    NaiveDate::from_ymd_opt(y, m, d)
}

/// The names containing `typed`, for the list under a payee or category box: a whole match, then names starting with
/// it, then names with a subcategory or account starting with it, then the rest, each in alphabetical order. At most 12.
#[uniffi::export]
pub fn suggestions(names: Vec<String>, typed: String) -> Vec<String> {
    let q = typed.trim().to_lowercase();
    if q.is_empty() {
        return vec![];
    }
    let mut found: Vec<(u8, String, String)> = names
        .into_iter()
        .filter_map(|n| {
            let low = n.to_lowercase();
            low.contains(&q).then(|| (rank(&low, &q), low, n))
        })
        .collect();
    found.sort();
    found.into_iter().take(12).map(|(_, _, n)| n).collect()
}

/// What leaving a box with `typed` in it makes of it: a whole name in its own capitals. With `parts` (categories) also
/// the first suggestion that starts with it, as "gro" does for Food:Groceries or "sav" for [Savings]. Else None.
#[uniffi::export]
pub fn complete_name(names: Vec<String>, typed: String, parts: bool) -> Option<String> {
    let q = typed.trim().to_string();
    let found = suggestions(names, q.clone());
    let first = found.first()?;
    if let Some(exact) = found.iter().find(|n| **n == q) {
        return Some(exact.clone());
    }
    (rank(&first.to_lowercase(), &q.to_lowercase()) <= if parts { 2 } else { 0 }).then(|| first.clone())
}

/// `low` and `q` already lowercase.
fn rank(low: &str, q: &str) -> u8 {
    if low == q {
        0
    } else if low.starts_with(q) {
        1
    } else if low.contains(&format!(":{q}")) || low.starts_with(&format!("[{q}")) {
        2
    } else {
        3
    }
}

/// A payee name that looks like one kept earlier in the list. Only a suggestion: the user confirms every merge.
#[derive(Debug, Clone, PartialEq, uniffi::Record)]
pub struct MergeSuggestion {
    pub from: String,
    pub into: String,
}

/// Each name that looks like one earlier in `names`, with that earlier name. Put the names to keep first.
#[uniffi::export]
pub fn similar_payees(names: Vec<String>) -> Vec<MergeSuggestion> {
    let mut kept: Vec<(String, Vec<String>)> = vec![];
    let mut found = vec![];
    for name in names {
        let w = words(&name);
        match kept.iter().find(|k| alike(&w, &k.1)) {
            Some(k) => found.push(MergeSuggestion { from: name, into: k.0.clone() }),
            None => kept.push((name, w)),
        }
    }
    found
}

#[uniffi::export]
pub fn payees_alike(a: String, b: String) -> bool {
    alike(&words(&a), &words(&b))
}

/// Lowercase words without punctuation or a store number (#12, 0451).
fn words(name: &str) -> Vec<String> {
    let plain: Vec<char> = name.to_lowercase().chars().filter(|c| !"'’.".contains(*c)).collect();
    let mut all = vec![];
    let mut i = 0;
    while i < plain.len() {
        let hash = plain[i] == '#' && plain.get(i + 1).is_some_and(|c| c.is_alphanumeric());
        if hash || plain[i].is_alphanumeric() {
            let start = i;
            i += 1;
            while i < plain.len() && plain[i].is_alphanumeric() {
                i += 1;
            }
            all.push(plain[start..i].iter().collect::<String>());
        } else {
            i += 1;
        }
    }
    let w: Vec<String> = all
        .iter()
        .filter(|w| !(w.starts_with('#') || (w.chars().count() >= 3 && w.chars().all(char::is_numeric))))
        .cloned()
        .collect();
    if w.is_empty() {
        all
    } else {
        w
    }
}

fn alike(a: &[String], b: &[String]) -> bool {
    let (x, y): (Vec<char>, Vec<char>) = (a.concat().chars().collect(), b.concat().chars().collect());
    if x.is_empty() || y.is_empty() {
        return false;
    }
    if x == y {
        return true;
    }
    // "Corner Market" and "Corner Market Downtown", but not "Storage Unit" and "Storage Unit 2".
    let (few, many) = if a.len() < b.len() { (a, b) } else { (b, a) };
    if few.len() < many.len()
        && few.concat().chars().count() >= 5
        && many.starts_with(few)
        && !many[few.len()..].iter().any(|w| w.chars().any(char::is_numeric))
    {
        return true;
    }
    // One typing slip in a long enough name. A different digit is a different thing, not a slip.
    let digits = |v: &[char]| v.iter().filter(|c| c.is_numeric()).copied().collect::<Vec<_>>();
    x.len().min(y.len()) >= 6 && digits(&x) == digits(&y) && one_slip(&x, &y)
}

/// One letter added, missing or wrong, or two neighbours swapped.
fn one_slip(a: &[char], b: &[char]) -> bool {
    let (x, y) = if a.len() > b.len() { (b, a) } else { (a, b) };
    if y.len() - x.len() > 1 {
        return false;
    }
    let i = x.iter().zip(y).take_while(|(p, q)| p == q).count();
    if x.len() < y.len() {
        return x[i..] == y[i + 1..];
    }
    if i == x.len() {
        return true;
    }
    x[i + 1..] == y[i + 1..] || (i + 1 < x.len() && x[i] == y[i + 1] && x[i + 1] == y[i] && x[i + 2..] == y[i + 2..])
}

#[cfg(test)]
mod tests {
    use super::*;

    fn d(s: &str) -> NaiveDate {
        s.parse().unwrap()
    }
    fn s(v: &[&str]) -> Vec<String> {
        v.iter().map(|x| x.to_string()).collect()
    }

    #[test]
    fn money_text() {
        for (c, t) in [(1250, "12.50"), (-123456, "-1,234.56"), (0, "0.00"), (5, "0.05"), (i64::MIN, "-92,233,720,368,547,758.08")] {
            assert_eq!(format_money(c), t);
        }
    }

    #[test]
    fn typed_dates() {
        let today = d("2026-03-07");
        let p = |t: &str, yf: bool| parse_date(t.into(), today, yf).map(|x| x.to_string());
        for yf in [false, true] {
            for t in ["3/7/2026", "03/07/2026", "2026/3/7"] {
                assert_eq!(p(t, yf).as_deref(), Some("2026-03-07"), "{t}");
            }
            for t in ["2/30/2026", "13/1/2026", "0/5/2026", "3//2026", "3-7-2026", "", "3/7/0026", "a/b", "3/7/12345"] {
                assert_eq!(p(t, yf), None, "{t}");
            }
        }
        assert_eq!(p("3/7/26", false).as_deref(), Some("2026-03-07"));
        assert_eq!(p("26/3/7", true).as_deref(), Some("2026-03-07"));
        assert_eq!(p("1/2/26", true).as_deref(), Some("2001-02-26"));
        assert_eq!(p("1/2/2026", true).as_deref(), Some("2026-01-02"));
        assert_eq!(p("2/29/2028", false).as_deref(), Some("2028-02-29"));
        assert_eq!(p("2/29/2027", false), None);
        assert_eq!(p("2/29/2100", false), None);
        // Two-digit years: up to 10 years ahead are 20YY, the rest 19YY.
        assert_eq!(p("1/4/99", false).as_deref(), Some("1999-01-04"));
        assert_eq!(p("1/4/36", false).as_deref(), Some("2036-01-04"));
        assert_eq!(p("1/4/37", false).as_deref(), Some("1937-01-04"));
        // No year: nearest to today, across New Year both ways.
        let near = |t: &str, today: &str| parse_date(t.into(), d(today), false).map(|x| x.to_string());
        assert_eq!(near("12/30", "2027-01-02").as_deref(), Some("2026-12-30"));
        assert_eq!(near("1/3", "2026-12-30").as_deref(), Some("2027-01-03"));
        assert_eq!(near("10/1", "2026-07-01").as_deref(), Some("2026-10-01"));
        assert_eq!(near("12/31", "2026-07-01").as_deref(), Some("2025-12-31")); // 182 days back beats 183 ahead
        assert_eq!(near("1/1", "2026-07-01").as_deref(), Some("2026-01-01"));
        assert_eq!(near("2/29", "2027-01-10").as_deref(), Some("2028-02-29"));
        assert_eq!(near("2/30", "2027-01-10"), None);
    }

    #[test]
    fn suggestion_order_and_completion() {
        let cats = s(&["Dog Food", "Auto:Comfort", "Food:Groceries", "Rent", "Food", "Home:Food", "[Savings]"]);
        assert_eq!(suggestions(cats.clone(), "food".into()), s(&["Food", "Food:Groceries", "Home:Food", "Dog Food"]));
        let mut many: Vec<String> = (0..20).map(|i| format!("A{i} tax")).collect();
        many.push("Tax".into());
        assert_eq!(suggestions(many, " tax ".into())[0], "Tax");
        assert!(suggestions(s(&["Food"]), " ".into()).is_empty());
        for (q, n) in [("gro", Some("Food:Groceries")), ("fo", Some("Food")), ("sav", Some("[Savings]")), ("mfort", None), ("", None)] {
            assert_eq!(complete_name(cats.clone(), q.into(), true).as_deref(), n, "{q}");
        }
        let payees = s(&["Super Target", "Corner Market"]);
        for (q, n) in [("Target", None), ("super target", Some("Super Target")), ("Sup", None)] {
            assert_eq!(complete_name(payees.clone(), q.into(), false).as_deref(), n, "{q}");
        }
    }

    #[test]
    fn look_alike_payees() {
        for (a, b) in [
            ("City Water", "city water"),
            ("Joe's Diner", "Joes Diner"),
            ("Book-Nook", "Book Nook"),
            ("Corner Market #12", "Corner Market 0451"),
            ("Corner Market", "Corner Market Downtown"),
            ("Hardware Barn", "Hadrware Barn"),
            ("Pizza Place", "Piza Place"),
            ("Café Rouge", "CAFÉ ROUGE"),
        ] {
            assert!(payees_alike(a.into(), b.into()) && payees_alike(b.into(), a.into()), "{a} / {b}");
        }
        for (a, b) in [
            ("City Water", "City Power"),
            ("City", "City Water"),
            ("Move 1", "Move 2"),
            ("Storage Unit 1", "Storage Unit 2"),
            ("Storage Unit", "Storage Unit 2"),
            ("Mart", "Mark"),
            ("", "City Water"),
            ("---", "***"),
        ] {
            assert!(!payees_alike(a.into(), b.into()) && !payees_alike(b.into(), a.into()), "{a} / {b}");
        }
        let found = similar_payees(s(&["City Water", "Book Nook", "city water", "City Watr"]));
        let text: Vec<String> = found.iter().map(|m| format!("{}>{}", m.from, m.into)).collect();
        assert_eq!(text, s(&["city water>City Water", "City Watr>City Water"]));
    }
}
