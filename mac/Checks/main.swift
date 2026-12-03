// Checks the app's plain logic (the Windows tests for the same rules). Run mac/check.sh.
import Foundation

func check(_ ok: Bool, _ what: String, line: Int = #line) { if !ok { print("FAILED line \(line): \(what)"); failed = true } }
var failed = false

let cats = ["Dog Food", "Auto:Comfort", "Food:Groceries", "Rent", "Food", "Home:Food", "[Savings]"]
let payees = ["Super Target", "Corner Market"]
check(Suggestions.list(cats, "food") == ["Food", "Food:Groceries", "Home:Food", "Dog Food"], "order")
check(Suggestions.list((0..<20).map { "A\($0) tax" } + ["Tax"], " tax ").first == "Tax", "a whole match is never cut off")
check(Suggestions.list(["Food"], " ").isEmpty, "nothing typed")
for (q, n) in [("gro", "Food:Groceries"), ("fo", "Food"), ("sav", "[Savings]"), ("mfort", nil), ("", nil)] as [(String, String?)] {
    check(Suggestions.complete(cats, q, parts: true) == n, "category \(q)")
}
for (q, n) in [("Target", nil), ("super target", "Super Target"), ("Sup", nil)] as [(String, String?)] {
    check(Suggestions.complete(payees, q, parts: false) == n, "payee \(q)")
}

for (a, b) in [("City Water", "city water"), ("Joe's Diner", "Joes Diner"), ("Book-Nook", "Book Nook"), ("Corner Market #12", "Corner Market 0451"),
               ("Corner Market", "Corner Market Downtown"), ("Hardware Barn", "Hadrware Barn"), ("Pizza Place", "Piza Place")] {
    check(PayeeMatch.alike(a, b) && PayeeMatch.alike(b, a), "alike \(a) / \(b)")
}
for (a, b) in [("City Water", "City Power"), ("City", "City Water"), ("Move 1", "Move 2"), ("Storage Unit 1", "Storage Unit 2"),
               ("Storage Unit", "Storage Unit 2"), ("Mart", "Mark"), ("", "City Water"), ("---", "***")] {
    check(!PayeeMatch.alike(a, b) && !PayeeMatch.alike(b, a), "different \(a) / \(b)")
}
check(PayeeMatch.find(["City Water", "Book Nook", "city water", "City Watr"]).map { "\($0.from)>\($0.into)" } == ["city water>City Water", "City Watr>City Water"], "find")

// mac/check.sh also runs this with a German region and a Buddhist calendar.
for (c, t) in [(1250, "12.50"), (-123456, "-1,234.56"), (0, "0.00"), (5, "0.05")] as [(Int64, String)] { check(Format.money(c) == t, "money \(t)") }

for (style, shown) in [(DateStyle.short, "3/7/2026"), (.padded, "03/07/2026"), (.yearFirst, "2026/03/07")] {
    UserDefaults.standard.set(style.rawValue, forKey: DateStyle.key)
    check(Format.date("2026-03-07") == shown, "shown \(shown)")
    for s in ["3/7/2026", "03/07/2026", "2026/3/7", shown] { check(Format.iso(s) == "2026-03-07", "\(s) in \(style)") }
    check(Format.iso(style == .yearFirst ? "26/3/7" : "3/7/26") == "2026-03-07", "two-digit year in \(style)")
    for s in ["2/30/2026", "13/1/2026", "0/5/2026", "3//2026", "3-7-2026", "", "3/7/0026", "a/b"] { check(Format.iso(s) == nil, "refuses \(s)") }
}
UserDefaults.standard.removeObject(forKey: DateStyle.key)
print(failed ? "checks failed" : "all checks passed")
exit(failed ? 1 : 0)
