using uniffi.ledger_core;

namespace LedgerKit;

/// Import Statement's rules for one line, apart from the window so they can be tested (plans/statement-import.md, Flow).
public static class Statement
{
    /// What a line still needs, or how its payee was found; `Warn` lines need an answer. Words, not colour alone.
    /// `payee` and `category` are as typed; `payees` are the file's payee names. A line that isn't `ticked` needs nothing, and
    /// says so only when it was left out because it is in the register already.
    internal static (string Text, bool Warn) Status(ImportLine line, bool ticked, string payee, string category, IEnumerable<string> payees) =>
        !ticked ? (line.InRegister ? "Already in register" : "", false)
        : payee.Trim().Length == 0 ? ("Needs payee", true)
        : category.Trim().Length == 0 ? ("Needs category", true)
        : !payees.Any(n => n.Equals(payee.Trim(), StringComparison.OrdinalIgnoreCase)) ? ("New payee", false)
        : line.Matched == PayeeMatch.Suggested && payee == line.Payee ? ("Suggested", false)
        : ("", false);

    /// A line that needs nothing: it starts unticked, or its bank name is linked to a payee and it has a category. These go
    /// below the others.
    internal static bool Answered(ImportLine line, string category) => line.InRegister || line.Matched == PayeeMatch.Known && category.Trim().Length > 0;

    /// Every ticked line has a payee and a category, and there is one.
    public static bool CanAdd(IReadOnlyCollection<(string Payee, string Category)> lines) =>
        lines.Count > 0 && lines.All(l => l.Payee.Trim().Length > 0 && l.Category.Trim().Length > 0);

    /// "Add 3 Entries".
    public static string AddLabel(int count) => count == 0 ? "Add" : $"Add {count} {(count == 1 ? "Entry" : "Entries")}";
}
