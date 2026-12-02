namespace LedgerKit;

public static class Suggestions
{
    /// The names containing `q`, for the list under a box: a whole match, then names starting with it, then names with a
    /// subcategory or account starting with it, then the rest, each in alphabetical order. Null when nothing is typed.
    public static List<string>? For(IEnumerable<string> names, string q)
    {
        q = q.Trim();
        return q.Length == 0 ? null : names
            .Where(n => n.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => Rank(n, q))
            .ThenBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .Take(12).ToList();
    }

    /// What leaving a box with `q` in it makes of it, from the list `For` gave: a whole name in its own capitals. With `parts`
    /// (categories) also the first that starts with it, as does "gro" for Food:Groceries or "sav" for [Savings]. Else null.
    public static string? Complete(List<string>? names, string q, bool parts)
    {
        q = q.Trim();
        if (names is not { Count: > 0 }) return null;
        return names.Find(n => n == q) ?? (Rank(names[0], q) <= (parts ? 2 : 0) ? names[0] : null);
    }

    static int Rank(string n, string q) =>
        n.Equals(q, StringComparison.OrdinalIgnoreCase) ? 0
        : n.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 1
        : n.Contains(":" + q, StringComparison.OrdinalIgnoreCase) || n.StartsWith("[" + q, StringComparison.OrdinalIgnoreCase) ? 2 : 3;
}
