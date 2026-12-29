using System.Globalization;
using System.Text.RegularExpressions;
using uniffi.ledger_core;

namespace LedgerKit;

/// Money and date text for the UI. Money stays integer cents; no floating point anywhere. Reading and writing money and
/// reading typed dates are the core's rules, the same as the Mac's (core/src/text.rs).
public static class Format
{
    /// 123456 → "1,234.56", -84217 → "-842.17".
    public static string Money(long cents) => LedgerCoreMethods.FormatMoney(cents);

    /// How dates are shown: Settings → Date format.
    public static DateStyle DateStyle { get; set; }

    /// The chosen format, for messages: "Enter the date as M/D/YYYY."
    public static string DateHint => DateStyle switch { DateStyle.Padded => "MM/DD/YYYY", DateStyle.YearFirst => "YYYY/MM/DD", _ => "M/D/YYYY" };

    /// Core date "2026-11-30" → "11/30/2026", or as chosen.
    public static string Date(string isoDate) => Date(DateOnly.ParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture));

    /// A date for the core: "2026-11-30".
    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// What the user typed in a date field: M/D/YYYY, M/D/YY, M/D or YYYY/M/D, whichever format is chosen. Three short parts
    /// are YY/M/D when the year is shown first. M/D takes the year nearest today; a two-digit year is 20YY unless that is
    /// more than 10 years ahead, then 19YY (Chris, decisions I and C). Null if it isn't a date.
    public static DateOnly? ParseDate(string text, DateOnly today) =>
        LedgerCoreMethods.ParseDate(text, Iso(today), DateStyle == DateStyle.YearFirst) is { } iso
            ? DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

    /// A core message as shown: the date in "(entry dated 2026-12-08)" follows Settings → Date format, the rest stays (W6-43;
    /// the Mac's `AppModel.message`).
    public static string Message(Exception e) => Message(e.Message);

    internal static string Message(string text) =>
        Regex.Replace(text, @"(?<=\(entry dated )\d{4}-\d\d-\d\d(?=\))", m => DateOnly.TryParseExact(m.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? Date(d) : m.Value);

    /// Today on this PC.
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    /// An amount in the Payment and Deposit columns: a payment shows in Payment without its minus sign. Zero shows in neither,
    /// or as a 0.00 payment with `zeroIsPayment` (a register entry being edited, which says what was saved).
    public static (string Payment, string Deposit) Columns(long cents, bool zeroIsPayment = false) =>
        cents > 0 ? ("", Money(cents)) : cents < 0 || zeroIsPayment ? (Money(-cents), "") : ("", "");

    /// An account's name in a list that also shows closed accounts: "Old Savings (closed)".
    public static string AccountName(string name, bool closed) => closed ? $"{name} (closed)" : name;

    /// "1 payee", "1,234 payees". Like money, never in the PC's region's style ("1.234").
    public static string Count(long n, string one, string many) => $"{n.ToString("#,0", CultureInfo.InvariantCulture)} {(n == 1 ? one : many)}";

    /// "December 2026", or "Dec" with `pattern` "MMM". In English whatever the PC's region, like the rest of Ledger.
    public static string Month(DateOnly date, string pattern = "MMMM yyyy") => date.ToString(pattern, CultureInfo.InvariantCulture);

    /// A date for a date field: "11/30/2026", or as chosen.
    public static string Date(DateOnly date) =>
        date.ToString(DateStyle switch { DateStyle.Padded => "MM/dd/yyyy", DateStyle.YearFirst => "yyyy/MM/dd", _ => "M/d/yyyy" }, CultureInfo.InvariantCulture);
}

/// What the register calls money out and money in. A credit card has charges and payments, everything else payments and
/// deposits (W6-37, Chris 2026-12-24; the Mac's `AmountNames`).
internal sealed record AmountNames(string Out, string In)
{
    static readonly AmountNames Bank = new("Payment", "Deposit"), Card = new("Charge", "Payment");
    internal static AmountNames Of(AccountKind? kind) => kind == AccountKind.Credit ? Card : Bank;
}
