import SwiftUI

/// Wireframe 5: statement details, or Update Balance (a quick adjustment with no ticking).
/// With a `session`, it corrects the details of that open reconcile instead; ticks are kept.
struct ReconcileStartSheet: View {
    let model: AppModel
    let accountId: Int64
    let accountName: String
    let priorCents: Int64
    var session: ReconcileSession?
    /// Called after the session is started, to open the ticking window.
    var onStarted: () -> Void = {}
    @Environment(\.dismiss) private var dismiss
    @State private var statementDate = ""
    @State private var suggested = ""
    @State private var names = BoxNames()
    @State private var maps: ([Int64: String], [Int64: String], [String: Int64], [String: Int64]) = ([:], [:], [:], [:])
    @State private var prior = ""
    @State private var ending = ""
    @State private var scAmount = ""
    @State private var scDate = ""
    @State private var scCategory = ""
    @State private var intAmount = ""
    @State private var intDate = ""
    @State private var intCategory = ""
    @State private var updatingBalance = false
    /// Statement prior balance minus Ledger's reconciled total, while asking about an adjustment.
    @State private var openingOff: Int64?
    @State private var error: String?
    /// A card's balances are what is owed, typed and shown without a minus (Chris, 2026-12-05).
    private var sign: Int64 { model.accounts.first { $0.id == accountId }?.kind.shownSign ?? 1 }

    var body: some View {
        FormSheet(title: "\(updatingBalance ? "Update Balance" : session == nil ? "Reconcile" : "Statement Details"): \(accountName)",
                  width: 640, error: error, main: updatingBalance ? "Update" : session == nil ? "Continue" : "Save",
                  action: { if updatingBalance { updateBalance() } else { start() } }) {
            if updatingBalance {
                FormDateField(title: "Date", text: $statementDate)
                TextField("Balance", text: $ending).moneyField($ending)
            } else {
                FormDateField(title: "Ending statement date", text: $statementDate)
                TextField("Prior balance", text: $prior).moneyField($prior)
                TextField("Ending balance", text: $ending, prompt: Text("Amount")).moneyField($ending)
                Section("Optional") {
                    // A credit card's interest is a charge; the core subtracts it there (N2).
                    lineFields(model.accounts.isCard(accountId) ? "Interest charged" : "Interest earned",
                               $intAmount, $intDate, $intCategory)
                    lineFields("Service charge", $scAmount, $scDate, $scCategory)
                }
            }
        } leading: {
            if !updatingBalance, session == nil {
                Button("Update Balance…") {
                    updatingBalance = true; error = nil
                    if statementDate == suggested { statementDate = Format.today() }  // not a statement date
                }
            }
        }
        .onAppear(perform: load)
        .confirmationDialog("The prior balance doesn’t match", isPresented: Binding(isSet: $openingOff)) {
            Button("Add Adjustment") { start(adjustOpening: true) }
            Button("Continue Without") { start(adjustOpening: false) }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("Ledger’s reconciled entries are \(Format.money(openingOff ?? 0)) off the statement’s prior balance, so an earlier entry may have changed. Ledger can add an Opening Balance Adjustment entry for it, already reconciled.")
        }
    }

    private func lineFields(_ label: String, _ amount: Binding<String>, _ date: Binding<String>, _ category: Binding<String>) -> some View {
        LabeledContent(label) {
            VStack(alignment: .trailing) {
                // First, so Tab from Ending balance lands on it; on the label's line, so amounts
                // line up on the right like the balances above (Chris, 2026-12-05).
                TextField("Amount", text: amount, prompt: Text("Amount")).labelsHidden().moneyField(amount)
                HStack {
                    SuggestField(title: "Category", text: category, names: names.all, pick: names.pick, parts: true, prompt: Text("Category")).labelsHidden()
                    // An empty date means the statement date, so that is what it shows.
                    // Only as wide as a date, so the category sits next to it (Chris, 2026-12-05).
                    TextField("Date", text: date, prompt: Text(statementDate.isEmpty ? "Date" : statementDate)).labelsHidden().fixedSize()
                    CalendarButton(text: date)
                }
            }
        }
    }

    private func load() {
        guard let file = model.file else { return }
        // Prior balance comes from the last reconcile: the sum of reconciled entries.
        prior = Format.money(priorCents * sign)
        do {
            maps = try RegisterState.categoryMaps(file)
            names = try BoxNames(file, transfers: false)
            // The categories from last time. With no amount they are ignored.
            let last = try file.statementCategories(accountId: accountId)
            if let s = session {
                statementDate = Format.date(s.statementDate)
                ending = Format.money(s.endingBalanceCents * sign)
            } else {
                suggested = Format.date(try file.suggestedStatementDate(accountId: accountId, today: Format.todayIso()))
                statementDate = suggested
            }
            (intAmount, intDate, intCategory) = fields(session?.interest, last.interest)
            (scAmount, scDate, scCategory) = fields(session?.serviceCharge, last.serviceCharge)
        } catch {
            self.error = AppModel.message(error)
        }
    }

