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
}
