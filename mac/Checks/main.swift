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
    // ⌘Z in a new row under a delete brings the entry back until something is typed; a date alone is typing (LC-4).
    check(reg.isUntouchedNew, "new row untouched")
    reg.draft.date = "1/2/2026"
    check(!reg.isUntouchedNew && reg.isBlankNew, "a typed date")
    reg.draft = reg.original
    check(!reg.isUntouchedNew, "typed and cleared: ⌘Z stays with the typing")
    try reg.load(file)
    check(reg.isUntouchedNew, "a change to the file starts afresh")
    // The amount columns follow the account's type, under an open row too.
    check(reg.names.out == "Payment" && reg.names.in == "Deposit", "bank columns")
    try file.setAccountKind(ids: [savings], kind: .credit)
    let card = RegisterState(accountId: savings)
    try card.load(file)
    check(card.names.out == "Charge" && card.names.in == "Payment", "card columns")
    let blank = RegisterState(accountId: savings)
    try blank.load(file)
    blank.beginNew()
    check(message(blank.input()) == "Enter a charge or payment amount. Use 0.00 for an entry with no amount.", "no amount on a card")
    card.beginNew()
    card.draft.payee = "Half typed"
    try file.undo()
    try card.load(file)
    check(card.names.in == "Deposit" && card.draft.payee == "Half typed", "a bank account again, the open row kept")
    var closed = false
    reg.close(ask: { check(false, "asked about a blank row"); return .cancel }, save: { _ in }, then: { closed = true })
    check(closed && reg.editing == nil, "blank row closes")

    let gone = try file.addTransaction(input: TxnInput(accountId: checking, date: "2026-01-01", chkNo: "", payee: "Gone", memo: "", cleared: .none,
                                                       splits: [SplitInput(categoryId: food, transferAccountId: nil, amountCents: -100, memo: "")]))
    try file.deleteTransaction(id: gone, allowReconciled: false)
    check(try file.undoLabel() == AppModel.deletedEntry, "Undo's name for a deleted entry, which AppModel looks for")

    // The core's message about one side of a split transfer, with its date as chosen in Settings.
    _ = try file.addTransaction(input: TxnInput(accountId: checking, date: "2026-12-08", chkNo: "", payee: "Bank", memo: "", cleared: .none,
                                                splits: [SplitInput(categoryId: nil, transferAccountId: savings, amountCents: -100, memo: ""),
                                                         SplitInput(categoryId: food, transferAccountId: nil, amountCents: -100, memo: "")]))
    let side = try file.registerLines(accountId: savings)[0].id
    for (style, shown) in [(DateStyle.short, "12/8/2026"), (.padded, "12/08/2026"), (.yearFirst, "2026/12/08")] {
        UserDefaults.standard.set(style.rawValue, forKey: DateStyle.key)
        do { try file.deleteTransaction(id: side, allowReconciled: false); check(false, "one side of a split transfer deleted") } catch {
            let m = AppModel.message(error)
            check(m == "This is part of a split transfer. Edit it from the split in the other account (entry dated \(shown)).", "split transfer message: \(m)")
        }
    }
    UserDefaults.standard.removeObject(forKey: DateStyle.key)
    try file.undo()

    // The keyboard goes to the row asked for, else the selected one, else the newest; an open row gets it itself.
    let two = try [("2026-01-01", "Older"), ("2026-01-02", "Newer")].map { d, p in
        try file.addTransaction(input: TxnInput(accountId: checking, date: d, chkNo: "", payee: p, memo: "", cleared: .none,
                                                splits: [SplitInput(categoryId: food, transferAccountId: nil, amountCents: -100, memo: "")]))
    }
    try reg.load(file)
    reg.takeKeyboard()
    check(reg.wantsKeyboard && reg.selected == two[1], "keyboard on the newest")
    reg.takeKeyboard(on: two[0])
    reg.takeKeyboard(on: 999_999)
    check(reg.selected == two[0], "keyboard stays on the selected row when the one asked for is gone")
    reg.wantsKeyboard = false
    reg.beginNew()
    reg.takeKeyboard()
    check(!reg.wantsKeyboard && reg.focusEdit == 1, "keyboard in the open row")
    reg.endEdit()
    for id in two { try file.deleteTransaction(id: id, allowReconciled: false) }
    reg.selected = nil
    try reg.load(file)

    // What can't be saved says why.
    reg.beginNew()
    reg.draft.payee = "Corner Market"
    check(message(reg.input()) == "Enter a payment or deposit amount. Use 0.00 for an entry with no amount.", "no amount")
    reg.draft.payment = "12.5x"
    check(message(reg.input())?.hasPrefix("Enter the amount as a number") == true, "bad amount")
    reg.draft.payment = "12.50"; reg.draft.category = "nope"
    check(message(reg.input()) == "There’s no category named nope.", "no category")
    check(reg.unknownCategory == "nope", "unknown category can be created")
    reg.draft.category = "[nope]"
    check(message(reg.input()) == "There’s no account named [nope].", "no account")
    check(reg.unknownCategory == nil, "an unknown account can't be created as a category")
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
    var noted = line(food, nil, -100)
    noted.memo = "just one line"
    reg.applySplit([noted])
    check((try? reg.input().get().splits.first?.memo) == "just one line", "a one-line split keeps its memo")
    reg.draft.memo = "new note"
    check((try? reg.input().get().splits.first?.memo) == "just one line", "a memo from the split editor is kept")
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
    check(reg.draft.memo == "typing" && reg.isChanged, "typed row kept")
    // Its Clr still follows: Enter doesn't undo a tick, or take the entry out of Reconciled after Reconcile's Done.
    check(reg.draft.cleared == .cleared, "typed row follows a tick")
    try file.setCleared(id: id, cleared: .reconciled)
    try reg.load(file)
    try save()
    check(reg.rows.first?.cleared == .reconciled && reg.rows.first?.memo == "typing", "typed row saved, still reconciled")
    // Clr changed in the row itself is kept as typed, and asks before it leaves Reconciled.
    try reg.beginEdit(id)
    reg.draft.cleared = .none
    try file.setCleared(id: id, cleared: .cleared)
    try file.setCleared(id: id, cleared: .reconciled)
    try reg.load(file)
    check(reg.draft.cleared == .none, "typed Clr kept")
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
check(RegisterState.splitSum(["90000000000000000", "90000000000000000"]) == nil, "split amounts too large to add up are refused, not a crash")

