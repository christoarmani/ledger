using System.Text.RegularExpressions;

namespace LedgerKit;

/// Finds payee names that look like the same payee written twice. Only suggestions: the user confirms every merge.
public static partial class PayeeMatch
{
    /// Each name that looks like one earlier in `names`, with that earlier name. Put the names to keep first.
    public static List<(string From, string Into)> Find(IEnumerable<string> names)
    {
        var kept = new List<(string Name, string[] Words)>();
        var found = new List<(string, string)>();
        foreach (var name in names)
        {
            var words = Words(name);
            var i = kept.FindIndex(k => Alike(words, k.Words));
            if (i >= 0) found.Add((name, kept[i].Name));
            else kept.Add((name, words));
        }
        return found;
    }

    public static bool Alike(string a, string b) => Alike(Words(a), Words(b));

    /// Lowercase words without punctuation or a store number (#12, 0451).
    static string[] Words(string name)
    {
        var plain = Apostrophes().Replace(name.ToLowerInvariant(), "");
        var all = Word().Matches(plain).Select(m => m.Value).ToArray();
        var words = all.Where(w => !(w[0] == '#' || w.Length >= 3 && w.All(char.IsDigit))).ToArray();
        return words.Length > 0 ? words : all;
    }

    static bool Alike(string[] a, string[] b)
    {
        string x = string.Concat(a), y = string.Concat(b);
        if (x.Length == 0 || y.Length == 0) return false;
        if (x == y) return true;
        // "Corner Market" and "Corner Market Downtown", but not "Storage Unit" and "Storage Unit 2".
        var (few, many) = a.Length < b.Length ? (a, b) : (b, a);
        if (few.Length < many.Length && string.Concat(few).Length >= 5 && many.Take(few.Length).SequenceEqual(few)
            && !many.Skip(few.Length).Any(w => w.Any(char.IsDigit))) return true;
        // One typing slip in a long enough name. A different digit is a different thing, not a slip.
        return Math.Min(x.Length, y.Length) >= 6 && x.Where(char.IsDigit).SequenceEqual(y.Where(char.IsDigit)) && OneSlip(x, y);
    }

    /// One letter added, missing or wrong, or two neighbours swapped.
    static bool OneSlip(string x, string y)
    {
        if (x.Length > y.Length) (x, y) = (y, x);
        if (y.Length - x.Length > 1) return false;
        var i = 0;
        while (i < x.Length && x[i] == y[i]) i++;
        if (x.Length < y.Length) return x[i..] == y[(i + 1)..];
        return x[(i + 1)..] == y[(i + 1)..]
            || i + 1 < x.Length && x[i] == y[i + 1] && x[i + 1] == y[i] && x[(i + 2)..] == y[(i + 2)..];
    }

    [GeneratedRegex("['’.]")] private static partial Regex Apostrophes();
    [GeneratedRegex(@"#?[\p{L}\p{N}]+")] private static partial Regex Word();
}
