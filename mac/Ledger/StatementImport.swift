import SwiftUI
import UniformTypeIdentifiers

/// A card statement to import into a card account (plans/statement-import.md): opens the Import Statement window.
struct StatementFile: Codable, Hashable {
    let accountId: Int64
    let path: String
}

/// File > Import Statement…: the card on screen, a CSV chosen in the Open panel.
struct ImportStatementButton: View {
    @FocusedValue(\.accountActions) private var a
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        Button("Import Statement…") { if let card = a?.card { chooseStatement(card, openWindow) } }
            .disabled(a?.card == nil)
    }
}

/// The Open panel for a card's statement, then its Import Statement window. Shared by the File menu, the register's
/// toolbar and the sidebar's right-click menu.
@MainActor func chooseStatement(_ card: Int64, _ openWindow: OpenWindowAction) {
    let panel = NSOpenPanel()
    panel.title = "Choose the Card Statement (CSV)"
    panel.allowedContentTypes = [.commaSeparatedText]
    if panel.runModal() == .OK, let path = panel.url?.path { openWindow(value: StatementFile(accountId: card, path: path)) }
}

/// The lines of a card statement, each with its payee and category, then Add. Laid out like the Reconcile window
/// (its title row, table inset and footer), in its own window so the register stays in view.
struct StatementImportWindow: View {
    let model: AppModel
    let request: StatementFile
    @Environment(\.dismiss) private var closeWindow
    /// Turns the close button back on first: while it is off, closing from code is refused too.
    private func dismiss() { changed = false; DispatchQueue.main.async { closeWindow() } }

    struct Row: Identifiable {
        let id: Int
        let line: ImportLine
        var payee: String
        var category: String
        /// The category came from the payee, so picking another payee replaces it.
        var auto: Bool
        /// Ticked: Add enters it. Off at first for a line already typed in the register (Chris, 2026-12-22).
        var included: Bool
    }

    @State private var rows: [Row] = []
    @State private var skipped: (payments: UInt32, duplicates: UInt32) = (0, 0)
    @State private var loaded = false
    /// The file couldn't be read.
    @State private var problem: String?
    @State private var error: String?
    @State private var payeeNames: [String] = []
    @State private var names = BoxNames()
    @State private var categoryIds: [String: Int64] = [:]
    @State private var categoryNames: [Int64: String] = [:]
    /// A payee or category was changed, so Cancel asks before throwing that away (C3, Chris 2026-12-08).
    @State private var changed = false
    @State private var confirmCancel = false
    /// Most lines are refunds, so it may be another bank's file with every amount backwards (Chris, 2026-12-23).
    @State private var asksRefunds = false

    private var accountName: String { model.accounts.first { $0.id == request.accountId }?.name ?? "" }
    private var included: [Row] { rows.filter(\.included) }
    /// Why Add is dimmed when nothing was left to tick (Chris, 2026-12-23).
    private var allInRegister: Bool { !rows.isEmpty && rows.allSatisfy { $0.line.inRegister && !$0.included } }
    private var ready: Bool { !included.isEmpty && included.allSatisfy { !$0.payee.trimmed.isEmpty && category($0) != nil } }
    /// The line's category; nil when there is none by that name. A line can't be a transfer.
    private func category(_ r: Row) -> Int64? { categoryIds[r.category.trimmed.lowercased()] }

