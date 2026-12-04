import SwiftUI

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
    /// How far a rounded-border field sets its text in from its edges (measured at Medium, 2026-12-04). The header and
    /// read rows inset their text by the same, so a value lines up with the field it is edited in.
    static let inset: CGFloat = 6
}

extension Cleared: CaseIterable {
    public static var allCases: [Cleared] { [.none, .cleared, .reconciled] }
    var name: String { switch self { case .none: "Uncleared"; case .cleared: "Cleared"; case .reconciled: "Reconciled" } }
    /// Quicken for Mac's marks (Chris 2026-12-04): gray c for Cleared, green check for Reconciled, blank for Uncleared.
    /// 14 points across at Medium, Quicken's measured size (approved by Chris); the c and check are see-through, as in Quicken.
    @ViewBuilder var mark: some View {
        switch self {
        case .none: Color.clear
        case .cleared: Image(systemName: "c.circle.fill").font(.system(size: 14 * TextSize.scale)).foregroundStyle(.secondary)
        case .reconciled: Image(systemName: "checkmark.circle.fill").font(.system(size: 14 * TextSize.scale)).foregroundStyle(.green)
        }
    }
    /// For menus and pickers, whose rows draw their own colors.
    var symbol: String { switch self { case .none: "circle"; case .cleared: "c.circle.fill"; case .reconciled: "checkmark.circle.fill" } }
}

/// The Clr column's menu, in the read row (just the mark) and the edit row (a bordered button).
struct ClrMenu: View {
    @Binding var selection: Cleared
    let bordered: Bool

    var body: some View {
        let menu = Menu {
            Picker("Clr", selection: $selection) {
                ForEach(Cleared.allCases, id: \.self) { Label($0.name, systemImage: $0.symbol).tag($0) }
            }
            .pickerStyle(.inline).labelsHidden()
        } label: {
            if bordered { selection.mark } else { selection.mark.frame(width: Col.clr).contentShape(Rectangle()) }
        }
        .menuStyle(.button)
        Group {
            if bordered { menu } else { menu.buttonStyle(.plain).menuIndicator(.hidden) }
        }
        .frame(width: Col.clr)
        .accessibilityLabel("Clr: \(selection.name)")
        .help(selection.name)
    }
}

struct ReadRow: View {
    let row: RegisterLine
    var setCleared: @MainActor @Sendable (Cleared) -> Void = { _ in }

    var body: some View {
        let t = row
        let reconciled = t.cleared == .reconciled
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 8) {
                Text(Format.date(t.date)).padding(.horizontal, Col.inset).frame(width: Col.date, alignment: .leading)
                Text(t.chkNo).padding(.horizontal, Col.inset).frame(width: Col.chk, alignment: .leading)
                Text(t.isVoid ? "VOID  \(t.payee)" : t.payee).lineLimit(1).padding(.horizontal, Col.inset).frame(maxWidth: .infinity, alignment: .leading)
                Text(t.amountCents < 0 ? Format.money(-t.amountCents) : "").padding(.horizontal, Col.inset).frame(width: Col.amount, alignment: .trailing)
                // Click opens Uncleared / Cleared / Reconciled, like Quicken's Clr menu (no Reconcile item for one entry).
                ClrMenu(selection: Binding(get: { t.cleared }, set: setCleared), bordered: false)
                Text(t.amountCents > 0 ? Format.money(t.amountCents) : "").padding(.horizontal, Col.inset).frame(width: Col.amount, alignment: .trailing)
                    .foregroundStyle(.green)  // deposits in green, as in Quicken (Chris 2026-12-04)
                Text(Format.money(row.balanceCents)).frame(width: Col.balance, alignment: .trailing)
                    .foregroundStyle(row.balanceCents < 0 ? .red : reconciled ? .secondary : .primary)
            }
            .foregroundStyle(reconciled ? .secondary : .primary)  // greyed, like paused schedules and hidden categories
            HStack(spacing: 8) {
                Color.clear.frame(width: Col.date + Col.chk + 8, height: 1)
                Text(t.category).foregroundStyle(.secondary).lineLimit(1).padding(.horizontal, Col.inset).frame(width: Col.category, alignment: .leading)
                Text(t.memo).foregroundStyle(.secondary).lineLimit(1).padding(.horizontal, Col.inset).frame(maxWidth: .infinity, alignment: .leading)
            }
            .font(TextSize.secondary())
        }
        .font(TextSize.body())
        .monospacedDigit()
        .padding(.vertical, 2)
    }
}

