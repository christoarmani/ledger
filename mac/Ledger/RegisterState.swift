import Foundation
import Observation

/// One account's register: rows from the core, plus the row being edited.
@Observable @MainActor
final class RegisterState {
    static let newRow: Int64 = -1

    let accountId: Int64
    private(set) var rows: [RegisterLine] = []
    /// Weak: the app owns it, and an old register kept around by its table would keep a closed file open.
    private weak var file: LedgerFile?
    /// Category full names by id, and transfer names ("[Savings]") by account id.
    private(set) var categoryNames: [Int64: String] = [:]
    private(set) var transferNames: [Int64: String] = [:]
    private(set) var categoryIds: [String: Int64] = [:]
    private(set) var transferIds: [String: Int64] = [:]
    /// What the Payee and Category boxes suggest.
    private(set) var payeeNames: [String] = []
    private(set) var boxNames = BoxNames()
    var filter = ""
    /// Search scope: false filters this register, true searches every account.
    var allAccounts = false
    /// An entry to select and scroll to on the next table update.
    var jumpTo: Int64?
    /// The entry selected in the table, which the Account menu acts on (N18).
    var selected: Int64?
    var editing: Int64?
    var draft = Draft() { didSet { if draft != original { typedIn = true } } }
    /// Something was typed in the open row, even if it was undone or cleared since.
    @ObservationIgnored private var typedIn = false
    /// The draft as the row was opened.
    private(set) var original = Draft()
    /// The filter text the register on screen was filtered by.
    private(set) var appliedFilter = ""
    /// Bumped whenever the table must reload.
    private(set) var version = 0
    var shown: [RegisterLine] = []
    var nextCheck: String?
    /// The model's revision the rows are from.
    var loadedRevision = -1

    /// Chk # shows only for checking and cash (AccountKind.hasChecks).
    let showsChk: Bool
    /// The amount columns' names, read with the rows: a new type in Edit Account can change them under an open row.
    private(set) var names = AmountNames.bank

    init(accountId: Int64, showsChk: Bool = true) { self.accountId = accountId; self.showsChk = showsChk }

    func load(_ file: LedgerFile) throws {
        self.file = file
        rows = try file.registerLines(accountId: accountId)
        (categoryNames, transferNames, categoryIds, transferIds) = try Self.categoryMaps(file)
        payeeNames = try file.payees(search: "").map(\.name)
        boxNames = try BoxNames(file, account: accountId)
        nextCheck = try file.nextCheckNumber(accountId: accountId)
        names = try file.accounts().isCard(accountId) ? .card : .bank
        if draft == original { typedIn = false }  // a change to the file starts ⌘Z afresh
        if let id = editing, id != Self.newRow {
            if let line = rows.first(where: { $0.id == id }) {
                // Untouched, it follows a change made elsewhere (a tick, a payee merge), so Enter can't save the old state over it.
                if let t = try? file.transaction(id: id), case let now = Draft(t, category: line.category) {
                    if draft == original {
                        if now != draft { draft = now; original = now }
                    } else if draft.cleared == original.cleared {
                        // Being typed in, it keeps what was typed. Its Clr still follows a tick or Reconcile's Done,
                        // unless Clr itself was changed here: Enter would take the entry out of Reconciled again.
                        draft.cleared = now.cleared
                        original.cleared = now.cleared
                    }
                }
            } else {
                editing = nil  // gone (undone, or deleted from another window)
            }
        }
        applyFilter()
    }

    /// What a Category box shows for a split entry.
    static let splitText = "--Split--"

    /// A line's Category box text: its transfer account ("[Savings]"), else its category's full name, else empty.
    static func categoryText(category: Int64?, transfer: Int64?, _ names: [Int64: String], _ transfers: [Int64: String]) -> String {
        transfer.flatMap { transfers[$0] } ?? category.flatMap { names[$0] } ?? ""
    }