// Synced folders are named; a plain folder isn't.
for (path, service) in [("/Users/sam/Library/Mobile Documents/com~apple~CloudDocs/Sam.ldg", "iCloud Drive"),
                        ("/Users/sam/OneDrive - Home/Sam.ldg", "OneDrive"), ("/Users/sam/Dropbox/Sam.ldg", "Dropbox"),
                        ("/Users/sam/Google Drive/Sam.ldg", "Google Drive"), ("/Users/sam/Box/Sam.ldg", "Box"),
                        ("/Users/sam/Library/CloudStorage/GoogleDrive-sam/Sam.ldg", "a cloud storage service")] {
    check(AppModel.syncService(for: path) == service, "synced: \(service)")
}
check(AppModel.syncService(for: FileManager.default.temporaryDirectory.appending(path: "Sam.ldg").path) == nil, "plain folder")

// Create New File never suggests a ledger that is there already, and creating over one is refused with the file untouched.
@MainActor func newFileChecks() throws {
    let dir = FileManager.default.temporaryDirectory.appending(path: "ledger-new-\(UUID().uuidString)")
    try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    defer { try? FileManager.default.removeItem(at: dir) }
    check(AppModel.freeName("Sam", in: dir) == "Sam", "a free name is kept")
    let sam = dir.appending(path: "Sam.ldg")
    try Data("not empty".utf8).write(to: sam)
    check(AppModel.freeName("Sam", in: dir) == "Sam 2", "a taken name gets a number")
    try Data().write(to: dir.appending(path: "Sam 2.ldg"))
    check(AppModel.freeName("Sam", in: dir) == "Sam 3", "the next free number")
    let model = AppModel()
    model.create(path: sam.path)
    check(model.file == nil && model.alert != nil, "creating over a file is refused")
    check(try Data(contentsOf: sam) == Data("not empty".utf8), "and leaves it alone")
}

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

    // More than a year to catch up is asked about first; the answer covers that many entries, not more.
    let line = ScheduleLine(accountId: model.accounts[0].id, payee: "Rent", chkNo: "", memo: "",
                            splits: [SplitInput(categoryId: nil, transferAccountId: nil, amountCents: -100, memo: "")])
    let yearsAgo = Format.iso(Format.calendar.date(byAdding: .year, value: -3, to: Date())!)
    model.run { _ = try $0.createSchedule(input: ScheduleInput(name: "Rent", kind: "bill", frequency: .yearly, anchorDay: 1, nextDue: yearsAgo, active: true, lines: [line])) }
    let made = { model.reload(); return model.balances.values.reduce(0, +) / -100 }
    model.runDueSchedules()
    let n = model.longCatchUp ?? 0
    check(n >= 3 && made() == 0, "asks before a long catch-up: \(n), made \(made())")
    model.runDueSchedules(confirmed: n - 1)
    check(model.longCatchUp == n && made() == 0, "a smaller answer doesn't cover it")
    model.runDueSchedules(confirmed: n)
    check(model.longCatchUp == nil && made() == n, "enters them once confirmed")
}
MainActor.assumeIsolated { do { try newFileChecks() } catch { check(false, "new file: \(error)") } }
MainActor.assumeIsolated { do { try reorderChecks() } catch { check(false, "order: \(error)") } }

