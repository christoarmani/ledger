import SwiftUI

/// Wireframe 5: statement details, or Update Balance (a quick adjustment with no ticking).
struct ReconcileStartSheet: View {
    let model: AppModel
    let reg: RegisterState
    let accountName: String
    /// Called after the session is started, to open the ticking window.
    let onStarted: () -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var statementDate = Format.today()
    @State private var prior = ""
    @State private var ending = ""
    @State private var scAmount = ""
    @State private var scDate = ""
    @State private var scCategory = ""
    @State private var intAmount = ""
    @State private var intDate = ""
    @State private var intCategory = ""
    @State private var updatingBalance = false
    @State private var error: String?

    var body: some View {
        VStack(spacing: 0) {
            Text(updatingBalance ? "Update Balance: \(accountName)" : "Reconcile: \(accountName)").font(.headline)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding([.horizontal, .top], 20)
            Form {
                if updatingBalance {
                    TextField("Date", text: $statementDate)
                    TextField("Balance", text: $ending)
                } else {
                    TextField("Ending statement date", text: $statementDate)
                    TextField("Prior balance", text: $prior)
                    TextField("Ending balance", text: $ending)
                    Section("Optional") {
                        LabeledContent("Service charge") {
                            HStack {
                                TextField("Amount", text: $scAmount, prompt: Text("Amount")).labelsHidden()
                                TextField("Date", text: $scDate, prompt: Text("Date")).labelsHidden()
                                TextField("Category", text: $scCategory, prompt: Text("Category")).labelsHidden()
                            }
                        }
                        LabeledContent("Interest earned") {
                            HStack {
                                TextField("Amount", text: $intAmount, prompt: Text("Amount")).labelsHidden()
                                TextField("Date", text: $intDate, prompt: Text("Date")).labelsHidden()
                                TextField("Category", text: $intCategory, prompt: Text("Category")).labelsHidden()
                            }
                        }
                    }
                }
                if let error { Text(error).foregroundStyle(.red) }
            }
            .formStyle(.grouped)
            Divider()
            HStack {
                if !updatingBalance {
                    Button("Update Balance…") { updatingBalance = true; error = nil }
                }
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
                Button(updatingBalance ? "Update" : "Continue") { if updatingBalance { updateBalance() } else { start() } }
                    .keyboardShortcut(.defaultAction)
                    .buttonStyle(.borderedProminent)
            }
            .padding(20)
        }
        .frame(width: 640)
        .onAppear {
            // Prior balance comes from the last reconcile: the sum of reconciled entries.
            prior = Format.money(reg.rows.filter { $0.cleared == .reconciled }.reduce(0) { $0 + $1.amountCents })
        }
    }

    private func start() {
        guard let date = Format.iso(statementDate) else { error = "Enter the statement date as M/D/YYYY."; return }
        guard let end = parseMoney(text: ending) else { error = "Enter the ending balance."; return }
        let priorCents: Int64?
        if prior.isEmpty { priorCents = nil } else {
            guard let p = parseMoney(text: prior) else { error = "Enter the prior balance as a number."; return }
            priorCents = p
        }
        guard case .ok(let sc) = line(scAmount, scDate, scCategory, date), case .ok(let int) = line(intAmount, intDate, intCategory, date) else { return }
        guard let file = model.file else { return }
        do {
            try file.startReconcile(accountId: reg.accountId, statementDate: date, priorCents: priorCents, endingCents: end,
                                    serviceCharge: sc, interest: int)
            model.changed()
            dismiss()
            onStarted()
        } catch {
            self.error = AppModel.message(error)
        }
    }

    private enum LineResult { case ok(StatementLine?), bad }

    /// A service charge or interest line; empty amount means none. The date defaults to the statement date.
    private func line(_ amount: String, _ date: String, _ category: String, _ statementDate: String) -> LineResult {
        if amount.isEmpty { return .ok(nil) }
        guard let cents = parseMoney(text: amount), cents > 0 else { error = "Enter the amount as a number, like 2.50."; return .bad }
        guard let d = date.isEmpty ? statementDate : Format.iso(date) else { error = "Enter the date as M/D/YYYY."; return .bad }
        var cat: Int64?
        if !category.isEmpty {
            guard let c = reg.categoryIds[category.trimmingCharacters(in: .whitespaces).lowercased()] else {
                error = "There's no category named \(category)."; return .bad
            }
            cat = c
        }
        return .ok(StatementLine(amountCents: cents, date: d, categoryId: cat))
    }

