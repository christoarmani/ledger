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

/// One width per column in every register and table (N13); dates and money are right-aligned everywhere.
enum Col {
    static var date: CGFloat { 92 * TextSize.scale }
    /// The register's Date column, wider by the calendar button beside the box while Settings shows it (Dad, 2026-12-15).
    static func registerDate(_ calendar: Bool) -> CGFloat { date + (calendar ? CalendarButton.width + CalendarButton.gap : 0) }
    static var chk: CGFloat { 56 * TextSize.scale }
    static var amount: CGFloat { 96 * TextSize.scale }
    static var clr: CGFloat { 44 * TextSize.scale }
    static var balance: CGFloat { 104 * TextSize.scale }
    static var category: CGFloat { 220 * TextSize.scale }
    /// Bill / Income / Expense in the Scheduled and Categories tables.
    static var type: CGFloat { 80 * TextSize.scale }
    /// How far a rounded-border field sets its text in from its edges (measured at Medium, 2026-12-04). The header and
    /// read rows inset their text by the same, so a value lines up with the field it is edited in.
    static let inset: CGFloat = 6
}

extension AccountKind {
    /// Chk # shows only in Spending accounts: checking and cash (Chris, 2026-12-04).
    var hasChecks: Bool { self == .checking || self == .cash }
}

extension Cleared: CaseIterable {
    public static var allCases: [Cleared] { [.none, .cleared, .reconciled] }
    var name: String { switch self { case .none: "Uncleared"; case .cleared: "Cleared"; case .reconciled: "Reconciled" } }
    /// Quicken for Mac's marks (Chris 2026-12-04): gray c for Cleared, green check for Reconciled, blank for Uncleared.
    /// 14 points across at Medium, Quicken's measured size (approved by Chris); the c and check are see-through, as in Quicken.
    /// `green` is View > Show Deposits in Green; the check is dimmed like the reconciled row it marks (Chris 2026-12-04).
    @ViewBuilder func mark(green: Bool) -> some View {
        switch self {
        case .none: Color.clear
        case .cleared: Image(systemName: "c.circle.fill").font(.system(size: 14 * TextSize.scale)).foregroundStyle(.secondary)
        case .reconciled: Image(systemName: "checkmark.circle.fill").font(.system(size: 14 * TextSize.scale)).foregroundStyle(green ? AnyShapeStyle(.green.secondary) : AnyShapeStyle(.secondary))
        }
    }
    /// For menus and pickers, whose rows draw their own colors.
    var symbol: String { switch self { case .none: "circle"; case .cleared: "c.circle.fill"; case .reconciled: "checkmark.circle.fill" } }
}

/// The Clr column's menu, in the read row (just the mark) and the edit row (a bordered button).
struct ClrMenu: View {
    @Binding var selection: Cleared
    @AppStorage(greenDepositsKey) private var green = true
    let bordered: Bool

