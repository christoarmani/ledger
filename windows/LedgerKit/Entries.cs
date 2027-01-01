using uniffi.ledger_core;

namespace LedgerKit;

/// What the register's edit row, the split editor, the schedule editor and the boxes that suggest names make of what was
/// typed. The screens only show fields and read them back; the rules are here so tests can reach them (review step 50).
internal static class Entries
{
    /// The sidebar's order after a drag: the dragged account goes just before the one it was dropped on.
    internal static long[] MoveBefore(IEnumerable<long> ids, long moving, long target)
    {
        var order = ids.Where(id => id != moving).ToList();
        order.Insert(order.IndexOf(target), moving);
        return [.. order];
    }

    /// How many entries saving `s` would enter at once, or null when that is no more than one date's worth, which is
    /// entered without asking. The core counts entries, so a Group with 2 lines due once is 2 (R2-W7; the Mac's
    /// `missedEntries`).
    internal static ulong? MissedEntries(ScheduleInput s, string today) =>
        LedgerCoreMethods.ScheduleCatchUpCount(s, today) is var n && n > (ulong)s.Lines.Length ? n : null;

    /// The question before catching up schedules that go back more than a year (W6-16, Chris 2026-12-22): the PC's date may be
    /// wrong. `n` is the core's LongCatchUp.
    internal static (string Title, string Text) LongCatchUpQuestion(ulong n, DateOnly today) => (
        $"Enter {Format.Count((long)n, "scheduled entry", "scheduled entries")}?",
        $"Your computer’s date is {Format.Month(today, "MMMM d, yyyy")}. If that’s wrong, correct it first and open Ledger again.");

    // ---- The edit row ----

    /// The core's name for deleting an entry, as Undo gives it (the Mac's `AppModel.deletedEntry`).
    internal const string DeletedEntry = "Delete Entry";

    /// The field a problem with a register entry is in.
    internal enum Field { Date, Payment, Deposit, Category }

    /// The edit row's fields as typed. `LineMemo` is the memo of an unsplit entry's one line, which the row doesn't show.
    internal sealed record Typed(string Date, string Chk, string Payee, string Payment, string Deposit, string Category, string Memo, Cleared Cleared, string LineMemo = "");

    /// The one line's memo to save. Only the split editor shows it, and exports and search prefer it: a new Memo on the row
    /// replaces it, unless it was changed as well (the Mac's `RegisterState.input`).
    internal static string LineMemo(string memo, string line, string savedMemo, string savedLine) =>
        memo != savedMemo && line == savedLine ? "" : line;

    internal const string AmountHint = "Enter the amount as a number, like 12.50.";

    /// The core input for a register entry, or null with `problem` saying what's wrong and in which field. `kept` is a split
    /// entry's lines: the split editor changes those, and here only the other fields count. `amounts` is what the account
    /// calls its two amounts.
    internal static TxnInput? Input(long accountId, Typed t, SplitInput[]? kept, Names names, AmountNames amounts, DateOnly today, out (string Text, Field Where)? problem)
    {
        var input = Make(accountId, t, kept, names, amounts, today, out var wrong);
        problem = wrong;
        return input;
    }

    static TxnInput? Make(long accountId, Typed t, SplitInput[]? kept, Names names, AmountNames amounts, DateOnly today, out (string, Field)? problem)
    {
        problem = null;
        if (Format.ParseDate(t.Date, today) is not { } date) problem = ($"Enter the date as {Format.DateHint}.", Field.Date);
        else if (Amount(t.Payment) is not { } pay) problem = (AmountHint, Field.Payment);
        else if (Amount(t.Deposit) is not { } dep) problem = (AmountHint, Field.Deposit);
        // 0.00 is fine when typed. A split entry's amount comes from its lines.
        else if (kept is null && t.Payment.Trim().Length == 0 && t.Deposit.Trim().Length == 0)
            problem = ($"Enter a {amounts.Out.ToLowerInvariant()} or {amounts.In.ToLowerInvariant()} amount. Use 0.00 for an entry with no amount.", Field.Payment);
        else if (kept is not null)
            return new TxnInput(accountId, Format.Iso(date), t.Chk.Trim(), t.Payee.Trim(), t.Memo, t.Cleared, kept);
        else if (names.Parse(t.Category, out var wrong) is not { } ids) problem = (wrong!, Field.Category);
        else
            return new TxnInput(accountId, Format.Iso(date), t.Chk.Trim(), t.Payee.Trim(), t.Memo, t.Cleared, [new SplitInput(ids.Category, ids.Transfer, dep - pay, t.LineMemo)]);
        return null;
    }

