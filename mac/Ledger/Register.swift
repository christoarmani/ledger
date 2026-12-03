import SwiftUI

/// One account's register: rows from the core, plus the row being edited.
@Observable @MainActor
final class RegisterState {
    static let newRow: Int64 = -1

    let accountId: Int64
    private(set) var rows: [RegisterLine] = []
    private var file: LedgerFile?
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
    var editing: Int64?
    var draft = Draft()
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

    init(accountId: Int64) { self.accountId = accountId }

    func load(_ file: LedgerFile) throws {
        self.file = file
        rows = try file.registerLines(accountId: accountId)
        (categoryNames, transferNames, categoryIds, transferIds) = try Self.categoryMaps(file)
        payeeNames = try file.payees(search: "").map(\.name)
        boxNames = try BoxNames(file, account: accountId)
        nextCheck = try file.nextCheckNumber(accountId: accountId)
        // The entry being edited is gone (undone, or deleted from another window).
        if let id = editing, id != Self.newRow, !rows.contains(where: { $0.id == id }) { editing = nil }
        applyFilter()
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

    func beginEdit(_ id: Int64) {
        // Rows carry no split lines; the full entry is fetched for the one row being edited.
        guard let line = rows.first(where: { $0.id == id }), let t = try? file?.transaction(id: id) else { return }
        draft = Draft(t, category: line.category)
        original = draft
        editing = id
        version += 1
    }

    /// The date of the last new entry saved in any register, so a batch of older entries keeps its date.
    /// A core date (YYYY-MM-DD), so View > Date Format can change. Kept in memory only: after a restart new entries start at today.
    static var lastNewDate: String?

    func beginNew() {
        draft = Draft()
        draft.date = Self.lastNewDate.map(Format.date) ?? Format.today()
        original = draft
        editing = Self.newRow
        version += 1
    }

    func endEdit() { editing = nil; version += 1 }

    /// True for a new row nobody has typed in. A date or Clr alone isn't an entry.
    var isBlankNew: Bool {
        editing == Self.newRow && draft.payee.isEmpty && draft.payment.isEmpty && draft.deposit.isEmpty
            && draft.category.isEmpty && draft.memo.isEmpty && draft.chk.isEmpty
    }

    /// True when closing the row would lose something.
    var isChanged: Bool { editing != nil && !isBlankNew && (editing == Self.newRow || draft != original) }

    /// The core input for the draft, or a message saying what's wrong.
    func input() -> Result<TxnInput, DraftError> {
        guard let date = Format.iso(draft.date) else { return .failure(DraftError("Enter the date as \(DateStyle.current.hint).")) }
        let pay = draft.payment.isEmpty ? 0 : parseMoney(text: draft.payment)
        let dep = draft.deposit.isEmpty ? 0 : parseMoney(text: draft.deposit)
        guard let pay, let dep else { return .failure("Enter the amount as a number, like 12.50.") }
        // 0.00 is fine when typed. A split entry's amount comes from its lines.
        if draft.keptSplits == nil, draft.payment.isEmpty, draft.deposit.isEmpty {
            return .failure("Enter a payment or deposit amount. Use 0.00 for an entry with no amount.")
        }
        let amount = dep - pay
        var splits: [SplitInput]
        if let kept = draft.keptSplits {
            // A split entry's lines are changed in the split editor; here only the other fields change.
            splits = kept
        } else {
            var line = SplitInput(categoryId: nil, transferAccountId: nil, amountCents: amount, memo: "")
            do { try line.setCategory(draft.category, categoryIds, transferIds) } catch { return .failure(error) }
            splits = [line]
        }
        return .success(TxnInput(accountId: accountId, date: date, chkNo: draft.chk.trimmingCharacters(in: .whitespaces),
                                 payee: draft.payee.trimmingCharacters(in: .whitespaces),
                                 memo: draft.memo, cleared: draft.cleared, splits: splits))
    }
}

extension SplitInput {
    /// Sets what a Category box holds: "[Savings]" is a transfer account, anything else a category, empty neither.
    mutating func setCategory(_ text: String, _ categoryIds: [String: Int64], _ transferIds: [String: Int64]) throws(DraftError) {
        let name = text.trimmingCharacters(in: .whitespaces)
        categoryId = nil; transferAccountId = nil
        if name.hasPrefix("[") {
            guard let a = transferIds[name.lowercased()] else { throw DraftError("There's no account named \(name).") }
            transferAccountId = a
        } else if !name.isEmpty {
            guard let c = categoryIds[name.lowercased()] else { throw DraftError("There's no category named \(name).") }
            categoryId = c
        }
    }
}

struct DraftError: Error, ExpressibleByStringLiteral {
    let message: String
    init(stringLiteral value: String) { message = value }
    init(_ m: String) { message = m }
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
        }
    }
}