    var body: some View {
        let menu = Menu {
            Picker("Clr", selection: $selection) {
                ForEach(Cleared.allCases, id: \.self) { Label($0.name, systemImage: $0.symbol).tag($0) }
            }
            .pickerStyle(.inline).labelsHidden()
        } label: {
            if bordered { selection.mark(green: green) } else { selection.mark(green: green).frame(width: Col.clr).contentShape(Rectangle()) }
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
    var showsChk = true
    var names = AmountNames.bank
    @AppStorage(greenDepositsKey) private var greenDeposits = true
    @AppStorage(calendarButtonsKey) private var calendarButtons = false
    var setCleared: @MainActor @Sendable (Cleared) -> Void = { _ in }

    var body: some View {
        let t = row
        let reconciled = t.cleared == .reconciled
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 8) {
                Text(Format.date(t.date)).padding(.horizontal, Col.inset).frame(width: Col.registerDate(calendarButtons), alignment: .trailing)
                if showsChk { Text(t.chkNo).padding(.horizontal, Col.inset).frame(width: Col.chk, alignment: .leading) }
                Text(t.isVoid ? "VOID  \(t.payee)" : t.payee).lineLimit(1).padding(.horizontal, Col.inset).frame(maxWidth: .infinity, alignment: .leading)
                Text(t.amountCents < 0 ? Format.money(-t.amountCents) : "").padding(.horizontal, Col.inset).frame(width: Col.amount, alignment: .trailing)
                    .accessibilityLabel("\(names.out) \(Format.money(-t.amountCents))").accessibilityHidden(t.amountCents >= 0)  // VoiceOver says which column (N18)
                // Click opens Uncleared / Cleared / Reconciled, like Quicken's Clr menu (no Reconcile item for one entry).
                ClrMenu(selection: Binding(get: { t.cleared }, set: setCleared), bordered: false)
                Text(t.amountCents > 0 ? Format.money(t.amountCents) : "").padding(.horizontal, Col.inset).frame(width: Col.amount, alignment: .trailing)
                    .accessibilityLabel("\(names.in) \(Format.money(t.amountCents))").accessibilityHidden(t.amountCents <= 0)
                    // Deposits in green, as in Quicken, dimmed like the rest of a reconciled row; or the row's own color (Chris 2026-12-04).
                    .foregroundStyle(greenDeposits ? AnyShapeStyle(reconciled ? AnyShapeStyle(.green.secondary) : AnyShapeStyle(.green))
                                                   : AnyShapeStyle(reconciled ? .secondary : .primary))
                Text(Format.money(row.balanceCents)).frame(width: Col.balance, alignment: .trailing)
                    .accessibilityLabel("Balance \(Format.money(row.balanceCents))")
                    .foregroundStyle(row.balanceCents < 0 ? .red : reconciled ? .secondary : .primary)
            }
            .foregroundStyle(reconciled ? .secondary : .primary)  // greyed, like paused schedules and hidden categories
            HStack(spacing: 8) {
                Color.clear.frame(width: Col.registerDate(calendarButtons) + (showsChk ? Col.chk + 8 : 0), height: 1)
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
            Text(reg.fieldError?.message ?? "").padding(12)  // every popover's padding (N16)
        }
    }
}

/// Column labels over the register, on ReadRow's widths and padding (approved by Chris 2026-12-04).
struct RegisterHeader: View {
    var showsChk = true
    var names = AmountNames.bank
    @AppStorage(calendarButtonsKey) private var calendarButtons = false
    var body: some View {
        HStack(spacing: 8) {
            Text("Date").padding(.horizontal, Col.inset).frame(width: Col.registerDate(calendarButtons), alignment: .trailing)
            if showsChk { Text("Chk #").padding(.horizontal, Col.inset).frame(width: Col.chk, alignment: .leading) }
            Text("Payee").padding(.horizontal, Col.inset).frame(maxWidth: .infinity, alignment: .leading)
            Text(names.out).padding(.horizontal, Col.inset).frame(width: Col.amount, alignment: .trailing)
            Text("Clr").frame(width: Col.clr)
            Text(names.in).padding(.horizontal, Col.inset).frame(width: Col.amount, alignment: .trailing)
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
    @AppStorage(calendarButtonsKey) private var calendarButtons = false
    @FocusState.Binding var focus: Field?
    let onSave: () -> Void
    let onCancel: () -> Void
    let onPayeeDone: () -> Field?
    let onSplit: () -> Void

    var body: some View {
        let split = reg.draft.keptSplits != nil
        VStack(alignment: .leading, spacing: 4) {
            HStack(spacing: 8) {
                // The calendar button goes left of the box in the register, so the date lines up with the dates above (Chris, 2026-12-16).
                HStack(spacing: CalendarButton.gap) {
                    CalendarButton(text: $reg.draft.date)
                    TextField("Date", text: $reg.draft.date).frame(width: Col.date).multilineTextAlignment(.trailing).focused($focus, equals: .date).fieldError(reg, .date)
                        .onKeyPress(characters: CharacterSet(charactersIn: "+-=tT")) { k in reg.draft.date = shiftedDate(reg.draft.date, k.characters); return .handled }
                }
                if reg.showsChk {
                    TextField(reg.editing == RegisterState.newRow ? (reg.nextCheck ?? "Chk #") : "Chk #", text: $reg.draft.chk).frame(width: Col.chk).focused($focus, equals: .chk)
                }
                SuggestField(title: "Payee", text: $reg.draft.payee, names: reg.payeeNames, onPick: { focus = .payment }).focused($focus, equals: .payee)
                TextField(reg.names.out, text: $reg.draft.payment).frame(width: Col.amount).multilineTextAlignment(.trailing)
                    .focused($focus, equals: .payment).disabled(split).fieldError(reg, .payment)
                ClrMenu(selection: $reg.draft.cleared, bordered: true)
                TextField(reg.names.in, text: $reg.draft.deposit).frame(width: Col.amount).multilineTextAlignment(.trailing)
                    .focused($focus, equals: .deposit).disabled(split).fieldError(reg, .deposit)
                Button("Save", action: onSave).frame(width: Col.balance, alignment: .trailing)
            }
            HStack(spacing: 8) {
                Color.clear.frame(width: Col.registerDate(calendarButtons) + (reg.showsChk ? Col.chk + 8 : 0), height: 1)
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
        .onChange(of: focus) { old, new in
            // Moving on to the amount: go to the one the payee filled, selected so typing replaces it, as the date is (Chris, 2026-12-05).
            if old == .payee, let f = onPayeeDone(), new == .payment || new == .deposit {
                focus = f
                // Select All once the box has the new text. Not a TextSelection binding: in these right-aligned boxes it drew
                // short highlights and cut the placeholder ("Payn") (Chris, 2026-12-05).
                DispatchQueue.main.async { NSApp.sendAction(#selector(NSText.selectAll(_:)), to: nil, from: nil) }
            }
            // Amounts are shown as money once left, "0" as 0.00, like every other amount field (moneyField).
            if old == .payment { reg.draft.payment = Format.tidyMoney(reg.draft.payment) }
            if old == .deposit { reg.draft.deposit = Format.tidyMoney(reg.draft.deposit) }
        }
        .onChange(of: reg.fieldError) { _, e in if let f = e?.field { focus = f } }
        .onChange(of: reg.draft) { reg.fieldError = nil }  // typing fixes it, so the message goes
        // An entry has one amount: typing in one box empties the other, as in Quicken (Chris, 2026-12-05).
        .onChange(of: reg.draft.payment) { _, v in if focus == .payment, !v.isEmpty { reg.draft.deposit = "" } }
        .onChange(of: reg.draft.deposit) { _, v in if focus == .deposit, !v.isEmpty { reg.draft.payment = "" } }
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
    /// The entry the delete question is about (N14).
    @State private var deletingEntry: RegisterLine?
    /// A category name typed on an entry that no category has, while asking whether to create it; `then` as in `save`.
    @State private var newCategory: (name: String, then: () -> Void)?
    @State private var splitting = false
    @State private var reconciling = false
    /// Relabel's Filter: a magnifier in the toolbar opens the field in a popover (Chris, 2026-12-04), so it can sit left of the actions.
    @State private var isShowingFilter = false
    @Environment(\.openWindow) private var openWindow
    /// A card's register takes a statement (File > Import Statement, or a CSV dropped on it).
    private var isCard: Bool { !reg.allAccounts && model.accounts.isCard(reg.accountId) }
    @AppStorage(TextSize.key) private var textSize = 1
    /// Holds closures, so it isn't Sendable and its dialog can't use Binding(isSet:).
    struct Guarded { let change: (Bool) throws -> Void; let then: () -> Void }

    var body: some View {
        Group {
            if reg.allAccounts {
                SearchResults(model: model, query: reg.filter)
            } else {
                RegisterTable(reg: reg, version: reg.version,
                              edit: { EditHost(reg: reg, onSave: save, onCancel: cancel, onPayeeDone: reg.payeeDone, onSplit: { splitting = true }) },
                              open: open, cancel: cancel, menu: menu, setCleared: setCleared,
                              dropStatement: isCard ? { openWindow(value: StatementFile(accountId: reg.accountId, path: $0.path)) } : nil)
                    .id(textSize)  // rebuilt so row heights and widths follow View > Text Size
                    // A filter that matches nothing says so, as Search and the Manage pages do (N15).
                    .overlay {
                        let f = reg.appliedFilter.trimmingCharacters(in: .whitespaces)
                        if reg.shown.isEmpty, reg.editing == nil, !f.isEmpty { ContentUnavailableView.search(text: f) }
                    }
                    // Runs up under the toolbar, so macOS 26 draws its scroll edge over the rows and the header, like Relabel.
                    .ignoresSafeArea(.container, edges: .top)
            }
        }
            .overlay(alignment: .topTrailing) { filterAnchor }
            .onChange(of: reg.filter) { filterChanged() }
            .onChange(of: reg.allAccounts) { filterChanged() }
            .onAppear {
                model.closeEntry = { close(then: $0) }
                model.focusRegister = { reg.takeKeyboard() }
                // Undo could change the saved entry under the open row. A new row isn't touched by it, so it stays open.
                model.beforeUndo = { if reg.editing == RegisterState.newRow { $0() } else { close(then: $0) } }
                model.inUntouchedNewRow = {
                    // The cursor's box, by the table it is in: the Filter box has its own typing to undo.
                    let box = (NSApp.keyWindow?.firstResponder as? NSTextView)?.delegate as? NSView
                    return reg.isUntouchedNew && box?.enclosingScrollView?.documentView is RegisterNSTable
                }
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
            .deleteDialog(deletingEntry?.payee ?? "", isPresented: Binding(isSet: $deletingEntry), presenting: deletingEntry,
                          message: "Edit > Undo brings it back.") { t in
                guard let file = model.file else { return }
                change(t) { try file.deleteTransaction(id: t.id, allowReconciled: $0) }
            }
            .confirmationDialog("This entry is reconciled", isPresented: Binding(get: { guarded != nil }, set: { if !$0 { guarded = nil } })) {
                Button("Change It Anyway") { if let g = guarded { guarded = nil; attempt(g.change, allow: true, then: g.then) } }
                Button("Cancel", role: .cancel) {}
            } message: {
                Text("Changing it will change your reconciled balance.")
            }
            .confirmationDialog("There’s no category named “\(newCategory?.name ?? "")”. Create it?",
                                isPresented: Binding(get: { newCategory != nil }, set: { if !$0 { newCategory = nil } }), presenting: newCategory) { new in
                Button("Create Category") {
                    guard let file = model.file else { return }
                    do {
                        // Money in makes it an income category; Manage can change that.
                        _ = try file.createCategory(parentId: nil, name: new.name, income: reg.draft.payment.isEmpty && !reg.draft.deposit.isEmpty, description: "")
                        reload(); model.changed()
                        save(then: new.then)
                    } catch { model.alert = AppModel.message(error) }
                }
                Button("Cancel", role: .cancel) { reg.fieldError = DraftError("There’s no category named \(new.name).", field: .category) }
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
                if isCard {
                    ToolbarGap()
                    ToolbarItem {
                        Button("Import Statement…", systemImage: "square.and.arrow.down") { chooseStatement(reg.accountId, openWindow) }
                            .help("Import Statement")
                    }
                }
                ToolbarGap()
                ToolbarItem {
                    Button("Transfer Money…", systemImage: "arrow.left.arrow.right", action: transfer)
                        .help("Transfer Money")
                        .disabled(!canTransfer)
                }
                ToolbarGap()
                ToolbarItem {
                    Button("Reconcile…", systemImage: "checkmark.circle", action: reconcile)
                        .help("Reconcile")
                }
                ToolbarGap()
                ToolbarItem {
                    Button("New Entry", systemImage: "plus", action: newEntry)  // ⌘N is in the Account menu
                        .help("New Entry")
                }
            }
            .focusedSceneValue(\.accountActions, AccountActions(
                newEntry: newEntry, transfer: canTransfer ? transfer : nil, reconcile: reconcile,
                entry: reg.allAccounts ? nil : reg.shown.first { $0.id == reg.selected },
                setCleared: setCleared, toggleVoid: toggleVoid, delete: { deletingEntry = $0 },
                card: isCard ? reg.accountId : nil))
    }

    private func newEntry() { close { reg.beginNew() } }

    private func reconcile() {
        // An unfinished reconcile (Finish Later) resumes at the ticking step.
        do {
            if try model.file?.reconcileSession(accountId: reg.accountId) != nil {
                openWindow(id: "reconcile", value: reg.accountId)
            } else {
                reconciling = true
            }
        } catch {
            model.alert = AppModel.message(error)
        }
    }

    private func toggleVoid(_ t: RegisterLine) {
        guard let file = model.file else { return }
        change(t) { try file.setVoid(id: t.id, isVoid: !t.isVoid, allowReconciled: $0) }
    }

    private var filterButton: some View {
        FilterButton(isShowing: $isShowingFilter, text: reg.filter, help: "Filter Register (⌘F)")
    }

    /// 159 pt in from the register's right edge (measured) is under the magnifier, and keeps the popover inside the window.
    private var filterAnchor: some View {
        FilterAnchor(isShowing: $isShowingFilter, text: $reg.filter, prompt: reg.allAccounts ? "Search All Accounts" : "Filter Register", trailing: 159)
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
            if error.field == .category, let name = reg.unknownCategory { newCategory = (name, then) }
            else if error.field != nil { reg.fieldError = error } else { model.alert = error.message }
        }
    }

    /// Esc. The keyboard goes back to the entry in the register; from a new one, to it if it was saved, else to the newest.
    private func cancel() {
        let open = reg.editing, before = Set(reg.shown.map(\.id))
        close {
            let new = reg.shown.first { !before.contains($0.id) } ?? reg.shown.last
            reg.takeKeyboard(on: open == RegisterState.newRow ? new?.id : open)
        }
    }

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
        close { do { try reg.beginEdit(id) } catch { model.alert = AppModel.message(error) } }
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
        guard model.file != nil else { return [] }
        let t = row
        return [
            ("Edit", { open(t.id) }),
            (t.isVoid ? "Unvoid" : "Void", { toggleVoid(t) }),
            ("Delete", { deletingEntry = t }),
        ]
    }
}

/// What the Account menu does in the register on screen (N18).
struct AccountActions {
    let newEntry: () -> Void
    /// Nil when there is nothing to transfer to.
    let transfer: (() -> Void)?
    let reconcile: () -> Void
    /// The selected entry, if any.
    let entry: RegisterLine?
    let setCleared: (RegisterLine, Cleared) -> Void
    let toggleVoid: (RegisterLine) -> Void
    let delete: (RegisterLine) -> Void
    /// The card on screen, for File > Import Statement; nil for other accounts.
    var card: Int64?
}

/// The account on screen, for the Account menu: what the sidebar's right-click menu does with it.
struct ShownAccount {
    let closed: Bool
    let edit: () -> Void
    let toggleClosed: () -> Void
}

/// The buttons of the Reconcile window in front, for the Account menu.
struct ReconcileActions {
    let allTicked: Bool
    let toggleAll: () -> Void
    /// Nil until the session is loaded.
    let details: (() -> Void)?
    let finishLater: () -> Void
    let cancel: () -> Void
}

/// The selected payee's or category's right-click actions, for the Manage menu.
struct ManageActions {
    var mergePayee: (() -> Void)?
    var categoryHidden = false
    var toggleHidden: (() -> Void)?
}

extension FocusedValues {
    @Entry var accountActions: AccountActions?
    @Entry var shownAccount: ShownAccount?
    @Entry var reconcileActions: ReconcileActions?
    @Entry var manageActions: ManageActions?
}

/// Not while a sheet or question is open on a window: it comes first.
@MainActor func unlessAsking(_ action: () -> Void) {
    if NSApp.windows.contains(where: { $0.attachedSheet != nil }) { NSSound.beep() } else { action() }
}

/// The Account menu (N18): the register's toolbar actions and its right-click menu, with keys.
struct AccountMenu: View {
    /// A field of the open row has the cursor.
    let typing: Bool
    @FocusedValue(\.accountActions) private var a
    @FocusedValue(\.shownAccount) private var shown
    @FocusedValue(\.reconcileActions) private var r

    var body: some View {
        let t = a?.entry
        Button("New Entry") { run { a?.newEntry() } }.keyboardShortcut("n").disabled(a == nil)
        Button("Transfer Money…") { run { a?.transfer?() } }.keyboardShortcut("t").disabled(a?.transfer == nil)
        Button("Reconcile…") { run { a?.reconcile() } }.keyboardShortcut("r").disabled(a == nil)
        Divider()
        Button("Edit Account…") { run { shown?.edit() } }.disabled(shown == nil)
        Button(shown?.closed == true ? "Reopen Account" : "Close Account") { run { shown?.toggleClosed() } }.disabled(shown == nil)
        Divider()
        // Reconciled entries are changed in Reconcile, or from the Clr menu, which asks first.
        Button(t?.cleared == .cleared ? "Mark Uncleared" : "Mark Cleared") {
            run { if let t { a?.setCleared(t, t.cleared == .cleared ? .none : .cleared) } }
        }
        .keyboardShortcut("k").disabled(t == nil || t?.cleared == .reconciled)
        Button(t?.isVoid == true ? "Unvoid" : "Void") { run { if let t { a?.toggleVoid(t) } } }
            .keyboardShortcut("v", modifiers: [.command, .shift]).disabled(t == nil)
        // Not while typing, where ⌘⌫ deletes to the start of the line.
        Button("Delete Entry") { run { if let t { a?.delete(t) } } }
            .keyboardShortcut(.delete).disabled(t == nil || typing)
        Divider()
        // The Reconcile window's buttons, which Tab doesn't reach there.
        Button(r?.allTicked == true ? "Unmark All" : "Mark All") { run { r?.toggleAll() } }.disabled(r == nil)
        Button("Statement Details…") { run { r?.details?() } }.disabled(r?.details == nil)
        Button("Finish Reconcile Later") { run { r?.finishLater() } }.disabled(r == nil)
        Button("Cancel Reconcile") { run { r?.cancel() } }.disabled(r == nil)
    }

    private func run(_ action: () -> Void) { unlessAsking(action) }
}

/// The edit row in its own hosting view, with its own focus scope.
struct EditHost: View {
    let reg: RegisterState
    let onSave: () -> Void
    let onCancel: () -> Void
    let onPayeeDone: () -> Field?
    let onSplit: () -> Void
    @FocusState private var focus: Field?

    var body: some View {
        EditRow(reg: reg, focus: $focus, onSave: onSave, onCancel: onCancel, onPayeeDone: onPayeeDone, onSplit: onSplit)
            .padding(.horizontal, 8)
            .onAppear { DispatchQueue.main.async { focus = .date } }
            .onChange(of: reg.focusEdit) { focus = .date }
    }
}
