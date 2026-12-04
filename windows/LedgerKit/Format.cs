using System.Globalization;

namespace LedgerKit;

/// Money and date text for the UI. Money stays integer cents; no floating point anywhere.
public static class Format
{
    /// 123456 → "1,234.56", -84217 → "-842.17".
    public static string Money(long cents)
    {
        var neg = cents < 0;
        // Unsigned so long.MinValue doesn't overflow.
        var abs = neg ? (ulong)(-(cents + 1)) + 1 : (ulong)cents;
        return (neg ? "-" : "") + (abs / 100).ToString("#,0", CultureInfo.InvariantCulture) + "." + (abs % 100).ToString("00", CultureInfo.InvariantCulture);
    }

    /// How dates are shown: Settings → Date format.
    public static DateStyle DateStyle { get; set; }

    /// The chosen format, for messages: "Enter the date as M/D/YYYY."
    public static string DateHint => DateStyle switch { DateStyle.Padded => "MM/DD/YYYY", DateStyle.YearFirst => "YYYY/MM/DD", _ => "M/D/YYYY" };

    /// Core date "2026-11-30" → "11/30/2026", or as chosen.
    public static string Date(string isoDate) => Date(DateOnly.ParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture));

    /// A date for the core: "2026-11-30".
    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// What the user typed in a date field: M/D/YYYY, M/D/YY (20YY), M/D (this year) or YYYY/M/D, whichever format is chosen.
    /// Three short parts are YY/M/D when the year is shown first. Null if it isn't a date.
    public static DateOnly? ParseDate(string text, DateOnly today)
    {
        var parts = text.Trim().Split('/');
        if (parts.Length is < 2 or > 3 || !parts.All(p => p.Length > 0 && p.All(char.IsAsciiDigit))) return null;
        if (parts.Any(p => p.Length > 4)) return null;
        if (parts.Length == 3 && (parts[0].Length == 4 || DateStyle == DateStyle.YearFirst && parts[2].Length <= 2)) parts = [parts[1], parts[2], parts[0]];
        int m = int.Parse(parts[0]), d = int.Parse(parts[1]);
        var y = parts.Length == 2 ? today.Year : int.Parse(parts[2]);
        if (parts.Length == 3 && parts[2].Length <= 2) y += 2000;
        return y is >= 1900 and <= 9999 && m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, m) ? new DateOnly(y, m, d) : null;
    }

    /// "1 payee", "1,234 payees". Like money, never in the PC's region's style ("1.234").
    public static string Count(long n, string one, string many) => $"{n.ToString("#,0", CultureInfo.InvariantCulture)} {(n == 1 ? one : many)}";

    /// "December 2026", or "Dec" with `pattern` "MMM". In English whatever the PC's region, like the rest of Ledger.
    public static string Month(DateOnly date, string pattern = "MMMM yyyy") => date.ToString(pattern, CultureInfo.InvariantCulture);

    /// A date for a date field: "11/30/2026", or as chosen.
    public static string Date(DateOnly date) =>
        date.ToString(DateStyle switch { DateStyle.Padded => "MM/dd/yyyy", DateStyle.YearFirst => "yyyy/MM/dd", _ => "M/d/yyyy" }, CultureInfo.InvariantCulture);
}
