import Foundation

/// What category and payee boxes suggest. Same rules as LedgerKit/Suggestions.cs.
enum Suggestions {
    /// The names containing `q`: a whole match, then names starting with it, then names with a subcategory or account
    /// starting with it, then the rest, each in alphabetical order.
    static func list(_ names: [String], _ q: String) -> [String] {
        let q = q.trimmingCharacters(in: .whitespaces)
        guard !q.isEmpty else { return [] }
        let found: [(rank: Int, name: String)] = names.filter { $0.range(of: q, options: .caseInsensitive) != nil }.map { (rank($0, q), $0) }
        let ordered = found.sorted { a, b in
            a.rank != b.rank ? a.rank < b.rank : a.name.localizedCaseInsensitiveCompare(b.name) == .orderedAscending
        }
        return ordered.prefix(12).map { $0.name }
    }

    /// What leaving a box with `q` in it makes of it: a whole name in its own capitals. With `parts` (categories) also the
    /// first that starts with it, as does "gro" for Food:Groceries or "sav" for [Savings]. Else nil.
    static func complete(_ names: [String], _ q: String, parts: Bool) -> String? {
        let q = q.trimmingCharacters(in: .whitespaces)
        let found = list(names, q)
        guard let first = found.first else { return nil }
        return found.first { $0 == q } ?? (rank(first, q) <= (parts ? 2 : 0) ? first : nil)
    }

    private static func rank(_ n: String, _ q: String) -> Int {
        if n.caseInsensitiveCompare(q) == .orderedSame { return 0 }
        if starts(n, q) { return 1 }
        return n.range(of: ":" + q, options: .caseInsensitive) != nil || starts(n, "[" + q) ? 2 : 3
    }

    static func starts(_ n: String, _ q: String) -> Bool { n.range(of: q, options: [.caseInsensitive, .anchored]) != nil }
}

/// Finds payee names that look like the same payee written twice. Only suggestions: the user confirms every merge.
/// Same rules as LedgerKit/PayeeMatch.cs.
enum PayeeMatch {
    /// Each name that looks like one earlier in `names`, with that earlier name. Put the names to keep first.
    static func find(_ names: [String]) -> [(from: String, into: String)] {
        var kept: [(name: String, words: [String])] = []
        var found: [(from: String, into: String)] = []
        for name in names {
            let w = words(name)
            if let k = kept.first(where: { alike(w, $0.words) }) { found.append((name, k.name)) } else { kept.append((name, w)) }
        }
        return found
    }

    static func alike(_ a: String, _ b: String) -> Bool { alike(words(a), words(b)) }

    /// Lowercase words without punctuation or a store number (#12, 0451).
    private static func words(_ name: String) -> [String] {
        let plain = name.lowercased().filter { !"'’.".contains($0) }
        let all = plain.matches(of: #/#?[\p{L}\p{N}]+/#).map { String($0.output) }
        let w = all.filter { !($0.hasPrefix("#") || ($0.count >= 3 && $0.allSatisfy(\.isNumber))) }
        return w.isEmpty ? all : w
    }

    private static func alike(_ a: [String], _ b: [String]) -> Bool {
        let x = a.joined(), y = b.joined()
        if x.isEmpty || y.isEmpty { return false }
        if x == y { return true }
        // "Corner Market" and "Corner Market Downtown", but not "Storage Unit" and "Storage Unit 2".
        let (few, many) = a.count < b.count ? (a, b) : (b, a)
        if few.count < many.count, few.joined().count >= 5, many.starts(with: few),
           !many.dropFirst(few.count).contains(where: { $0.contains(where: \.isNumber) }) { return true }
        // One typing slip in a long enough name. A different digit is a different thing, not a slip.
        return min(x.count, y.count) >= 6 && x.filter(\.isNumber) == y.filter(\.isNumber) && oneSlip(Array(x), Array(y))
    }

    /// One letter added, missing or wrong, or two neighbours swapped.
    private static func oneSlip(_ a: [Character], _ b: [Character]) -> Bool {
        let (x, y) = a.count > b.count ? (b, a) : (a, b)
        if y.count - x.count > 1 { return false }
        let i = zip(x, y).prefix { $0 == $1 }.count
        if x.count < y.count { return x[i...].elementsEqual(y[(i + 1)...]) }
        if i == x.count { return true }
        return x[(i + 1)...].elementsEqual(y[(i + 1)...])
            || (i + 1 < x.count && x[i] == y[i + 1] && x[i + 1] == y[i] && x[(i + 2)...].elementsEqual(y[(i + 2)...]))
    }
}
