using uniffi.ledger_core;

namespace LedgerKit;

/// Category full names by id and transfer names ("[Savings]") by account id, and both back by lowercased name.
internal sealed class Names
{
    readonly Dictionary<long, string> _categories = [], _transfers = [];
    readonly Dictionary<string, long> _categoryIds = [], _transferIds = [];
    readonly List<string> _shown = [];

    internal Names(LedgerFile file) : this(file.Categories("", CategoryFilter.All)) { }

    internal Names(IEnumerable<CategoryRow> all)
    {
        foreach (var c in all)
        {
            if (!c.Hidden) _shown.Add(c.FullName);
            if (c.Kind == "transfer") { _transfers[c.Id] = c.FullName; _transferIds[c.FullName.ToLowerInvariant()] = c.Id; }
            else { _categories[c.Id] = c.FullName; _categoryIds[c.FullName.ToLowerInvariant()] = c.Id; }
        }
    }

    internal string Category(long id) => _categories.GetValueOrDefault(id, "");

    /// A split line's name: "[Account]" for a transfer, else the category.
    internal string Of(long? categoryId, long? transferAccountId) =>
        transferAccountId is { } a ? _transfers.GetValueOrDefault(a, "[?]") : categoryId is { } c ? Category(c) : "";

    /// Category text as typed → (category, transfer account), or null with `problem` set.
    internal (long? Category, long? Transfer)? Parse(string text, out string? problem)
    {
        problem = null;
        var name = text.Trim();
        if (name.Length == 0) return (null, null);
        if (name.StartsWith('['))
        {
            if (_transferIds.TryGetValue(name.ToLowerInvariant(), out var a)) return (null, a);
            problem = $"There's no account named {name}.";
        }
        else
        {
            if (_categoryIds.TryGetValue(name.ToLowerInvariant(), out var c)) return (c, null);
            problem = $"There's no category named {name}.";
        }
        return null;
    }

    /// Everything to pick from without typing: categories, then transfers. Hidden categories and closed accounts are left out;
    /// they can still be typed. Without the given account's own transfer, or without any.
    internal List<string> All(long? accountId = null, bool transfers = true)
    {
        var own = accountId is { } a ? _transfers.GetValueOrDefault(a) : null;
        return [.. _shown.Where(n => n != own && (transfers || !n.StartsWith('['))).OrderBy(n => n.StartsWith('[')).ThenBy(n => n)];
    }

    /// Category box suggestions: categories and transfer names containing `q`, without the given account's own.
    internal List<string>? Suggest(string q, long? accountId = null) =>
        Matching(_categories.Values.Concat(_transfers.Where(t => t.Key != accountId).Select(t => t.Value)), q);

    /// The core's list for a box that suggests from `names` (the same as the Mac's), or null with nothing typed.
    internal static List<string>? Matching(IEnumerable<string> names, string q) =>
        q.Trim().Length == 0 ? null : [.. LedgerCoreMethods.Suggestions([.. names], q)];
}
