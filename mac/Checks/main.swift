// Checks the app's plain logic (the Windows tests for the same rules). Run mac/check.sh.
import Foundation

@MainActor func check(_ ok: Bool, _ what: String, line: Int = #line) { if !ok { print("FAILED line \(line): \(what)"); failed = true } }
var failed = false
setvbuf(stdout, nil, _IONBF, 0)  // so a crash still shows what failed

// Suggestions, look-alike payees, money text and typed dates are the core's (core/src/text.rs, tested there).
// These check the app's side: the calls, the chosen date format, and the Mac's region.
check(suggestions(names: ["Food:Groceries", "Rent"], typed: "gro") == ["Food:Groceries"], "suggestions reach the core")
check(similarPayees(names: ["City Water", "city water"]).map(\.into) == ["City Water"], "look-alikes reach the core")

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

// Edges of a typed date: two digits far ahead are 19YY, and year-first reads three short parts as YY/M/D.
for (style, s, iso) in [(DateStyle.short, "1/4/99", "1999-01-04"), (.yearFirst, "1/2/26", "2001-02-26"), (.yearFirst, "1/2/2026", "2026-01-02"),
                        (.short, "2/29/2028", "2028-02-29"), (.short, "2/29/2027", nil), (.short, "2/29/2100", nil)] as [(DateStyle, String, String?)] {
    UserDefaults.standard.set(style.rawValue, forKey: DateStyle.key)
    check(Format.iso(s) == iso, "\(s) in \(style)")
}
UserDefaults.standard.removeObject(forKey: DateStyle.key)
check(Format.iso(Format.today()) == Format.todayIso() && Format.day("3/7/2026") == Format.calendar.date(from: DateComponents(year: 2026, month: 3, day: 7)), "today and day()")
for (t, s) in [("00:05", "12:05 AM"), ("09:30", "9:30 AM"), ("12:00", "12:00 PM"), ("23:59", "11:59 PM")] { check(Format.time(t) == s, "time \(t)") }
check(Format.time("noon") == nil, "refuses a non-time")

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
    // One dated today doesn't stick, so new rows follow the calendar past midnight.
    reg.draft.date = Format.today(); reg.draft.payee = "Today"; reg.draft.payment = "1.00"
    try reg.saving()?(false)
    check(RegisterState.lastNewDate == nil, "today doesn't stick")
    reg.endEdit()
    try reg.load(file)
    reg.beginNew()
    check(reg.draft.date == Format.today(), "next new row starts today")

    // Leaving Payee fills amount and category, but never over a typed amount.
    reg.draft.payee = "corner market"
    reg.payeeDone()
    check(reg.draft.payee == "Corner Market" && reg.draft.payment == "12.50" && reg.draft.category == "Food", "autofill")
    reg.beginNew()
    reg.draft.payee = "corner market"; reg.draft.payment = "3.00"
    reg.payeeDone()
    check(reg.draft.payment == "3.00" && reg.draft.category.isEmpty, "typed amount kept")
    reg.beginNew()
    reg.draft.payee = "CORNER MARKET"; reg.draft.category = "[Savings]"
    reg.payeeDone()
    check(reg.draft.payee == "Corner Market" && reg.draft.payment == "12.50" && reg.draft.category == "[Savings]", "typed category kept")

    // The split editor: several lines make a split, one makes a normal entry again.
    let line = { (c: Int64?, a: Int64?, cents: Int64) in SplitInput(categoryId: c, transferAccountId: a, amountCents: cents, memo: "") }
    reg.applySplit([line(food, nil, -100), line(nil, savings, -250)])
    check(reg.draft.payment == "3.50" && reg.draft.deposit.isEmpty && reg.draft.category == "--Split--" && reg.draft.keptSplits?.count == 2, "split")
    reg.applySplit([line(nil, savings, 250)])
    check(reg.draft.deposit == "2.50" && reg.draft.payment.isEmpty && reg.draft.category == "[Savings]" && reg.draft.keptSplits == nil, "one line")
    reg.endEdit()

    // An unchanged entry closes without asking; a reconciled one takes a memo, but a new amount only when allowed.
    guard let id = reg.rows.first?.id else { return }
    try reg.beginEdit(id)
    check(!reg.isChanged, "opened unchanged")
    reg.draft.cleared = .reconciled
    check(reg.isChanged && reg.saveBlocked == nil, "marked reconciled")
    try save()
    try reg.beginEdit(id)
    reg.draft.memo = "changed"
    check(reg.saveBlocked?.hasPrefix("This entry is reconciled.") == true, "reconciled blocked")
    try save()
    check(reg.rows.first?.memo == "changed", "reconciled memo saved")
    reg.draft.payment = "13.00"
    do { try save(); check(false, "a reconciled amount needs a yes") } catch LedgerError.Reconciled {}
    try save(allow: true)
    check(reg.rows.first?.amountCents == -1300, "reconciled amount saved when allowed")
    // Clr away from Reconciled in the edit row asks too, like the row's Clr menu.
    try reg.beginEdit(id)
    reg.draft.cleared = .cleared
    do { try save(); check(false, "leaving Reconciled needs a yes") } catch LedgerError.Reconciled {}
    check(reg.rows.first?.cleared == .reconciled, "still reconciled")
    try save(allow: true)
    check(reg.rows.first?.cleared == .cleared, "Clr changed when allowed")

    // An open, untouched entry follows a change made in another window (a tick in Reconcile), so Enter can't save the old state.
    try reg.beginEdit(id)
    try file.toggleCleared(txnId: id)
    try reg.load(file)
    check(reg.editing == id && reg.draft.cleared == .none && !reg.isChanged, "untouched row re-read")
    // A row being typed in keeps what was typed.
    reg.draft.memo = "typing"
    try file.toggleCleared(txnId: id)
    try reg.load(file)
    check(reg.draft.memo == "typing" && reg.draft.cleared == .none, "typed row kept")
    reg.endEdit()
}
// The missed-entries question: a 2-line Group due today enters 2 entries but misses nothing.
do {
    let today = "2026-03-10"
    let line = ScheduleLine(accountId: 1, payee: "Rent", chkNo: "", memo: "", splits: [SplitInput(categoryId: nil, transferAccountId: nil, amountCents: -100, memo: "")])
    var s = ScheduleInput(name: "Bills", kind: "group", frequency: .monthly, anchorDay: 10, nextDue: today, active: true, lines: [line, line])
    check(s.missedEntries(today: today) == nil, "2-line group due today doesn't ask")
    s.nextDue = "2026-02-10"
    check(s.missedEntries(today: today) == 4, "2-line group two dates due asks for 4")
    s.lines = [line]
    check(s.missedEntries(today: today) == 2, "1-line bill two dates due asks for 2")
}
do { try MainActor.assumeIsolated { try registerChecks() } } catch { check(false, "register: \(error)") }