    /// The name in the Category box when no category has it and one could be made from it (not a transfer, a split or a
    /// subcategory): saving offers to create it, so a new file's first entry isn't sent to Manage first (the Mac's
    /// `RegisterState.unknownCategory`).
    internal static string? UnknownCategory(string category, SplitInput[]? kept, Names names)
    {
        var name = category.Trim();
        return kept is null && !name.StartsWith('[') && !name.Contains(':') && names.Parse(name, out _) is null ? name : null;
    }

    /// A blank amount box is 0; text that isn't a number is null.
    static long? Amount(string s) => s.Trim().Length == 0 ? 0 : LedgerCoreMethods.ParseMoney(s);

    // ---- Split… ----

    /// The split lines' sum, or null while an amount isn't a number. Blank amounts count as 0.
    internal static long? Sum(IEnumerable<string> amounts)
    {
        long sum = 0;
        foreach (var a in amounts)
        {
            if (Amount(a) is not { } v) return null;
            sum += v;
        }
        return sum;
    }

    /// What is left to split: the entry's typed total less the lines. With no total typed the total follows the lines, so
    /// nothing is left. Null while an amount isn't a number.
    internal static long? Remaining(long? total, long? sum) => sum is { } s ? (total ?? s) - s : null;

    /// The split lines for the core, signed from the account's point of view (`sign` −1 for a payment, +1 for a deposit).
    /// Wholly blank lines are left out. Null with `problem` set when a category isn't known or there are no lines.
    internal static SplitInput[]? SplitLines(IEnumerable<(string Category, string Memo, string Amount)> lines, long sign, Names names, out string? problem)
    {
        var made = new List<SplitInput>();
        foreach (var (category, memo, amount) in lines)
        {
            if (category.Trim().Length == 0 && amount.Trim().Length == 0 && memo.Length == 0) continue;
            if (names.Parse(category, out problem) is not { } ids) return null;
            made.Add(new SplitInput(ids.Category, ids.Transfer, (Amount(amount) ?? 0) * sign, memo));
        }
        problem = made.Count == 0 ? "Add at least one line." : null;
        return problem is null ? [.. made] : null;
    }

    // ---- Schedules ----

    /// Bill amounts are payments and Income amounts deposits, whatever sign was typed; Group lines keep their sign.
    internal static long Signed(string kind, long cents) => kind switch { "bill" => -Math.Abs(cents), "income" => Math.Abs(cents), _ => cents };

    /// A saved line's amount as the editor shows it: signed in a Group, without a sign in a Bill or Income.
    internal static long Shown(string kind, long cents) => kind == "group" ? cents : Math.Abs(cents);

    /// The first line's amount after the type changes from `old` to `kind`. Going to or from Group changes how the sign is
    /// shown; between Bill and Income nothing changes (null).
    internal static long? KindChanged(string old, string kind, long cents) =>
        old == kind || old != "group" && kind != "group" ? null : old == "bill" ? -Math.Abs(cents) : Math.Abs(cents);

    /// The day a schedule keeps to: the due date's day, so "the 31st" stays the last day in short months. An unchanged due
    /// date keeps the saved day: a schedule on the 31st may be sitting on 2/28.
    internal static uint AnchorDay(DateOnly due, ScheduleInput? saved) =>
        saved is { } s && s.NextDue == Format.Iso(due) ? s.AnchorDay : (uint)due.Day;

    /// One line of the schedule editor as typed. `Was` is the saved line, whose check number and memos (not shown in the
    /// editor) are kept.
    internal sealed record ScheduleTyped(long? AccountId, string Payee, string Category, string Amount, ScheduleLine? Was)
    {
        /// A saved line with more than one split; its splits stay as they are and the editor shows the total.
        internal SplitInput[]? KeptSplits => Was is { Splits.Length: not 1 } ? Was.Splits : null;
        internal bool IsBlank => Payee.Trim().Length == 0 && Category.Trim().Length == 0 && Amount.Trim().Length == 0;
    }