    /// Category names by id, transfer names ("[Savings]") by account id, and both back by lowercased name.
    static func categoryMaps(_ file: LedgerFile) throws -> ([Int64: String], [Int64: String], [String: Int64], [String: Int64]) {
        var names: [Int64: String] = [:], tNames: [Int64: String] = [:], ids: [String: Int64] = [:], tIds: [String: Int64] = [:]
        for c in try file.categories(search: "", filter: .all) {
            if c.kind == "transfer" { tNames[c.id] = c.fullName; tIds[c.fullName.lowercased()] = c.id }
            else { names[c.id] = c.fullName; ids[c.fullName.lowercased()] = c.id }
        }
        return (names, tNames, ids, tIds)
    }

    func applyFilter() {
        let f = allAccounts ? "" : filter.trimmingCharacters(in: .whitespaces).lowercased()
        shown = f.isEmpty ? rows : rows.filter { r in
            [r.payee, r.memo, r.chkNo, r.category, Format.money(abs(r.amountCents))]
                .contains { $0.lowercased().contains(f) }
        }
        if !allAccounts { appliedFilter = filter }
        version += 1
    }

    func beginEdit(_ id: Int64) throws {
        // Rows carry no split lines; the full entry is fetched for the one row being edited.
        guard let line = rows.first(where: { $0.id == id }), let t = try file?.transaction(id: id) else { return }
        draft = Draft(t, category: line.category)
        original = draft
        editing = id
        opened += 1
        version += 1
    }

    /// The date of the last new entry saved in any register, so a batch of older (or future) entries keeps its date. An entry
    /// dated today leaves nil, so new rows follow the calendar past midnight. A core date (YYYY-MM-DD), so Settings > Date format
    /// can change. Kept in memory only: after a restart new entries start at today.
    static var lastNewDate: String?

    func beginNew() {
        draft = Draft()
        draft.date = Self.lastNewDate.map(Format.date) ?? Format.today()
        original = draft
        typedIn = false
        editing = Self.newRow
        opened += 1
        version += 1
    }

    /// Counts each time a row is opened, so the table can tell the same open row from one opened again (R2-6).
    private(set) var opened = 0

    func endEdit() { editing = nil; fieldError = nil; version += 1 }

    /// The table takes the keyboard at its next update; `focusEdit` counts the times the open row should instead.
    @ObservationIgnored var wantsKeyboard = false
    private(set) var focusEdit = 0

    /// Puts the keyboard in the register (Return in the sidebar, Esc from an open row): on `row`, else the selected entry,
    /// else the newest. An open row gets it instead, at its date.
    func takeKeyboard(on row: Int64? = nil) {
        guard !allAccounts else { return }
        guard editing == nil else { focusEdit += 1; return }
        let ids = shown.map(\.id)
        selected = [row, selected].compactMap { $0 }.first(where: ids.contains) ?? ids.last
        wantsKeyboard = true
        version += 1
    }

    /// A mistake found on Save, shown next to its field until the draft changes.
    var fieldError: DraftError?

    /// True for a new row nobody has typed in. A date or Clr alone isn't an entry.
    var isBlankNew: Bool {
        editing == Self.newRow && draft.payee.isEmpty && draft.payment.isEmpty && draft.deposit.isEmpty
            && draft.category.isEmpty && draft.memo.isEmpty && draft.chk.isEmpty
    }

    /// True for a new row nobody has typed in, not even a date.
    var isUntouchedNew: Bool { editing == Self.newRow && !typedIn }

    /// True when closing the row would lose something.
    var isChanged: Bool { editing != nil && !isBlankNew && (editing == Self.newRow || draft != original) }