    /// A line on the statement date keeps its date empty, so it follows a corrected statement date.
    private func fields(_ line: StatementLine?, _ lastCategory: Int64?) -> (String, String, String) {
        guard let l = line else { return ("", "", lastCategory.flatMap { maps.0[$0] } ?? "") }
        return (Format.money(l.amountCents), l.date == session?.statementDate ? "" : Format.date(l.date), l.categoryId.flatMap { maps.0[$0] } ?? "")
    }

    /// `adjustOpening` is nil until the prior balance has been checked against Ledger's reconciled total.
    private func start(adjustOpening: Bool? = nil) {
        guard let date = Format.iso(statementDate) else { error = "Enter the statement date as \(DateStyle.current.hint)."; return }
        guard let end = parseMoney(text: ending) else { error = "Enter the ending balance."; return }
        let priorCents: Int64?
        if prior.isEmpty { priorCents = nil } else {
            guard let p = parseMoney(text: prior) else { error = "Enter the prior balance as a number."; return }
            priorCents = p * sign
        }
        guard case .ok(let sc) = line(scAmount, scDate, scCategory, date), case .ok(let int) = line(intAmount, intDate, intCategory, date) else { return }
        guard let file = model.file else { return }
        do {
            if let p = priorCents {
                if adjustOpening == nil, case let off = try file.openingDifference(accountId: accountId, priorCents: p), off != 0 {
                    openingOff = off
                    return
                }
                if adjustOpening == true { _ = try file.addOpeningAdjustment(accountId: accountId, priorCents: p, date: date) }
            }
            if session == nil {
                try file.startReconcile(accountId: accountId, statementDate: date, priorCents: priorCents, endingCents: end * sign,
                                        serviceCharge: sc, interest: int)
            } else {
                try file.updateReconcile(accountId: accountId, statementDate: date, priorCents: priorCents, endingCents: end * sign,
                                         serviceCharge: sc, interest: int)
            }
            model.changed()
            dismiss()
            onStarted()
        } catch {
            model.changed()  // an adjustment saved before the failure still shows in the register and sidebar
            self.error = AppModel.message(error)
        }
    }

    private enum LineResult { case ok(StatementLine?), bad }

    /// A service charge or interest line; an empty or 0.00 amount means none (Chris, 2026-12-04). The date defaults to the statement date.
    private func line(_ amount: String, _ date: String, _ category: String, _ statementDate: String) -> LineResult {
        if amount.isEmpty || parseMoney(text: amount) == 0 { return .ok(nil) }
        guard let cents = parseMoney(text: amount), cents > 0 else { error = "Enter the amount as a number, like 2.50."; return .bad }
        guard let d = date.isEmpty ? statementDate : Format.iso(date) else { error = "Enter the date as \(DateStyle.current.hint)."; return .bad }
        var cat: Int64?
        if !category.isEmpty {
            guard let c = maps.2[category.trimmingCharacters(in: .whitespaces).lowercased()] else {
                error = "There’s no category named \(category)."; return .bad
            }
            cat = c
        }
        return .ok(StatementLine(amountCents: cents, date: d, categoryId: cat))
    }

    private func updateBalance() {
        guard let date = Format.iso(statementDate) else { error = "Enter the date as \(DateStyle.current.hint)."; return }
        guard let target = parseMoney(text: ending) else { error = "Enter the balance."; return }
        error = model.tried { _ = try $0.updateBalance(accountId: accountId, date: date, targetCents: target * sign) }
        if error == nil { dismiss() }
    }
}

/// Wireframe 6: tick entries against the statement. Opened in its own window, keyed by account id.
struct ReconcileWindow: View {
    let model: AppModel
    let accountId: Int64
    @Environment(\.dismiss) private var closeWindow
    @Environment(\.openWindow) private var openWindow
    /// Closes this window; run after any dialog has gone, or the close only dismisses the dialog.
    private func dismiss() { DispatchQueue.main.async { closeWindow() } }
    @State private var items: [Txn] = []
    @State private var status: ReconcileStatus?
    @State private var session: ReconcileSession?
    @State private var offerAdjustment = false
    /// The open session, while its details are being corrected.
    @State private var details: ReconcileSession?
    /// The entry the delete question is about (N14).
    @State private var deletingEntry: Txn?
    @State private var error: String?
    /// Each table's selection; the right-click menu needs one.
    @State private var selectedPayments = Set<Int64>()
    @State private var selectedDeposits = Set<Int64>()
    /// Which list has the keyboard; Tab goes from one to the other (Chris, 2026-12-05).
    @FocusState private var focusedList: Side?
    private enum Side { case payments, deposits }