    /// The core input for a schedule, or null with `problem` saying what's wrong. `lines` are the ones that count: one for a
    /// Bill or Income, all of a Group's.
    internal static ScheduleInput? Schedule(string name, string kind, Frequency frequency, string due, bool active, IEnumerable<ScheduleTyped> lines,
        ScheduleInput? saved, Names names, DateOnly today, out string? problem)
    {
        name = name.Trim();
        if (name.Length == 0) { problem = "Enter a name."; return null; }
        if (Format.ParseDate(due, today) is not { } date) { problem = $"Enter the next due date as {Format.DateHint}."; return null; }
        var made = new List<ScheduleLine>();
        foreach (var l in lines.Where(l => !l.IsBlank))
        {
            var payee = l.Payee.Trim();
            if (l.AccountId is not { } account) { problem = "Choose an account for each line."; return null; }
            SplitInput[] splits;
            if (l.KeptSplits is { } kept) splits = kept;
            else
            {
                if (LedgerCoreMethods.ParseMoney(l.Amount) is not { } cents || cents == 0)
                {
                    problem = $"Enter an amount for {(payee.Length == 0 ? "each line" : payee)}.";
                    return null;
                }
                if (names.Parse(l.Category, out problem) is not { } ids) return null;
                splits = [new SplitInput(ids.Category, ids.Transfer, Signed(kind, cents), l.Was?.Splits[0].Memo ?? "")];
            }
            made.Add(new ScheduleLine(account, payee, l.Was?.ChkNo ?? "", l.Was?.Memo ?? "", splits));
        }
        if (made.Count == 0) { problem = "Add at least one line."; return null; }
        problem = null;
        return new ScheduleInput(name, kind, frequency, AnchorDay(date, saved), Format.Iso(date), active, [.. made]);
    }

    // ---- Boxes that suggest names ----

    /// One step of filling in a name while typing, like Quicken (Chris, 2026-12-02). `text` is the box's text after the key,
    /// `typed` what the user had typed before it and `was` the name filled in then, if any. Returns what the user has typed
    /// now, with their own capitals back when the name they were changed for no longer fits, and the name to fill in: the
    /// first suggestion that starts with it, only with the caret at the end and not after Backspace or Delete.
    internal static (string Typed, string? Fill) Step(string text, string typed, string? was, bool atEnd, bool deleting, Func<string, List<string>?> suggest)
    {
        if (was is not null && typed.Length <= was.Length && text.Length >= typed.Length && text.StartsWith(was[..typed.Length], StringComparison.Ordinal))
            text = typed + text[typed.Length..];
        var fill = deleting || !atEnd ? null : suggest(text)?.Find(n => n.StartsWith(text, StringComparison.OrdinalIgnoreCase));
        return (text, fill);
    }

    /// A payee renamed on a saved schedule: `Old` keeps its name in entries already made and the payee list.
    internal readonly record struct Rename(Payee Old, string New, bool Merge);

    /// Lines whose payee was changed, where the old name is still a payee (W3-17, Chris 2026-12-06). Lines are matched by
    /// position, so only when no line was added or removed. A new name that is another payee, in any capitals, takes that
    /// payee's name and merges, as Merge/Rename does. Like `renamed` in mac/Ledger/Scheduled.swift.
    internal static List<Rename> Renamed(ScheduleInput? old, ScheduleInput now, Payee[] payees)
    {
        var out_ = new List<Rename>();
        if (old is null || old.Lines.Length != now.Lines.Length) return out_;
        foreach (var (o, n) in old.Lines.Zip(now.Lines))
        {
            var to = n.Payee.Trim();
            if (to.Length == 0 || to == o.Payee || payees.FirstOrDefault(p => p.Name == o.Payee) is not { } p || out_.Any(r => r.Old.Id == p.Id)) continue;
            var into = payees.FirstOrDefault(x => x.Name == to) ?? payees.FirstOrDefault(x => x.Id != p.Id && string.Equals(x.Name, to, StringComparison.OrdinalIgnoreCase));
            out_.Add(new Rename(p, into?.Name ?? to, into is not null));
        }
        return out_;
    }

    /// The question's title and main button for those renames.
    internal static (string Title, string Text, string Yes) RenameQuestion(IReadOnlyList<Rename> r) => (
        r.Count == 1 ? r[0].Merge ? $"Merge “{r[0].Old.Name}” into “{r[0].New}” everywhere?" : $"Rename “{r[0].Old.Name}” to “{r[0].New}” everywhere?"
                     : $"Rename {r.Count} payees everywhere?",
        $"Entries already made and the payee list still use {And(r.Select(x => $"“{x.Old.Name}”").ToList())}.",
        r.Any(x => x.Merge) ? "Merge Everywhere" : "Rename Everywhere");

    /// "a", "a and b", "a, b and c".
    static string And(List<string> items) => items.Count < 2 ? string.Concat(items) : $"{string.Join(", ", items[..^1])} and {items[^1]}";
}