// Fixed register columns (approved by Chris 2026-12-01: hand-built two-line row with fixed widths).
/// View > Text Size: Small / Medium / Large, as system text styles. Register widths and heights follow the style's size.
enum TextSize {
    static let key = "textSize"
    /// 0 Small, 1 Medium (default), 2 Large.
    static var current: Int { min(max(UserDefaults.standard.object(forKey: key) as? Int ?? 1, 0), 2) }
    static func body(_ s: Int = current) -> Font { [Font.callout, .body, .title3][min(max(s, 0), 2)] }
    static func secondary(_ s: Int = current) -> Font { [Font.footnote, .callout, .body][s] }
    static func controlSize(_ s: Int = current) -> ControlSize { [ControlSize.small, .regular, .large][s] }
    /// Callout 12, body 13, title3 15 points on macOS.
    static var scale: CGFloat { [12.0 / 13, 1, 15.0 / 13][current] }
}

/// View > Text Size for a page's or sheet's controls. Never put it around a `.toolbar` or the NavigationSplitView:
/// it reaches the toolbar too and squeezes its round buttons into ovals.
private struct TextControlSize: ViewModifier {
    @AppStorage(TextSize.key) private var textSize = 1
    func body(content: Content) -> some View { content.controlSize(TextSize.controlSize(min(max(textSize, 0), 2))) }
}
extension View {
    func textControlSize() -> some View { modifier(TextControlSize()) }
}

enum Col {
    static var date: CGFloat { 92 * TextSize.scale }
    static var chk: CGFloat { 56 * TextSize.scale }
    static var amount: CGFloat { 96 * TextSize.scale }
    static var clr: CGFloat { 44 * TextSize.scale }
    static var balance: CGFloat { 104 * TextSize.scale }
    static var category: CGFloat { 220 * TextSize.scale }
}

extension Cleared {
    var letter: String { switch self { case .none: ""; case .cleared: "c"; case .reconciled: "R" } }
}

struct ReadRow: View {
    let row: RegisterLine

    var body: some View {
        let t = row
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 8) {
                Text(Format.date(t.date)).frame(width: Col.date, alignment: .leading)
                Text(t.chkNo).frame(width: Col.chk, alignment: .leading)
                Text(t.isVoid ? "VOID  \(t.payee)" : t.payee).lineLimit(1).frame(maxWidth: .infinity, alignment: .leading)
                Text(t.amountCents < 0 ? Format.money(-t.amountCents) : "").frame(width: Col.amount, alignment: .trailing)
                Text(t.cleared.letter).frame(width: Col.clr)
                Text(t.amountCents > 0 ? Format.money(t.amountCents) : "").frame(width: Col.amount, alignment: .trailing)
                Text(Format.money(row.balanceCents)).frame(width: Col.balance, alignment: .trailing)
                    .foregroundStyle(row.balanceCents < 0 ? .red : .primary)
            }
            HStack(spacing: 8) {
                Color.clear.frame(width: Col.date + Col.chk + 8, height: 1)
                Text(t.category).foregroundStyle(.secondary).lineLimit(1).frame(width: Col.category, alignment: .leading)
                Text(t.memo).foregroundStyle(.secondary).lineLimit(1).frame(maxWidth: .infinity, alignment: .leading)
            }
            .font(TextSize.secondary())
        }
        .font(TextSize.body())
        .monospacedDigit()
        .padding(.vertical, 2)
    }
}

enum Field: Hashable { case date, chk, payee, payment, deposit, category, memo }

struct EditRow: View {
    @Bindable var reg: RegisterState
    @FocusState.Binding var focus: Field?
    let onSave: () -> Void
    let onCancel: () -> Void
    let onPayeeDone: () -> Void
    let onSplit: () -> Void