// The split editor's Remaining: lines as typed, empty ones count as 0, a mistyped one leaves it unknown.
check(RegisterState.splitSum(["12.50", "", "1,000.00"]) == 101_250, "split sum")
check(RegisterState.splitSum(["12.50", "12,50"]) == nil && RegisterState.splitSum([]) == 0, "split sum unknown or empty")

// Synced folders are named; a plain folder isn't.
for (path, service) in [("/Users/sam/Library/Mobile Documents/com~apple~CloudDocs/Sam.ldg", "iCloud Drive"),
                        ("/Users/sam/OneDrive - Home/Sam.ldg", "OneDrive"), ("/Users/sam/Dropbox/Sam.ldg", "Dropbox"),
                        ("/Users/sam/Library/CloudStorage/GoogleDrive-sam/Sam.ldg", "a cloud storage service")] {
    check(AppModel.syncService(for: path) == service, "synced: \(service)")
}
check(AppModel.syncService(for: FileManager.default.temporaryDirectory.appending(path: "Sam.ldg").path) == nil, "plain folder")

// Reordering one sidebar group keeps the other groups' accounts in their places.
@MainActor func reorderChecks() throws {
    let dir = FileManager.default.temporaryDirectory.appending(path: "ledger-order-\(UUID().uuidString)")
    try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    defer { try? FileManager.default.removeItem(at: dir) }
    let model = AppModel()
    defer { model.close() }  // also forgets the path the checks' own defaults remembered
    model.create(path: dir.appending(path: "order.ldg").path)
    for (name, kind) in [("Checking", AccountKind.checking), ("Savings", .savings), ("Joint", .checking)] {
        model.run { _ = try $0.createAccount(name: name, kind: kind) }
    }
    let checking = model.accounts.filter { $0.kind == .checking }
    model.move(in: checking, from: IndexSet(integer: 1), to: 0)
    check(model.alert == nil && model.accounts.map(\.name) == ["Joint", "Savings", "Checking"], "account order")
}
MainActor.assumeIsolated { do { try reorderChecks() } catch { check(false, "order: \(error)") } }

print(failed ? "checks failed" : "all checks passed")
exit(failed ? 1 : 0)