    /// The core input for the draft, or a message saying what's wrong.
    func input() -> Result<TxnInput, DraftError> {
        guard let date = Format.iso(draft.date) else { return .failure(DraftError("Enter the date as \(DateStyle.current.hint).", field: .date)) }
        let pay = draft.payment.isEmpty ? 0 : parseMoney(text: draft.payment)
        let dep = draft.deposit.isEmpty ? 0 : parseMoney(text: draft.deposit)
        guard let pay, let dep else { return .failure(DraftError("Enter the amount as a number, like 12.50.", field: pay == nil ? .payment : .deposit)) }
        // 0.00 is fine when typed. A split entry's amount comes from its lines.
        if draft.keptSplits == nil, draft.payment.isEmpty, draft.deposit.isEmpty {
            return .failure(DraftError("Enter a \(names.out.lowercased()) or \(names.in.lowercased()) amount. Use 0.00 for an entry with no amount.", field: .payment))
        }
        let amount = dep - pay
        var splits: [SplitInput]
        if let kept = draft.keptSplits {
            // A split entry's lines are changed in the split editor; here only the other fields change.
            splits = kept
        } else {
            // The line's memo isn't on the row, and exports and search prefer it: a new Memo replaces it.
            let stale = draft.memo != original.memo && draft.splitMemo == original.splitMemo
            var line = SplitInput(categoryId: nil, transferAccountId: nil, amountCents: amount, memo: stale ? "" : draft.splitMemo)
            do { try line.setCategory(draft.category, categoryIds, transferIds) } catch { return .failure(DraftError(error.message, field: .category)) }
            splits = [line]
        }
        return .success(TxnInput(accountId: accountId, date: date, chkNo: draft.chk.trimmingCharacters(in: .whitespaces),
                                 payee: draft.payee.trimmingCharacters(in: .whitespaces),
                                 memo: draft.memo, cleared: draft.cleared, splits: splits))
    }

    /// The name in the Category box when no category has it and one could be made from it (not a transfer, a split or a
    /// subcategory): saving offers to create it, so a new file's first entry isn't sent to Manage first.
    var unknownCategory: String? {
        let name = draft.category.trimmingCharacters(in: .whitespaces)
        guard draft.keptSplits == nil, !name.isEmpty, !name.hasPrefix("["), !name.contains(":"), categoryIds[name.lowercased()] == nil else { return nil }
        return name
    }

    /// The change that saves the open row; its argument is allowReconciled. Nil when there is nothing to save:
    /// Enter on an untouched new row saves nothing.
    func saving() throws(DraftError) -> ((Bool) throws -> Void)? {
        guard let file, let id = editing, !isBlankNew else { return nil }
        let input = try input().get()
        guard id == Self.newRow else {
            // The core doesn't guard Clr, so leaving Reconciled here asks first, as the Clr menu does.
            let leavesReconciled = original.cleared == .reconciled && input.cleared != .reconciled
            return { allow in
                if leavesReconciled && !allow { throw LedgerError.Reconciled(message: "") }
                try file.editTransaction(id: id, input: input, allowReconciled: allow)
            }
        }
        return { _ in
            _ = try file.addTransaction(input: input)
            Self.lastNewDate = input.date == Format.todayIso() ? nil : input.date
        }
    }

    enum CloseAnswer { case save, discard, cancel }

    /// Closes the row being edited, then runs `then`. If something was changed, asks first. Cancel, or an entry that can't
    /// be saved (`save` doesn't call back), keeps the row open and runs `cancelled` or nothing.
    func close(ask: () -> CloseAnswer, save: (@escaping () -> Void) -> Void, cancelled: () -> Void = {}, then: @escaping () -> Void) {
        guard isChanged else { if editing != nil { endEdit() }; then(); return }
        switch ask() {
        case .save: save { self.endEdit(); then() }
        case .discard: endEdit(); then()
        case .cancel: cancelled()
        }
    }

    /// Why the open row can't be saved as the window closes, or nil.
    var saveBlocked: String? {
        guard isChanged else { return nil }
        if original.cleared == .reconciled { return "This entry is reconciled. To save it, choose Cancel, then Save on the row." }
        if case .failure(let e) = input() { return "It can’t be saved yet. \(e.message)" }
        return nil
    }

    /// The split editor's lines added up, as typed (empty lines count as 0); nil while one isn't a number.
    static func splitSum(_ amounts: [String]) -> Int64? {
        amounts.reduce(Int64(0)) { acc, a in
            guard let acc else { return nil }
            return a.isEmpty ? acc : parseMoney(text: a).map { acc + $0 }
        }
    }

    /// One line back from the split editor makes a normal entry again; several make a split entry.
    func applySplit(_ lines: [SplitInput]) {
        let total = lines.reduce(Int64(0)) { $0 + $1.amountCents }
        draft.payment = total <= 0 ? Format.money(-total) : ""
        draft.deposit = total > 0 ? Format.money(total) : ""
        if lines.count == 1, let l = lines.first {
            draft.keptSplits = nil
            draft.splitMemo = l.memo
            draft.category = Self.categoryText(category: l.categoryId, transfer: l.transferAccountId, categoryNames, transferNames)
        } else {
            draft.keptSplits = lines
            draft.category = Self.splitText
        }
    }