    var body: some View {
        let split = reg.draft.keptSplits != nil
        VStack(alignment: .leading, spacing: 4) {
            HStack(spacing: 8) {
                TextField("Date", text: $reg.draft.date).frame(width: Col.date).focused($focus, equals: .date)
                    .onKeyPress(characters: CharacterSet(charactersIn: "+-=tT")) { k in shiftDate(k.characters); return .handled }
                TextField(reg.editing == RegisterState.newRow ? (reg.nextCheck ?? "Chk #") : "Chk #", text: $reg.draft.chk).frame(width: Col.chk).focused($focus, equals: .chk)
                SuggestField(title: "Payee", text: $reg.draft.payee, names: reg.payeeNames).focused($focus, equals: .payee)
                TextField("Payment", text: $reg.draft.payment).frame(width: Col.amount).multilineTextAlignment(.trailing)
                    .focused($focus, equals: .payment).disabled(split)
                Picker("Clr", selection: $reg.draft.cleared) {
                    Text("–").tag(Cleared.none)
                    Text("c").tag(Cleared.cleared)
                    Text("R").tag(Cleared.reconciled)
                }
                .labelsHidden().frame(width: Col.clr)
                TextField("Deposit", text: $reg.draft.deposit).frame(width: Col.amount).multilineTextAlignment(.trailing)
                    .focused($focus, equals: .deposit).disabled(split)
                Color.clear.frame(width: Col.balance, height: 1)
            }
            HStack(spacing: 8) {
                Color.clear.frame(width: Col.date + Col.chk + 8, height: 1)
                SuggestField(title: "Category", text: $reg.draft.category, names: reg.boxNames.all, pick: reg.boxNames.pick, parts: true).frame(width: Col.category)
                    .focused($focus, equals: .category).disabled(split)
                Button("Split…", action: onSplit).controlSize(.small)
                TextField("Memo", text: $reg.draft.memo).focused($focus, equals: .memo)
                Button("Save", action: onSave).controlSize(.small)
            }
        }
        .textFieldStyle(.roundedBorder)
        .font(TextSize.body())
        .controlSize(TextSize.controlSize())
        .monospacedDigit()
        // Only from the keyboard: a click on a field in a selected table row also sends the field's action, which would save.
        .onSubmit { if NSApp.currentEvent?.type == .keyDown { onSave() } }
        .onExitCommand(perform: onCancel)
        .onChange(of: focus) { old, _ in if old == .payee { onPayeeDone() } }
    }

    func shiftDate(_ k: String) {
        let base = Format.parseDate(reg.draft.date) ?? Date()
        let new: Date = switch k {
        case "+", "=": Format.calendar.date(byAdding: .day, value: 1, to: base)!
        case "-": Format.calendar.date(byAdding: .day, value: -1, to: base)!
        default: Date()
        }
        reg.draft.date = Format.date(new)
    }
}

struct RegisterView: View {
    let model: AppModel
    @State var reg: RegisterState
    /// A change the core refused because the entry is reconciled; retried with allowReconciled on confirm.
    @State private var guarded: Guarded?
    @State private var splitting = false
    @State private var reconciling = false
    @Environment(\.openWindow) private var openWindow
    @AppStorage(TextSize.key) private var textSize = 1
    struct Guarded { let change: (Bool) throws -> Void; let then: () -> Void }