    private func updateBalance() {
        guard let date = Format.iso(statementDate) else { error = "Enter the date as M/D/YYYY."; return }
        guard let target = parseMoney(text: ending) else { error = "Enter the balance."; return }
        model.run { _ = try $0.updateBalance(accountId: reg.accountId, date: date, targetCents: target) }
        dismiss()
    }
}

/// Wireframe 6: tick entries against the statement. Opened in its own window, keyed by account id.
struct ReconcileWindow: View {
    let model: AppModel
    let accountId: Int64
    @Environment(\.dismiss) private var closeWindow
    /// Closes this window; run after any dialog has gone, or the close only dismisses the dialog.
    private func dismiss() { DispatchQueue.main.async { closeWindow() } }
    @State private var items: [Txn] = []
    @State private var status: ReconcileStatus?
    @State private var session: ReconcileSession?
    @State private var offerAdjustment = false

    private var payments: [Txn] { items.filter { $0.amountCents < 0 } }
    private var deposits: [Txn] { items.filter { $0.amountCents >= 0 } }
    private var accountName: String { model.accounts.first { $0.id == accountId }?.name ?? "" }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text("Reconcile: \(accountName)").font(.headline)
                Spacer()
                if let s = session { Text("Statement ending \(Format.date(s.statementDate))").foregroundStyle(.secondary) }
                Button("Mark All", action: markAll)
            }
            .padding(20)
            HStack(alignment: .top, spacing: 12) {
                column("Payments and Checks", payments)
                column("Deposits", deposits)
            }
            .padding(.horizontal, 20)
            Divider().padding(.top, 12)
            HStack(spacing: 24) {
                if let s = status {
                    LabeledContent("Cleared Balance", value: Format.money(s.clearedBalanceCents)).fixedSize()
                    LabeledContent("Statement Ending Balance", value: Format.money(s.endingBalanceCents)).fixedSize()
                    LabeledContent("Difference") {
                        Text(Format.money(s.differenceCents)).foregroundStyle(s.differenceCents == 0 ? Color.primary : Color.red)
                    }
                }
                Spacer()
                Button("Cancel", role: .cancel) {
                    model.run { try $0.cancelReconcile(accountId: accountId) }
                    dismiss()
                }
                Button("Finish Later") { dismiss() }
                Button("Done") {
                    if status?.differenceCents == 0 { finish(adjust: false) } else { offerAdjustment = true }
                }
                .keyboardShortcut(.defaultAction)
                .buttonStyle(.borderedProminent)
            }
            .monospacedDigit()
            .padding(20)
        }
        .frame(minWidth: 860, minHeight: 480)
        .navigationTitle("Reconcile: \(accountName)")
        .task(id: model.revision) { reload() }
        .confirmationDialog("The difference isn't 0.00", isPresented: $offerAdjustment) {
            Button("Add Adjustment and Finish") { finish(adjust: true) }
            Button("Keep Reconciling", role: .cancel) {}
        } message: {
            Text("Ledger can add a Balance Adjustment entry of \(Format.money(status?.differenceCents ?? 0)) so the account matches the statement.")
        }
    }

    private func column(_ title: String, _ rows: [Txn]) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title).font(.headline)
            Table(rows) {
                TableColumn("") { t in
                    Toggle("Cleared", isOn: Binding(get: { t.cleared != .none }, set: { _ in toggle(t.id) }))
                        .labelsHidden()
                }
                .width(24)
                TableColumn("Date") { t in Text(Format.date(t.date)) }.width(76)
                TableColumn("Chk #") { t in Text(t.chkNo) }.width(44)
                TableColumn("Payee") { t in Text(t.payee) }.width(min: 60)
                TableColumn("Amount") { t in Text(Format.money(abs(t.amountCents))).frame(maxWidth: .infinity, alignment: .trailing) }
                    .width(80)
            }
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

    private func toggle(_ id: Int64) { model.run { try $0.toggleCleared(txnId: id) } }
    private func markAll() { model.run { try $0.markAll(accountId: accountId) } }

    private func finish(adjust: Bool) {
        model.run { try $0.finishReconcile(accountId: accountId, createAdjustment: adjust) }
        dismiss()
    }
}

extension Txn: Identifiable {}