// The Dashboard's periods, from a given day (first and last day, inclusive).
func day(_ s: String) -> Date { Format.day(iso: s)! }
func isoDay(_ d: Date) -> String { Format.iso(d) }
check(Format.day(iso: "2028-02-29").map(Format.iso) == "2028-02-29" && Format.day(iso: "not a date") == nil, "core dates and back")
check(Format.shortDate(day("2026-12-05")) == "Dec 5", "short date")
check(Format.longDate(day("2126-12-22")) == "December 22, 2126", "long date: \(Format.longDate(day("2126-12-22")))")
for (period, today, from, to) in [
    (Period.lastQuarter, "2026-02-15", "2025-10-01", "2025-12-31"), (.lastQuarter, "2026-05-31", "2026-01-01", "2026-03-31"),
    (.lastQuarter, "2026-08-31", "2026-04-01", "2026-06-30"), (.lastQuarter, "2026-11-30", "2026-07-01", "2026-09-30"),
    (.quarterToDate, "2026-11-30", "2026-10-01", "2026-11-30"),
    (.lastMonth, "2026-03-31", "2026-02-01", "2026-02-28"), (.lastMonth, "2028-03-31", "2028-02-01", "2028-02-29"),
    (.lastMonth, "2026-01-01", "2025-12-01", "2025-12-31"), (.lastYear, "2026-01-01", "2025-01-01", "2025-12-31"),
    (.monthToDate, "2026-01-01", "2026-01-01", "2026-01-01"), (.yearToDate, "2026-01-01", "2026-01-01", "2026-01-01"),
    (.last7Days, "2026-01-01", "2025-12-26", "2026-01-01"), (.last30Days, "2026-03-01", "2026-01-31", "2026-03-01"),
    (.last12Months, "2028-02-29", "2027-03-01", "2028-02-29"), (.lastYear, "2028-02-29", "2027-01-01", "2027-12-31"),
    (.last6Months, "2026-08-31", "2026-03-01", "2026-08-31"),
] as [(Period, String, String, String)] {
    let (f, t) = period.range(today: day(today))
    check(isoDay(f) == from && isoDay(t) == to, "\(period.rawValue) on \(today): \(isoDay(f))…\(isoDay(t))")
}