extension View {
    /// A mistake in this field, in a popover next to it (inline errors, SPEC Messages). Nothing to dismiss: typing clears it.
    func fieldError(_ reg: RegisterState, _ field: Field) -> some View {
        popover(isPresented: Binding(get: { reg.fieldError?.field == field }, set: { if !$0 { reg.fieldError = nil } }), arrowEdge: .bottom) {
            Text(reg.fieldError?.message ?? "").padding()
        }
    }
}

/// Column labels over the register, on ReadRow's widths and padding (approved by Chris 2026-12-04).
struct RegisterHeader: View {
    var body: some View {
        HStack(spacing: 8) {
            Text("Date").padding(.horizontal, Col.inset).frame(width: Col.date, alignment: .leading)
            Text("Chk #").padding(.horizontal, Col.inset).frame(width: Col.chk, alignment: .leading)
            Text("Payee").padding(.horizontal, Col.inset).frame(maxWidth: .infinity, alignment: .leading)
            Text("Payment").padding(.horizontal, Col.inset).frame(width: Col.amount, alignment: .trailing)
            Text("Clr").frame(width: Col.clr)
            Text("Deposit").padding(.horizontal, Col.inset).frame(width: Col.amount, alignment: .trailing)
            Text("Balance").frame(width: Col.balance, alignment: .trailing)
        }
        .font(TextSize.secondary())
        .foregroundStyle(.secondary)
        .padding(.horizontal, 8)
        .padding(.vertical, 4)
    }
}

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
                TextField("Date", text: $reg.draft.date).frame(width: Col.date).focused($focus, equals: .date).fieldError(reg, .date)
                    .onKeyPress(characters: CharacterSet(charactersIn: "+-=tT")) { k in shiftDate(k.characters); return .handled }
                TextField(reg.editing == RegisterState.newRow ? (reg.nextCheck ?? "Chk #") : "Chk #", text: $reg.draft.chk).frame(width: Col.chk).focused($focus, equals: .chk)
                SuggestField(title: "Payee", text: $reg.draft.payee, names: reg.payeeNames).focused($focus, equals: .payee)
                TextField("Payment", text: $reg.draft.payment).frame(width: Col.amount).multilineTextAlignment(.trailing)
                    .focused($focus, equals: .payment).disabled(split).fieldError(reg, .payment)
                ClrMenu(selection: $reg.draft.cleared, bordered: true)
                TextField("Deposit", text: $reg.draft.deposit).frame(width: Col.amount).multilineTextAlignment(.trailing)
                    .focused($focus, equals: .deposit).disabled(split).fieldError(reg, .deposit)
                Button("Save", action: onSave).frame(width: Col.balance, alignment: .trailing)
            }
            HStack(spacing: 8) {
                Color.clear.frame(width: Col.date + Col.chk + 8, height: 1)
                SuggestField(title: "Category", text: $reg.draft.category, names: reg.boxNames.all, pick: reg.boxNames.pick, parts: true).frame(width: Col.category)
                    .focused($focus, equals: .category).disabled(split).fieldError(reg, .category)
                Button("Split…", action: onSplit)
                TextField("Memo", text: $reg.draft.memo).focused($focus, equals: .memo)
            }
        }
        .textFieldStyle(.roundedBorder)
        .font(TextSize.body())
        .controlSize(TextSize.controlSize())
        .monospacedDigit()
        // Only from the keyboard: a click on a field in a selected table row also sends the field's action, which would save.
        .onSubmit { if NSApp.currentEvent?.type == .keyDown { onSave() } }
        .onExitCommand(perform: onCancel)
        .onChange(of: focus) { old, _ in
            if old == .payee { onPayeeDone() }
            // Amounts are shown as money once left, "0" as 0.00, like every other amount field (moneyField).
            if old == .payment { reg.draft.payment = Format.tidyMoney(reg.draft.payment) }
            if old == .deposit { reg.draft.deposit = Format.tidyMoney(reg.draft.deposit) }
        }
        .onChange(of: reg.fieldError) { _, e in if let f = e?.field { focus = f } }
        .onChange(of: reg.draft) { reg.fieldError = nil }  // typing fixes it, so the message goes
    }

    func shiftDate(_ k: String) {
        let base = Format.day(reg.draft.date) ?? Date()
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
    /// MainView's Transfer Money, shown here so it can come after Filter.
    let canTransfer: Bool
    let transfer: () -> Void
    /// A change the core refused because the entry is reconciled; retried with allowReconciled on confirm.
    @State private var guarded: Guarded?
    @State private var splitting = false
    @State private var reconciling = false
    /// Relabel's Filter: a magnifier in the toolbar opens the field in a popover (Chris, 2026-12-04), so it can sit left of the actions.
    @State private var isShowingFilter = false
    @FocusState private var isFilterFocused: Bool
    @Environment(\.openWindow) private var openWindow
    @AppStorage(TextSize.key) private var textSize = 1
    struct Guarded { let change: (Bool) throws -> Void; let then: () -> Void }

    var body: some View {
        Group {
            if reg.allAccounts {
                SearchResults(model: model, query: reg.filter)
            } else {
                RegisterTable(reg: reg, version: reg.version,
                              edit: { EditHost(reg: reg, onSave: save, onCancel: cancel, onPayeeDone: reg.payeeDone, onSplit: { splitting = true }) },
                              open: open, menu: menu, setCleared: setCleared)
                    .id(textSize)  // rebuilt so row heights and widths follow View > Text Size
                    // Runs up under the toolbar, so macOS 26 draws its scroll edge over the rows and the header, like Relabel.
                    .ignoresSafeArea(.container, edges: .top)
            }
        }
            .overlay(alignment: .topTrailing) { filterAnchor }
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
                if reg.saveBlocked == nil { Button("Save") { save { reg.endEdit() } } }
                Button("Don’t Save", role: .destructive) { reg.endEdit() }
                Button("Cancel", role: .cancel) {}
            } message: {
                if let why = reg.saveBlocked { Text(why) }
            }
            .task(id: model.revision) { if reg.loadedRevision != model.revision { reload() } }  // a save has reloaded already
            .task(id: model.jump) { takeJump() }
            .sheet(isPresented: $splitting) { SplitEditor(reg: reg, onDone: reg.applySplit) }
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
                // The search field's scopes, centered in the header while filtering (Scheduled's segmented picker).
                if isShowingFilter || !reg.filter.isEmpty || reg.allAccounts {
                    ToolbarItem(placement: .principal) {
                        Picker("Search", selection: $reg.allAccounts) {
                            Text("This Account").tag(false)
                            Text("All Accounts").tag(true)
                        }
                        .pickerStyle(.segmented)
                        .labelsHidden()
                    }
                }
                ToolbarGap()
                ToolbarItem { filterButton }
                ToolbarGap()
                ToolbarItem {
                    Button("Transfer Money…", systemImage: "arrow.left.arrow.right", action: transfer)
                        .help("Transfer Money")
                        .disabled(!canTransfer)
                }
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

    /// Relabel's magnifier: tinted while a filter is set, so a hidden filter still shows. ⌘F opens it, as it did the search field.
    private var filterButton: some View {
        Button { isShowingFilter = true } label: {
            // The same glyph either way, tinted while set (the filled circle read as a blue blob in the toolbar).
            Label("Filter", systemImage: "magnifyingglass")
                .foregroundStyle(reg.filter.isEmpty ? AnyShapeStyle(.primary) : AnyShapeStyle(.tint))
        }
        .keyboardShortcut("f")
        .help("Filter Register (⌘F)")
        .accessibilityValue(reg.filter.isEmpty ? "Off" : "On, \(reg.filter)")
    }

    /// Where the Filter popover hangs from, as in Relabel: a point at the top right of the register, not the magnifier,
    /// which can fold into the toolbar's » menu in a narrow window (a popover with nothing on screen to point at quits AppKit).
    private var filterAnchor: some View {
        Color.clear
            .frame(width: 1, height: 1)
            .popover(isPresented: $isShowingFilter, arrowEdge: .bottom) {
                TextField("Filter", text: $reg.filter, prompt: Text(reg.allAccounts ? "Search All Accounts" : "Filter Register"))
                    .textFieldStyle(.roundedBorder)
                    .labelsHidden()
                    .frame(width: 220)
                    .focused($isFilterFocused)
                    .onAppear { isFilterFocused = true }
                    .onSubmit { isShowingFilter = false }
                    .padding(12)
            }
            // After the popover, so the arrow points at this point and not the middle of the padding: under the magnifier,
            // 159 pt in from the register's right edge (measured), which keeps the popover inside the window.
            .padding(.trailing, 159)
            .accessibilityHidden(true)
    }

    /// A search result in this account: clear the search and scroll the register to it, opening it to edit if asked
    /// (the reconcile window's Edit).
    private func takeJump() {
        guard let j = model.jump, j.accountId == reg.accountId else { return }
        model.jump = nil
        reg.filter = ""
        reg.allAccounts = false
        reg.jumpTo = j.txnId
        reg.applyFilter()
        if j.edit { open(j.txnId) }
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
        do throws(DraftError) {
            guard let change = try reg.saving() else { return }
            attempt(change, then: { reload(); then() })
        } catch {
            // Shown next to its field (the cursor goes there too); anything else as an alert.
            if error.field != nil { reg.fieldError = error } else { model.alert = error.message }
        }
    }

    /// Esc.
    private func cancel() { close {} }

    /// Closes the row being edited, then runs `then`. Asks Save / Don't Save / Cancel first if something was changed.
    private func close(cancelled: () -> Void = {}, then: @escaping () -> Void) {
        reg.close(ask: {
            let ask = NSAlert()
            ask.messageText = reg.editing == RegisterState.newRow ? "Save this new entry?" : "Save changes to this entry?"
            ask.addButton(withTitle: "Save")
            ask.addButton(withTitle: "Cancel")
            ask.addButton(withTitle: "Don’t Save")
            switch ask.runModal() {
            case .alertFirstButtonReturn: return .save
            case .alertThirdButtonReturn: return .discard
            default: return .cancel
            }
        }, save: { save(then: $0) }, cancelled: cancelled, then: then)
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

    /// The entry's own open row is closed first, or it would go on editing what the change replaced.
    private func change(_ t: RegisterLine, _ c: @escaping (Bool) throws -> Void) {
        if reg.editing == t.id { close { attempt(c) } } else { attempt(c) }
    }

    /// The Clr menu. Picking Reconciled asks nothing; leaving Reconciled asks first, as the edit row does.
    private func setCleared(_ t: RegisterLine, _ c: Cleared) {
        guard let file = model.file, c != t.cleared else { return }
        change(t) { allow in
            if t.cleared == .reconciled && !allow { throw LedgerError.Reconciled(message: "") }
            try file.setCleared(id: t.id, cleared: c)
        }
    }

    private func menu(_ row: RegisterLine) -> [(String, () -> Void)] {
        guard let file = model.file else { return [] }
        let t = row
        func change(_ c: @escaping (Bool) throws -> Void) { self.change(t, c) }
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
