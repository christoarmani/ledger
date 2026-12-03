// Checks the app's plain logic (the Windows tests for the same rules). Run mac/check.sh.
import Foundation

@MainActor func check(_ ok: Bool, _ what: String, line: Int = #line) { if !ok { print("FAILED line \(line): \(what)"); failed = true } }
var failed = false
setvbuf(stdout, nil, _IONBF, 0)  // so a crash still shows what failed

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

// Edges of a typed date: no year means this year, two digits are 20YY, and year-first reads three short parts as YY/M/D.
let year = Format.calendar.component(.year, from: Date())
for (style, s, iso) in [(DateStyle.short, "12/31", "\(year)-12-31"), (.short, "1/1", "\(year)-01-01"), (.yearFirst, "12/31", "\(year)-12-31"),
                        (.short, "1/4/99", "2099-01-04"), (.yearFirst, "1/2/26", "2001-02-26"), (.yearFirst, "1/2/2026", "2026-01-02"),
                        (.short, "2/29/2028", "2028-02-29"), (.short, "2/29/2027", nil), (.short, "2/29/2100", nil)] as [(DateStyle, String, String?)] {
    UserDefaults.standard.set(style.rawValue, forKey: DateStyle.key)
    check(Format.iso(s) == iso, "\(s) in \(style)")
}
UserDefaults.standard.removeObject(forKey: DateStyle.key)

// The register's rules, on a real file in a temporary folder.
@MainActor func registerChecks() throws {
    let dir = FileManager.default.temporaryDirectory.appending(path: "ledger-checks-\(UUID().uuidString)")
    try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    defer { try? FileManager.default.removeItem(at: dir) }
    let file = try LedgerFile.create(path: dir.appending(path: "checks.ldg").path)
    defer { withExtendedLifetime(file) {} }  // the register holds it weakly
    let checking = try file.createAccount(name: "Checking", kind: .checking)
    let savings = try file.createAccount(name: "Savings", kind: .savings)
    let food = try file.createCategory(parentId: nil, name: "Food", income: false, description: "")
    let reg = RegisterState(accountId: checking)
    try reg.load(file)
    func message(_ r: Result<TxnInput, DraftError>) -> String? { if case .failure(let e) = r { e.message } else { nil } }
    func save(allow: Bool = false) throws { try reg.saving()?(allow); try reg.load(file) }

    // A blank new row saves nothing and closes without asking.
    reg.beginNew()
    check(try reg.saving() == nil && !reg.isChanged, "blank row")
    var closed = false
    reg.close(ask: { check(false, "asked about a blank row"); return .cancel }, save: { _ in }, then: { closed = true })
    check(closed && reg.editing == nil, "blank row closes")

    // What can't be saved says why.
    reg.beginNew()
    reg.draft.payee = "Corner Market"
    check(message(reg.input())?.hasPrefix("Enter a payment") == true, "no amount")
    reg.draft.payment = "12.5x"
    check(message(reg.input())?.hasPrefix("Enter the amount as a number") == true, "bad amount")
    reg.draft.payment = "12.50"; reg.draft.category = "nope"
    check(message(reg.input()) == "There's no category named nope.", "no category")
    reg.draft.category = "[nope]"
    check(message(reg.input()) == "There's no account named [nope].", "no account")
    check(reg.saveBlocked?.hasPrefix("It can’t be saved yet.") == true, "save blocked")

    // Cancel keeps the row and its draft; a save that fails keeps it too.
    var ran = false, cancelled = false
    reg.close(ask: { .cancel }, save: { _ in }, cancelled: { cancelled = true }, then: { ran = true })
    reg.close(ask: { .save }, save: { _ in }, then: { ran = true })
    check(cancelled && !ran && reg.editing == RegisterState.newRow && reg.draft.payee == "Corner Market", "row kept")

    // Saved through close; the next new entry keeps its date.
    reg.draft.category = " food "; reg.draft.date = "1/5/2026"
    try reg.saving()?(false)
    reg.close(ask: { .save }, save: { $0() }, then: { ran = true })
    try reg.load(file)
    check(ran && reg.editing == nil && reg.rows.count == 1 && reg.rows.first?.amountCents == -1250 && reg.rows.first?.category == "Food", "saved")
    reg.beginNew()
    check(Format.iso(reg.draft.date) == "2026-01-05", "date kept for the next entry")

    // Leaving Payee fills amount and category, but never over a typed amount.
    reg.draft.payee = "corner market"
    reg.payeeDone()
    check(reg.draft.payee == "Corner Market" && reg.draft.payment == "12.50" && reg.draft.category == "Food", "autofill")
    reg.beginNew()
    reg.draft.payee = "corner market"; reg.draft.payment = "3.00"
    reg.payeeDone()
    check(reg.draft.payment == "3.00" && reg.draft.category.isEmpty, "typed amount kept")

    // The split editor: several lines make a split, one makes a normal entry again.
    let line = { (c: Int64?, a: Int64?, cents: Int64) in SplitInput(categoryId: c, transferAccountId: a, amountCents: cents, memo: "") }
    reg.applySplit([line(food, nil, -100), line(nil, savings, -250)])
    check(reg.draft.payment == "3.50" && reg.draft.deposit.isEmpty && reg.draft.category == "--Split--" && reg.draft.keptSplits?.count == 2, "split")
    reg.applySplit([line(nil, savings, 250)])
    check(reg.draft.deposit == "2.50" && reg.draft.payment.isEmpty && reg.draft.category == "[Savings]" && reg.draft.keptSplits == nil, "one line")
    reg.endEdit()

    // An unchanged entry closes without asking; a reconciled one takes a memo, but a new amount only when allowed.
    guard let id = reg.rows.first?.id else { return }
    reg.beginEdit(id)
    check(!reg.isChanged, "opened unchanged")
    reg.draft.cleared = .reconciled
    check(reg.isChanged && reg.saveBlocked == nil, "marked reconciled")
    try save()
    reg.beginEdit(id)
    reg.draft.memo = "changed"
    check(reg.saveBlocked?.hasPrefix("This entry is reconciled.") == true, "reconciled blocked")
    try save()
    check(reg.rows.first?.memo == "changed", "reconciled memo saved")
    reg.draft.payment = "13.00"
    do { try save(); check(false, "a reconciled amount needs a yes") } catch LedgerError.Reconciled {}
    try save(allow: true)
    check(reg.rows.first?.amountCents == -1300, "reconciled amount saved when allowed")
}
do { try MainActor.assumeIsolated { try registerChecks() } } catch { check(false, "register: \(error)") }

print(failed ? "checks failed" : "all checks passed")
exit(failed ? 1 : 0)