// Income & Expense in a new file's first month: this month alone; from the first earlier entry on, the bars end last month.
@MainActor func firstMonthChecks() throws {
    let dir = FileManager.default.temporaryDirectory.appending(path: "ledger-checks-\(UUID().uuidString)")
    try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    defer { try? FileManager.default.removeItem(at: dir) }
    let file = try LedgerFile.create(path: dir.appending(path: "checks.ldg").path)
    let checking = try file.createAccount(name: "Checking", kind: .checking), cash = try file.createAccount(name: "Cash", kind: .cash)
    let food = try file.createCategory(parentId: nil, name: "Food", income: false, description: "")
    func add(_ account: Int64, _ date: String, _ category: Int64?) throws {
        _ = try file.addTransaction(input: TxnInput(accountId: account, date: date, chkNo: "", payee: "P", memo: "", cleared: .none,
                                                    splits: [SplitInput(categoryId: category, transferAccountId: nil, amountCents: -700, memo: "")]))
    }
    func bars(_ p: Period, _ accounts: [Int64] = []) throws -> [String] { try p.incomeBars(file, accounts: accounts, today: day("2026-12-24")).bars.map(\.month) }
    try add(checking, "2026-12-03", food)
    for p in [Period.last6Months, .last12Months] { check(try bars(p) == ["2026-12-01"], "first month, \(p.rawValue): \(try bars(p))") }
    check(try Period.last12Months.incomeBars(file, accounts: [], today: day("2026-12-24")).bars.first?.expenseCents == 700, "this month's spending")
    check(try bars(.lastMonth) == Period.lastMonth.incomeBars(file, accounts: [], today: day("2026-12-24")).bars.map(\.month) && !bars(.lastMonth).contains { $0 >= "2026-12-01" }, "Last Month stays last month")
    // An earlier entry in one account: the cards that follow it end last month, even with nothing to show.
    try add(cash, "2026-11-30", nil)
    check(try bars(.last6Months).count == 6 && bars(.last6Months).last == "2026-11-01", "an earlier month has an entry")
    check(try bars(.last6Months, [checking]) == ["2026-12-01"], "a card that follows only the new account")
}
try firstMonthChecks()

// The bar chart's money axis: steps of 1, 2 or 5 × 10ⁿ from $0; a small negative bar gets only the room it needs.
for (values, domain, ticks) in [
    ([], 0.0...50, [0.0, 50]), ([5300, 1200], 0...6000, [0, 2000, 4000, 6000]),
    ([-100, 5000], -120...6000, [0, 2000, 4000, 6000]), ([-3000, 5000], -4000...6000, [-4000, -2000, 0, 2000, 4000, 6000]),
] as [([Double], ClosedRange<Double>, [Double])] {
    let s = moneyScale(values)
    check(s.domain == domain && s.ticks == ticks, "money axis for \(values): \(s)")
}

// A date box's keys: + or = a day later, − a day earlier, T today; a box that isn't a date counts from today.
for (text, key, shown) in [("3/7/2026", "+", "3/8/2026"), ("12/31/2026", "=", "1/1/2027"), ("3/1/2026", "-", "2/28/2026"),
                           ("3/1/2028", "-", "2/29/2028"), ("3/7/2026", "t", Format.today()),
                           ("not a date", "+", Format.date(Format.calendar.date(byAdding: .day, value: 1, to: Date())!))] {
    check(shiftedDate(text, key) == shown, "\(text) \(key) → \(shiftedDate(text, key))")
}

// A card's balances are typed and shown without a minus; every other kind as they are.
check(AccountKind.credit.shownSign == -1 && [AccountKind.checking, .savings, .cash].allSatisfy { $0.shownSign == 1 }, "card sign")
let cardAndChecking = [Account(id: 1, name: "Visa", kind: .credit, sortOrder: 0, closed: true, lastReconciledOn: nil),
                       Account(id: 2, name: "Checking", kind: .checking, sortOrder: 1, closed: false, lastReconciledOn: nil)]
check(cardAndChecking.isCard(1) && !cardAndChecking.isCard(2) && !cardAndChecking.isCard(3), "is a card")
check(cardAndChecking.map(\.shownName) == ["Visa (closed)", "Checking"], "closed accounts are marked")
check("  Rent ".trimmed == "Rent", "trimmed")

// A schedule's renamed payees: matched by position, each payee once, another payee in other capitals is a merge.
let payees = [("Rent", 1), ("City Water", 2), ("Gym", 3)].map {
    Payee(id: Int64($0.1), name: $0.0, amountCents: nil, categoryId: nil, transferAccountId: nil, isSplit: false, lastUsedOn: nil)
}
let renames = Rename.all(from: ["Rent", "Gym", "Rent", "City Water", "Unknown", "Gym"], to: ["Rent Co ", "gym", "Rent X", "rent", "Other", " "], payees: payees)
check(renames.map { "\($0.old.name)>\($0.new)>\($0.merge)" } == ["Rent>Rent Co>false", "Gym>gym>false", "City Water>Rent>true"],
      "schedule renames: \(renames.map { "\($0.old.name)>\($0.new)>\($0.merge)" })")
check(Rename.all(from: ["Rent"], to: ["Rent"], payees: payees).isEmpty, "unchanged payee isn't renamed")

print(failed ? "checks failed" : "all checks passed")
exit(failed ? 1 : 0)
