//! Money as integer cents. Never floats.

use std::fmt;
use std::ops::{Add, Neg, Sub};

#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct Money(pub i64);

impl Money {
    /// Parses "1,234.56", "-0.01", "(12.00)", "$5", "1,234.5". Rejects more than 2 decimals.
    pub fn parse(s: &str) -> Option<Money> {
        let mut t = s.trim();
        let mut neg = false;
        if let Some(inner) = t.strip_prefix('(').and_then(|x| x.strip_suffix(')')) {
            neg = true;
            t = inner.trim();
        }
        if let Some(rest) = t.strip_prefix('-') {
            neg = !neg;
            t = rest.trim_start();
        } else if let Some(rest) = t.strip_prefix('+') {
            t = rest.trim_start();
        }
        let t = t.strip_prefix('$').unwrap_or(t).replace(',', "");
        let (whole, frac) = t.split_once('.').unwrap_or((&t, ""));
        if (whole.is_empty() && frac.is_empty()) || frac.len() > 2 {
            return None;
        }
        if !whole.bytes().all(|b| b.is_ascii_digit()) || !frac.bytes().all(|b| b.is_ascii_digit()) {
            return None;
        }
        let w: i64 = if whole.is_empty() { 0 } else { whole.parse().ok()? };
        let f: i64 = format!("{frac:0<2}").parse().ok()?;
        let c = w.checked_mul(100)?.checked_add(f)?;
        Some(Money(if neg { -c } else { c }))
    }

    /// "(12.00)" style for negatives, used by registers that show parentheses.
    pub fn format_parens(self) -> String {
        if self.0 < 0 {
            format!("({})", Money(-self.0))
        } else {
            self.to_string()
        }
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
    fn format_edges() {
        assert_eq!(Money(-114_548).to_string(), "-1,145.48");
        assert_eq!(Money(-1200).format_parens(), "(12.00)");
        assert_eq!(Money(0).to_string(), "0.00");
        assert_eq!(Money(-1).to_string(), "-0.01");
        assert_eq!(Money(123_456_789).to_string(), "1,234,567.89");
        assert_eq!(Money(100_000).to_string(), "1,000.00");
        assert_eq!(Money(Money(5).0) + Money(7) - Money(2), Money(10));
    }
}