    var body: some View {
        VStack(spacing: 0) {
            SheetTitle(title: "Import Statement: \(accountName)") {
                Text(URL(fileURLWithPath: request.path).lastPathComponent).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
            }
            .padding(.bottom, underHeader)
            Group {
                if let problem {
                    ContentUnavailableView("Can’t Read This File", systemImage: "doc.questionmark", description: Text(problem))
                } else if loaded && rows.isEmpty {
                    ContentUnavailableView("Nothing New to Add", systemImage: "checkmark.circle",
                                           description: Text("Every line on this statement is a card payment or was imported before."))
                } else {
                    // Edge to edge, so the scroller sits at the window's edge like Manage > Payees (Chris, 2026-12-06).
                    // Its text starts at the table's own 16 pt inset; contentMargins doesn't move a Mac Table's columns.
                    table
                }
            }
            .frame(maxHeight: .infinity)
            Divider().padding(.top, 12)
            SheetFooter(main: included.isEmpty ? "Add" : "Add \(included.count) \(included.count == 1 ? "Entry" : "Entries")", disabled: !ready,
                        cancel: { if changed { confirmCancel = true } else { dismiss() } }, escCancels: false, action: add) {
                HStack {
                    if allInRegister { Text("Every line is already in your register, so there’s nothing to add.") }
                    Text(skippedText)
                }
                .foregroundStyle(.secondary)
            }
        }
        .textControlSize()
        .frame(minWidth: 920, minHeight: 480)
        .navigationTitle("Import Statement: \(accountName)")
        .onAppear(perform: load)
        .onChange(of: model.file.map(ObjectIdentifier.init)) { dismiss() }
        // A payee or category made elsewhere meanwhile (Manage) is accepted; the rows stay as they are.
        .onChange(of: model.revision) {
            guard let file = model.file else { return }
            do { try readNames(file) } catch { self.error = AppModel.message(error) }
        }
        .alert(error ?? "", isPresented: Binding(isSet: $error)) {}
        .alert("Most lines here are refunds. Import anyway?", isPresented: $asksRefunds) {
            Button("Import") {}
            Button("Cancel", role: .cancel) { dismiss() }
        }
        // Once something was changed, the close button is off: Cancel asks first, as in the Quicken import window.
        .windowDismissBehavior(changed ? .disabled : .automatic)
        .confirmationDialog("Discard this import?", isPresented: $confirmCancel) {
            Button("Discard Import", role: .destructive) { dismiss() }
            Button("Keep Importing", role: .cancel) {}
        } message: {
            Text("The payees and categories you filled in are lost. Nothing has been added to \(accountName).")
        }
    }

    private var table: some View {
        Table(rows) {
            // As Reconcile's Cleared column.
            TableColumn("") { r in Toggle("Add \(r.line.bankName)", isOn: includedBinding(r.id)).labelsHidden() }.width(14)
            TableColumn("Status") { r in status(r) }.width(Col.statementStatus)
            TableColumn("Date") { r in Text(Format.date(r.line.date)) }.width(Col.date).alignment(.trailing)
            TableColumn("Bank Name") { r in Text(r.line.bankName).help(r.line.bankName) }.width(min: 120, ideal: 205)
            TableColumn("Payee") { r in
                SuggestField(title: "Payee", text: payeeBinding(r.id), names: payeeNames, prompt: Text("Payee")).labelsHidden()
                    .disabled(!r.included)
            }
            .width(min: 120, ideal: 160)
            TableColumn("Category") { r in
                SuggestField(title: "Category", text: categoryBinding(r.id), names: names.all, pick: names.pick, parts: true, prompt: Text("Category"))
                    .labelsHidden()
                    .disabled(!r.included)
            }
            .width(min: 140, ideal: Col.category)
            // As the statement shows it: a charge positive, a refund with a minus.
            TableColumn("Amount") { r in MoneyCell(-r.line.amountCents) }.width(Col.amount)
        }
        .monospacedDigit()
    }

    /// What a line still needs, or how its payee was found. Words, not colour alone.
    @ViewBuilder private func status(_ r: Row) -> some View {
        if !r.included {
            if r.line.inRegister { Text("Already in register").foregroundStyle(.secondary) }
        } else if r.payee.trimmed.isEmpty {
            Text("Needs payee").foregroundStyle(.orange)
        } else if category(r) == nil {
            Text("Needs category").foregroundStyle(.orange)
                .help(r.category.trimmed.isEmpty ? "" : "There’s no category named \(r.category.trimmed).")
        } else if !payeeNames.contains(where: { $0.caseInsensitiveCompare(r.payee.trimmed) == .orderedSame }) {
            Text("New payee").foregroundStyle(.secondary)
        } else if r.line.matched == .suggested && r.payee == r.line.payee {
            Text("Suggested").foregroundStyle(.secondary)
        }
    }