    private var payments: [Txn] { items.filter { $0.amountCents < 0 } }
    private var deposits: [Txn] { items.filter { $0.amountCents >= 0 } }
    private var accountName: String { model.accounts.first { $0.id == accountId }?.name ?? "" }
    private var showsChk: Bool { model.accounts.first { $0.id == accountId }?.kind.hasChecks ?? true }
    private var isCredit: Bool { model.accounts.isCard(accountId) }
    /// A card's balances are what is owed, shown without a minus, as in Statement Details.
    private var sign: Int64 { model.accounts.first { $0.id == accountId }?.kind.shownSign ?? 1 }

    var body: some View {
        VStack(spacing: 0) {
            // The shared sheet title and footer (N12).
            SheetTitle(title: "Reconcile: \(accountName)") {
                HStack {
                    if let s = session { Text("Statement ending \(Format.date(s.statementDate))").foregroundStyle(.secondary) }
                    Button("Statement Details…") { details = session }.disabled(session == nil)
                    // Turns into Unmark All once every entry is ticked, to start over, as on Windows (Dad, 2026-12-15).
                    Button(allTicked ? "Unmark All" : "Mark All", action: toggleAll)
                }
                .fixedSize()
            }
            .padding(.bottom, underHeader)
            // More room between the lists, with a line down the middle, as on Windows (Dad, 2026-12-15).
            HStack(alignment: .top, spacing: 24) {
                column(isCredit ? "Charges" : "Payments and Checks", payments, $selectedPayments, .payments)
                Divider()
                column(isCredit ? "Payments" : "Deposits", deposits, $selectedDeposits, .deposits)
            }
            .padding(.horizontal, 20)
            Divider().padding(.top, 12)
            // 24 between the totals and the buttons, as between the totals, so 1,000,000.00 fits at the minimum width.
            SheetFooter(main: "Done", cancel: cancelReconcile, escCancels: false, other: ("Finish Later", { dismiss() }), gap: 24, action: {
                if status?.differenceCents == 0 { finish(adjust: false) } else { offerAdjustment = true }
            }) {
                HStack(spacing: 24) {
                if let s = status {
                    LabeledContent("Cleared Balance", value: Format.money(s.clearedBalanceCents * sign)).fixedSize()
                    LabeledContent("Statement Ending Balance", value: Format.money(s.endingBalanceCents * sign)).fixedSize()
                    LabeledContent("Difference") {
                        Text(Format.money(s.differenceCents * sign)).foregroundStyle(s.differenceCents == 0 ? Color.primary : Color.red)
                    }
                    .fixedSize()  // like the two beside it, or a long difference wraps
                }
                }
            }
            .monospacedDigit()
        }
        .textControlSize()  // View > Text Size, like every other window (N11)
        .frame(minWidth: 920, minHeight: 480)
        .navigationTitle("Reconcile: \(accountName)")
        .task(id: model.revision) { reload() }
        .focusedSceneValue(\.reconcileActions, ReconcileActions(
            allTicked: allTicked, toggleAll: toggleAll, details: session.map { s in { details = s } }, finishLater: dismiss, cancel: cancelReconcile))
        // Closed or another file opened: this window's account and ticks belong to the old file.
        .onChange(of: model.file.map(ObjectIdentifier.init)) { dismiss() }
        .sheet(item: $details) { s in
            ReconcileStartSheet(model: model, accountId: accountId, accountName: accountName, priorCents: s.priorBalanceCents, session: s)
                .textControlSize()
        }
        .alert(error ?? "", isPresented: Binding(isSet: $error)) {}
        .deleteDialog(deletingEntry?.payee ?? "", isPresented: Binding(isSet: $deletingEntry), presenting: deletingEntry,
                      message: "Edit > Undo brings it back.") { t in
            model.run { try $0.deleteTransaction(id: t.id, allowReconciled: false) }
        }
        .confirmationDialog("The difference isn’t 0.00", isPresented: $offerAdjustment) {
            Button("Add Adjustment and Finish") { finish(adjust: true) }
            Button("Keep Reconciling", role: .cancel) {}
        } message: {
            Text("Ledger can add a Balance Adjustment entry of \(Format.money((status?.differenceCents ?? 0) * sign)) so the account matches the statement.")
        }
    }

