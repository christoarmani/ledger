using uniffi.ledger_core;

namespace LedgerKit;

/// Import Statement's rules for one line, apart from the window so they can be tested (plans/statement-import.md, Flow).
public static class Statement
{
    /// The category typed on a line, or null when there is none by that name. A line can't be a transfer: a card's payments
    /// are handled at Reconcile.
    internal static long? Category(Names names, string text) => text.Trim().StartsWith('[') ? null : names.Parse(text, out _)?.Category;

    /// What a line still needs, or how its payee was found; `Warn` lines need an answer. Words, not colour alone.
    /// `payee` is as typed, `category` what `Category` made of the category typed; `payees` are the file's payee names. A line
    /// that isn't `ticked` needs nothing, and says so only when it was left out because it is in the register already.
    internal static (string Text, bool Warn) Status(ImportLine line, bool ticked, string payee, long? category, IEnumerable<string> payees) =>
        !ticked ? (line.InRegister ? "Already in register" : "", false)
        : payee.Trim().Length == 0 ? ("Needs payee", true)
        : category is null ? ("Needs category", true)
        : !payees.Any(n => n.Equals(payee.Trim(), StringComparison.OrdinalIgnoreCase)) ? ("New payee", false)
        : line.Matched == PayeeMatch.Suggested && payee == line.Payee ? ("Suggested", false)
        : ("", false);

    /// A line that needs nothing: it starts unticked, or its bank name is linked to a payee and it has a category. These go
    /// below the others.
    internal static bool Answered(ImportLine line, string category) => line.InRegister || line.Matched == PayeeMatch.Known && category.Trim().Length > 0;

    /// Every ticked line has a payee and a category, and there is one.
    public static bool CanAdd(IReadOnlyCollection<(string Payee, long? Category)> lines) =>
        lines.Count > 0 && lines.All(l => l.Payee.Trim().Length > 0 && l.Category is not null);

    /// "Add 3 Entries".
    public static string AddLabel(int count) => count == 0 ? "Add" : $"Add {count} {(count == 1 ? "Entry" : "Entries")}";
}