    /// Leaving Payee with the whole name of a memorized payee (the box completes it while typing): fill its amount and category,
    /// by the core's rule (N5). A saved payee that wasn't retyped stays as it is.
    /// Returns the amount field it filled, if any.
    @discardableResult func payeeDone() -> Field? {
        guard let file else { return nil }
        let typed = draft.payee.trimmingCharacters(in: .whitespaces)
        guard !typed.isEmpty, draft.payee != original.payee, let match = try? file.payeeDefaults(name: typed) else { return nil }
        draft.payee = match.name
        let fill = payeeFill(payee: match, accountId: accountId, hasAmount: !draft.payment.isEmpty || !draft.deposit.isEmpty || draft.keptSplits != nil,
                             hasCategory: !draft.category.trimmingCharacters(in: .whitespaces).isEmpty)
        if let a = fill.amountCents {
            if a < 0 { draft.payment = Format.money(-a) } else { draft.deposit = Format.money(a) }
        }
        if let c = fill.categoryId {
            draft.category = categoryNames[c] ?? draft.category
        } else if let a = fill.transferAccountId {
            draft.category = transferNames[a] ?? draft.category
        }
        return fill.amountCents.map { $0 < 0 ? .payment : .deposit }
    }
}

extension SplitInput {
    /// Sets what a Category box holds: "[Savings]" is a transfer account, anything else a category, empty neither.
    mutating func setCategory(_ text: String, _ categoryIds: [String: Int64], _ transferIds: [String: Int64]) throws(DraftError) {
        let name = text.trimmingCharacters(in: .whitespaces)
        categoryId = nil; transferAccountId = nil
        if name.hasPrefix("[") {
            guard let a = transferIds[name.lowercased()] else { throw DraftError("There’s no account named \(name).") }
            transferAccountId = a
        } else if !name.isEmpty {
            guard let c = categoryIds[name.lowercased()] else { throw DraftError("There’s no category named \(name).") }
            categoryId = c
        }
    }
}

/// The register's two amount columns: money out, then money in. A credit card calls them Charge and Payment (Chris, 2026-12-24).
struct AmountNames {
    let out: String, `in`: String
    static let bank = AmountNames(out: "Payment", in: "Deposit"), card = AmountNames(out: "Charge", in: "Payment")
}

/// The edit row's fields, for focus and for where a mistake is shown.
enum Field: Hashable { case date, chk, payee, payment, deposit, category, memo }

struct DraftError: Error, Equatable, ExpressibleByStringLiteral {
    let message: String
    /// The edit row's field the mistake is in, if it's in one.
    var field: Field?
    init(stringLiteral value: String) { message = value }
    init(_ m: String, field: Field? = nil) { message = m; self.field = field }
}

struct Draft: Equatable {
    var date = ""
    var chk = ""
    var payee = ""
    var payment = ""
    var deposit = ""
    var cleared = Cleared.none
    var category = ""
    var memo = ""
    /// Set for a split entry, whose amount and lines only the split editor changes.
    var keptSplits: [SplitInput]?
    /// The memo of the only line. Shown in the split editor alone; kept as it was.
    var splitMemo = ""

    init() {}
    init(_ t: Txn, category: String) {
        date = Format.date(t.date)
        chk = t.chkNo
        payee = t.payee
        // A zero entry shows 0.00, since saving needs an amount.
        payment = t.amountCents <= 0 ? Format.money(-t.amountCents) : ""
        deposit = t.amountCents > 0 ? Format.money(t.amountCents) : ""
        cleared = t.cleared
        self.category = category
        memo = t.memo
        if t.splits.count > 1 {
            keptSplits = t.splits.map { SplitInput(categoryId: $0.categoryId, transferAccountId: $0.transferAccountId, amountCents: $0.amountCents, memo: $0.memo) }
        } else {
            splitMemo = t.splits.first?.memo ?? ""
        }
    }
}