    private func column(_ title: String, _ rows: [Txn], _ selection: Binding<Set<Int64>>, _ side: Side) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title).font(.headline)
            Table(rows, selection: selection) {
                TableColumn("") { t in
                    Toggle("Cleared", isOn: Binding(get: { t.cleared != .none }, set: { _ in toggle(t.id) }))
                        .labelsHidden()
                }
                .width(14)  // the checkbox's own width, so Payee gets the rest (Chris, 2026-12-04)
                TableColumn("Date") { t in Text(Format.date(t.date)) }.width(Col.reconcileDate).alignment(.trailing)
                if showsChk { TableColumn("Chk #") { t in Text(t.chkNo) }.width(Col.reconcileChk) }
                TableColumn("Payee") { t in Text(t.payee) }.width(min: 60)
                TableColumn("Amount") { t in MoneyCell(abs(t.amountCents)) }
                    .width(Col.reconcileAmount)
            }
            .contextMenu(forSelectionType: Txn.ID.self) { ids in
                if let id = ids.first {
                    Button("Show in Register") { show(id) }
                    // The statement's interest and service charge are changed in Statement Details, not here.
                    if id != session?.interestTxnId, id != session?.serviceChargeTxnId {
                        Button("Edit…") { show(id, edit: true) }
                        Button("Delete") { deletingEntry = items.first { $0.id == id } }
                    }
                }
            }
            .monospacedDigit()
            // Space ticks or unticks the selected entries, as clicking their boxes does (N18).
            .onKeyPress(.space) {
                guard !selection.wrappedValue.isEmpty else { return .ignored }
                let ids = selection.wrappedValue
                // One refresh for them all. An entry deleted in the register is skipped without a word (Chris, 2026-12-24);
                // one that can't be ticked for another reason is said after the rest.
                model.run { file in
                    var failed: Error?
                    for id in ids {
                        do { try file.toggleCleared(txnId: id) } catch LedgerError.EntryDeleted {} catch { failed = failed ?? error }
                    }
                    if let failed { throw failed }
                }
                return .handled
            }
            .focused($focusedList, equals: side)
            // Tab and Shift-Tab go to the other list, its first entry selected if none is, so Space can tick it (Chris, 2026-12-05).
            .onKeyPress(keys: [.tab, backTab]) { _ in
                let other: Side = side == .payments ? .deposits : .payments
                let (otherRows, otherSelection) = other == .payments ? (payments, $selectedPayments) : (deposits, $selectedDeposits)
                if otherSelection.wrappedValue.isEmpty, let first = otherRows.first { otherSelection.wrappedValue = [first.id] }
                focusedList = other
                return .handled
            }
            // What's ticked, to check against the statement's count and total (Chris, 2026-12-05).
            let ticked = rows.filter { $0.cleared != .none }
            // The total lines up under Amount (measured: its figures end 16 pt inside the table with no scroller).
            HStack {
                Text("\(ticked.count) of \(rows.count) cleared")
                Spacer()
                Text(Format.money(abs(ticked.reduce(0) { $0 + $1.amountCents })))
            }
            .padding(.trailing, 16)
            .monospacedDigit()
        }
    }

    private func reload() {
        guard let file = model.file else { return }
        do {
            session = try file.reconcileSession(accountId: accountId)
            guard session != nil else { dismiss(); return }
            items = try file.reconcileItems(accountId: accountId)
            status = try file.reconcileStatus(accountId: accountId)
        } catch {
            model.alert = AppModel.message(error)
        }
    }

    /// Brings the main window forward with the register scrolled to the entry, open to edit if asked.
    private func show(_ id: Int64, edit: Bool = false) {
        openWindow(id: "main")
        model.leaving { model.jump = .init(accountId: accountId, txnId: id, edit: edit) }
    }

    private func toggle(_ id: Int64) { model.run { try $0.toggleCleared(txnId: id) } }
    private func toggleAll() { if allTicked { unmarkAll() } else { markAll() } }
    private func markAll() { model.run { try $0.markAll(accountId: accountId) } }
    private func unmarkAll() { model.run { try $0.unmarkAll(accountId: accountId) } }
    private var allTicked: Bool { !items.isEmpty && items.allSatisfy { $0.cleared != .none } }

    private func cancelReconcile() {
        error = model.tried { try $0.cancelReconcile(accountId: accountId) }
        if error == nil { dismiss() }
    }

    private func finish(adjust: Bool) {
        let owed = isCredit ? -(session?.endingBalanceCents ?? 0) : 0
        // A card: ask which account paid the statement, and when (Chris, 2026-12-05). The reconcile finishes only when the
        // payment is recorded; Cancel leaves it as Finish Later does, the entries cleared (Chris, 2026-12-06).
        if owed > 0 {
            dismiss()
            openWindow(id: "main")
            model.payingCard = CardPayment(id: accountId, cents: owed, adjust: adjust)
            return
        }
        error = model.tried { try $0.finishReconcile(accountId: accountId, createAdjustment: adjust) }
        guard error == nil else { return }
        dismiss()
    }
}

extension Txn: Identifiable {}
extension ReconcileSession: Identifiable { public var id: Int64 { accountId } }