    var body: some View {
        Group {
            if reg.allAccounts {
                SearchResults(model: model, query: reg.filter)
            } else {
                RegisterTable(reg: reg, version: reg.version,
                              edit: { EditHost(reg: reg, onSave: save, onCancel: cancel, onPayeeDone: payeeDone, onSplit: { splitting = true }) },
                              open: open, menu: menu)
                    .id(textSize)  // rebuilt so row heights and widths follow View > Text Size
            }
        }
            .searchable(text: $reg.filter, placement: .toolbar, prompt: reg.allAccounts ? "Search All Accounts" : "Filter Register")
            .searchScopes($reg.allAccounts) {
                Text("This Account").tag(false)
                Text("All Accounts").tag(true)
            }
            .onChange(of: reg.filter) { filterChanged() }
            .onChange(of: reg.allAccounts) { filterChanged() }
            .onAppear {
                model.closeEntry = { close(then: $0) }
                // Undo could change the saved entry under the open row. A new row isn't touched by it, so it stays open.
                model.beforeUndo = { if reg.editing == RegisterState.newRow { $0() } else { close(then: $0) } }
            }
            // Closing the window. Save is offered only when it would work, because the window closes either way.
            .dismissalConfirmationDialog(reg.editing == RegisterState.newRow ? "Save this new entry?" : "Save changes to this entry?",
                                         shouldPresent: reg.isChanged) {
                if saveBlocked == nil { Button("Save") { save { reg.endEdit() } } }
                Button("Don’t Save", role: .destructive) { reg.endEdit() }
                Button("Cancel", role: .cancel) {}
            } message: {
                if let why = saveBlocked { Text(why) }
            }
            .task(id: model.revision) { if reg.loadedRevision != model.revision { reload() } }  // a save has reloaded already
            .task(id: model.jump) { takeJump() }
            .sheet(isPresented: $splitting) { SplitEditor(reg: reg, onDone: applySplit) }
            .sheet(isPresented: $reconciling) {
                ReconcileStartSheet(model: model, accountId: reg.accountId, accountName: model.accounts.first { $0.id == reg.accountId }?.name ?? "",
                                    priorCents: reg.rows.filter { $0.cleared == .reconciled }.reduce(0) { $0 + $1.amountCents }) {
                    openWindow(id: "reconcile", value: reg.accountId)
                }
            }
            .confirmationDialog("This entry is reconciled.", isPresented: Binding(get: { guarded != nil }, set: { if !$0 { guarded = nil } })) {
                Button("Change It Anyway") { if let g = guarded { guarded = nil; attempt(g.change, allow: true, then: g.then) } }
                Button("Cancel", role: .cancel) {}
            } message: {
                Text("Changing it will change your reconciled balance.")
            }
            .textControlSize()  // the toolbar stays outside it, or its circles turn into ovals
            .toolbar {
                ToolbarGap()
                ToolbarItem {
                    Button("Reconcile…", systemImage: "checkmark.circle") {
                        // An unfinished reconcile (Finish Later) resumes at the ticking step.
                        if (try? model.file?.reconcileSession(accountId: reg.accountId)) != nil {
                            openWindow(id: "reconcile", value: reg.accountId)
                        } else {
                            reconciling = true
                        }
                    }
                    .help("Reconcile")
                }
                ToolbarGap()
                ToolbarItem {
                    Button("New Entry", systemImage: "square.and.pencil") { close { reg.beginNew() } }
                        .keyboardShortcut("n")
                        .help("New Entry")
                }
            }
    }

    /// Why the open row can't be saved as the window closes, or nil.
    private var saveBlocked: String? {
        guard reg.isChanged else { return nil }
        if reg.original.cleared == .reconciled { return "This entry is reconciled. To save it, choose Cancel, then Save on the row." }
        if case .failure(let e) = reg.input() { return "It can’t be saved yet. \(e.message)" }
        return nil
    }

    /// A search result in this account: clear the search and scroll the register to it.
    private func takeJump() {
        guard let j = model.jump, j.accountId == reg.accountId else { return }
        model.jump = nil
        reg.filter = ""
        reg.allAccounts = false
        reg.jumpTo = j.txnId
        reg.applyFilter()
    }

    private func reload() {
        guard let file = model.file else { return }
        #if DEBUG
        let t = Date()
        defer { print(String(format: "register: %d rows loaded in %.0f ms", reg.rows.count, Date().timeIntervalSince(t) * 1000)) }
        #endif
        do { try reg.load(file); reg.loadedRevision = model.revision } catch { model.alert = AppModel.message(error) }
    }

    /// Runs a change; a Reconciled refusal asks first, other errors show an alert.
    private func attempt(_ change: @escaping (Bool) throws -> Void, allow: Bool = false, then: @escaping () -> Void = {}) {
        do {
            try change(allow)
            model.changed()
            then()
        } catch LedgerError.Reconciled {
            guarded = Guarded(change: change, then: then)
        } catch {
            model.alert = AppModel.message(error)
        }
    }

    /// `then` runs once the entry is saved; Enter saves the row and opens a new blank one.
    private func save() { save { reg.beginNew() } }

    private func save(then: @escaping () -> Void) {
        guard let file = model.file, let id = reg.editing else { return }
        // Enter on an untouched new row saves nothing.
        if reg.isBlankNew { return }
        switch reg.input() {
        case .failure(let e): model.alert = e.message
        case .success(let input):
            let wasNew = id == RegisterState.newRow
            attempt({ allow in
                if wasNew { _ = try file.addTransaction(input: input) } else { try file.editTransaction(id: id, input: input, allowReconciled: allow) }
            }, then: {
                if wasNew { RegisterState.lastNewDate = input.date }
                reload()
                then()
            })
        }
    }

    /// Esc.
    private func cancel() { close {} }

