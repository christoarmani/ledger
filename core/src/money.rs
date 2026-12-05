//! Money as integer cents. Never floats.

use std::fmt;
use std::ops::{Add, Neg, Sub};

#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct Money(pub i64);

impl Money {
    /// Parses "1,234.56", "-0.01", "(12.00)", "$5", "1,234.5". Rejects more than 2 decimals,
    /// commas that aren't thousands separators ("12,50") and a sign inside brackets ("(-5)").
    pub fn parse(s: &str) -> Option<Money> {
        let mut t = s.trim();
        let mut neg = false;
        if let Some(inner) = t.strip_prefix('(').and_then(|x| x.strip_suffix(')')) {
            neg = true;
            t = inner.trim();
        } else if let Some(rest) = t.strip_prefix('-') {
            neg = true;
            t = rest.trim_start();
        } else if let Some(rest) = t.strip_prefix('+') {
            t = rest.trim_start();
        }
        let t = t.strip_prefix('$').unwrap_or(t);
        let (whole, frac) = t.split_once('.').unwrap_or((t, ""));
        if (whole.is_empty() && frac.is_empty()) || frac.len() > 2 {
            return None;
        }
        let mut groups = whole.split(',');
        let first = groups.next().unwrap_or("");
        if whole.contains(',') && (first.is_empty() || first.len() > 3 || groups.any(|g| g.len() != 3)) {
            return None;
        }
        let whole = whole.replace(',', "");
        if !whole.bytes().all(|b| b.is_ascii_digit()) || !frac.bytes().all(|b| b.is_ascii_digit()) {
            return None;
        }
        let w: i64 = if whole.is_empty() { 0 } else { whole.parse().ok()? };
        let f: i64 = format!("{frac:0<2}").parse().ok()?;
        let c = w.checked_mul(100)?.checked_add(f)?;
        Some(Money(if neg { -c } else { c }))
    }
}

/// "-1,145.48"
impl fmt::Display for Money {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        let a = self.0.unsigned_abs();
        let digits = (a / 100).to_string();
        let mut grouped = String::new();
        for (i, ch) in digits.chars().enumerate() {
            if i > 0 && (digits.len() - i).is_multiple_of(3) {
                grouped.push(',');
            }
            grouped.push(ch);
        }
        write!(f, "{}{}.{:02}", if self.0 < 0 { "-" } else { "" }, grouped, a % 100)
    }
}

impl Add for Money {
    type Output = Money;
    fn add(self, o: Money) -> Money {
        Money(self.0 + o.0)
    }
}
impl Sub for Money {
    type Output = Money;
    fn sub(self, o: Money) -> Money {
        Money(self.0 - o.0)
    }
}
impl Neg for Money {
    type Output = Money;
    fn neg(self) -> Money {
        Money(-self.0)
    }
}

#[cfg(test)]
mod tests {
    use super::Money;

    #[test]
    fn parse_edges() {
        assert_eq!(Money::parse("1,234.5"), Some(Money(123_450)));
        assert_eq!(Money::parse("-0.01"), Some(Money(-1)));
        assert_eq!(Money::parse("(12.00)"), Some(Money(-1200)));
        assert_eq!(Money::parse("$5"), Some(Money(500)));
        assert_eq!(Money::parse(".5"), Some(Money(50)));
        assert_eq!(Money::parse("0"), Some(Money(0)));
        assert_eq!(Money::parse("1.234"), None);
        assert_eq!(Money::parse("abc"), None);
        assert_eq!(Money::parse(""), None);
        assert_eq!(Money::parse("-"), None);
    }

    #[test]
    fn commas_only_as_thousands() {
        assert_eq!(Money::parse("1,234.56"), Some(Money(123_456)));
        assert_eq!(Money::parse("250,000.00"), Some(Money(25_000_000)));
        assert_eq!(Money::parse("-1,234,567"), Some(Money(-123_456_700)));
        assert_eq!(Money::parse("12,50"), None);
        assert_eq!(Money::parse("1,2,3"), None);
        assert_eq!(Money::parse("1234,567"), None);
        assert_eq!(Money::parse(",500"), None);
        assert_eq!(Money::parse("1,234,"), None);
        assert_eq!(Money::parse("1.23,4"), None);
    }

    #[test]
    fn minus_inside_brackets_is_refused() {
        assert_eq!(Money::parse("(-12.00)"), None);
        assert_eq!(Money::parse("(-5)"), None);
        assert_eq!(Money::parse("(+5)"), None);
    }

    #[test]
    fn format_edges() {
        assert_eq!(Money(-114_548).to_string(), "-1,145.48");
        assert_eq!(Money(0).to_string(), "0.00");
        assert_eq!(Money(-1).to_string(), "-0.01");
        assert_eq!(Money(123_456_789).to_string(), "1,234,567.89");
        assert_eq!(Money(100_000).to_string(), "1,000.00");
        assert_eq!(Money(Money(5).0) + Money(7) - Money(2), Money(10));
    }
}