    private var skippedText: String {
        var parts: [String] = []
        if skipped.payments > 0 { parts.append("\(skipped.payments) \(skipped.payments == 1 ? "payment" : "payments") skipped") }
        if skipped.duplicates > 0 { parts.append("\(skipped.duplicates) already imported") }
        return parts.joined(separator: ", ")
    }

    private func includedBinding(_ id: Int) -> Binding<Bool> {
        Binding(get: { rows.first { $0.id == id }?.included ?? false }, set: { new in
            if let i = rows.firstIndex(where: { $0.id == id }) { rows[i].included = new }
        })
    }

    private func payeeBinding(_ id: Int) -> Binding<String> {
        Binding(get: { rows.first { $0.id == id }?.payee ?? "" }, set: { new in
            guard let i = rows.firstIndex(where: { $0.id == id }), rows[i].payee != new else { return }
            rows[i].payee = new
            changed = true
            // The payee's one category, or blank for Chris to pick; a category he typed himself stays.
            if rows[i].auto || rows[i].category.trimmed.isEmpty {
                do {
                    let cat = try model.file?.payeeCategory(payee: new.trimmed)
                    rows[i].category = cat.flatMap { categoryNames[$0] } ?? ""
                } catch {
                    self.error = AppModel.message(error)
                }
                rows[i].auto = true
            }
        })
    }

    private func categoryBinding(_ id: Int) -> Binding<String> {
        Binding(get: { rows.first { $0.id == id }?.category ?? "" }, set: { new in
            guard let i = rows.firstIndex(where: { $0.id == id }), rows[i].category != new else { return }
            rows[i].category = new
            rows[i].auto = false
            changed = true
        })
    }

    private func load() {
        guard let file = model.file, !loaded else { return }
        do {
            try readNames(file)
            let p = try file.previewStatementAsking(accountId: request.accountId, path: request.path)
            skipped = (p.paymentsSkipped, p.duplicatesSkipped)
            let all = p.lines.enumerated().map { i, l in
                Row(id: i, line: l, payee: l.payee, category: l.categoryId.flatMap { categoryNames[$0] } ?? "", auto: true, included: !l.inRegister)
            }
            // Lines needing an answer on top, in the statement's order; Known lines with a category and lines left out below (plan, Flow).
            let answered = { (r: Row) in !r.included || r.line.matched == .known && !r.category.isEmpty }
            rows = all.filter { !answered($0) } + all.filter(answered)
            asksRefunds = p.mostlyRefunds && !rows.isEmpty
        } catch {
            problem = AppModel.message(error)
        }
        loaded = true
    }

    private func readNames(_ file: LedgerFile) throws {
        payeeNames = try file.payees(search: "").map(\.name)
        names = try BoxNames(file, transfers: false)
        let maps = try RegisterState.categoryMaps(file)
        (categoryNames, categoryIds) = (maps.0, maps.2)
    }

    private func add() {
        var lines: [ImportLine] = []
        for r in included {
            guard let cat = category(r) else { error = "There’s no category named \(r.category.trimmed)."; return }
            var l = r.line
            l.payee = r.payee.trimmed
            l.categoryId = cat
            lines.append(l)
        }
        let leftOut = rows.filter { !$0.included && $0.line.inRegister }.map(\.line)
        error = model.tried { _ = try $0.addStatementExcept(accountId: request.accountId, lines: lines, leftOut: leftOut) }
        if error == nil { dismiss() }
    }
}