    /// Closes the row being edited, then runs `then`. If something was changed, asks Save / Don't Save / Cancel first;
    /// Cancel, or an entry that can't be saved, keeps the row open and runs `cancelled` or nothing.
    private func close(cancelled: () -> Void = {}, then: @escaping () -> Void) {
        guard reg.isChanged else { if reg.editing != nil { reg.endEdit() }; then(); return }
        let ask = NSAlert()
        ask.messageText = reg.editing == RegisterState.newRow ? "Save this new entry?" : "Save changes to this entry?"
        ask.addButton(withTitle: "Save")
        ask.addButton(withTitle: "Cancel")
        ask.addButton(withTitle: "Don’t Save")
        switch ask.runModal() {
        case .alertFirstButtonReturn: save { reg.endEdit(); then() }
        case .alertThirdButtonReturn: reg.endEdit(); then()
        default: cancelled()
        }
    }

    /// Opens a saved entry in place of the row being edited.
    private func open(_ id: Int64) {
        guard id != reg.editing else { return }
        close { reg.beginEdit(id) }
    }

    /// Filtering closes the row being edited; Cancel puts the old filter back. Asked after the view update, because the
    /// question is modal and inside an update it is dropped.
    private func filterChanged() {
        guard !reg.allAccounts, reg.filter != reg.appliedFilter else { reg.applyFilter(); return }
        DispatchQueue.main.async {
            close(cancelled: { reg.filter = reg.appliedFilter }) { reg.applyFilter() }
        }
    }

    /// One line back from the split editor makes a normal entry again; several make a split entry.
    private func applySplit(_ lines: [SplitInput]) {
        let total = lines.reduce(Int64(0)) { $0 + $1.amountCents }
        reg.draft.payment = total <= 0 ? Format.money(-total) : ""
        reg.draft.deposit = total > 0 ? Format.money(total) : ""
        if lines.count == 1, let l = lines.first {
            reg.draft.keptSplits = nil
            reg.draft.category = l.transferAccountId.flatMap { reg.transferNames[$0] } ?? l.categoryId.flatMap { reg.categoryNames[$0] } ?? ""
        } else {
            reg.draft.keptSplits = lines
            reg.draft.category = "--Split--"
        }
    }

    /// Leaving Payee with the whole name of a memorized payee (the box completes it while typing): fill its amount and category.
    /// A saved payee that wasn't retyped stays as it is.
    private func payeeDone() {
        guard let file = model.file else { return }
        let typed = reg.draft.payee.trimmingCharacters(in: .whitespaces)
        guard !typed.isEmpty, reg.draft.payee != reg.original.payee, let found = try? file.payees(search: typed),
              let match = found.first(where: { $0.name == typed }) ?? found.first(where: { $0.name.caseInsensitiveCompare(typed) == .orderedSame })
        else { return }
        reg.draft.payee = match.name
        // Fill only an entry with no amount yet, so editing an old entry never overwrites it.
        guard reg.draft.payment.isEmpty, reg.draft.deposit.isEmpty, reg.draft.keptSplits == nil else { return }
        if let a = match.amountCents, a != 0 {
            if a < 0 { reg.draft.payment = Format.money(-a) } else { reg.draft.deposit = Format.money(a) }
        }
        if !match.isSplit, let c = match.categoryId {
            reg.draft.category = reg.categoryNames[c] ?? reg.draft.category
        } else if !match.isSplit, let a = match.transferAccountId, a != reg.accountId {
            // A transfer payee fills its account ([Savings]); never this register's own account.
            reg.draft.category = reg.transferNames[a] ?? reg.draft.category
        }
    }

    private func menu(_ row: RegisterLine) -> [(String, () -> Void)] {
        guard let file = model.file else { return [] }
        let t = row
        // The entry's own open row is closed first, or it would go on editing what the change replaced.
        func change(_ c: @escaping (Bool) throws -> Void) {
            if reg.editing == t.id { close { attempt(c) } } else { attempt(c) }
        }
        return [
            ("Edit", { open(t.id) }),
            (t.isVoid ? "Unvoid" : "Void", { change { try file.setVoid(id: t.id, isVoid: !t.isVoid, allowReconciled: $0) } }),
            ("Delete", { change { try file.deleteTransaction(id: t.id, allowReconciled: $0) } }),
        ]
    }
}

/// The edit row in its own hosting view, with its own focus scope.
struct EditHost: View {
    let reg: RegisterState
    let onSave: () -> Void
    let onCancel: () -> Void
    let onPayeeDone: () -> Void
    let onSplit: () -> Void
    @FocusState private var focus: Field?

    var body: some View {
        EditRow(reg: reg, focus: $focus, onSave: onSave, onCancel: onCancel, onPayeeDone: onPayeeDone, onSplit: onSplit)
            .padding(.horizontal, 8)
            .onAppear { DispatchQueue.main.async { focus = .date } }
    }
}
