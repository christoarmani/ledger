namespace LedgerKit;

public static class Suggestions
{
    /// The names containing `q`, for the list under a box: a whole match, then names starting with it, then the rest, each in
    /// alphabetical order. Tab takes the first, so the likeliest has to be there. Null when nothing is typed.
    public static List<string>? For(IEnumerable<string> names, string q)
    {
        q = q.Trim();
        return q.Length == 0 ? null : names
            .Where(n => n.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.Equals(q, StringComparison.OrdinalIgnoreCase) ? 0 : n.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .Take(12).ToList();
    }
}
