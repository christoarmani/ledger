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

    /// Core date "2026-11-30" → "11/30/2026".
    public static string Date(string isoDate) =>
        DateOnly.ParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("M/d/yyyy", CultureInfo.InvariantCulture);

    /// A date for the core: "2026-11-30".
    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// What the user typed in a date field: M/D/YYYY, M/D/YY (20YY) or M/D (this year). Null if it isn't a date.
    public static DateOnly? ParseDate(string text, DateOnly today)
    {
        var parts = text.Trim().Split('/');
        if (parts.Length is < 2 or > 3 || !parts.All(p => p.Length > 0 && p.All(char.IsAsciiDigit))) return null;
        int m = int.Parse(parts[0]), d = int.Parse(parts[1]);
        var y = parts.Length == 2 ? today.Year : int.Parse(parts[2]);
        if (parts.Length == 3 && parts[2].Length <= 2) y += 2000;
        return y is >= 1900 and <= 9999 && m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, m) ? new DateOnly(y, m, d) : null;
    }

    /// A date for a date field: "11/30/2026".
    public static string Date(DateOnly date) => date.ToString("M/d/yyyy", CultureInfo.InvariantCulture);
}
