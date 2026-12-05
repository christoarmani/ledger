import SwiftUI

/// Wireframe 15: a pane in Settings.
struct BackupSettings: View {
    let model: AppModel
    @State private var restoreAsk: String?
    @State private var status: BackupStatus?
    @State private var folder: String?
    /// The folder before the daily backup was turned off, so turning it on again needs no new choice.
    @State private var lastFolder: String?
    @AppStorage(DateStyle.key) private var dateStyle = 0

    var body: some View {
        Form {
            if model.file == nil {
                Text("Open a file to set up its backups.").foregroundStyle(.secondary)
            } else {
                Section {
                    LabeledContent("Last backup", value: status?.lastSuccess.map { d in
                        Format.date(d) + (status?.lastSuccessTime.flatMap(Format.time).map { " at \($0)" } ?? "")
                    } ?? "Never")
                    // A turned-off backup says so; the core has no warning for it.
                    if folder == nil {
                        // Same words as the sidebar warning that links here.
                        Label("Backup not set up", systemImage: "exclamationmark.triangle").labelStyle(.titleAndIcon).foregroundStyle(.orange)
                    } else if let e = status?.lastError {
                        Label(e, systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
                    } else if status?.warning == true {
                        Label("No backup for more than 3 days", systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
                    }
                }
                Section("Daily Automatic Backup") {
                    Toggle(isOn: Binding(get: { folder != nil }, set: { on in
                        if !on { lastFolder = folder; setFolder(nil) } else if let lastFolder { setFolder(lastFolder) } else { chooseFolder() }
                    })) {
                        Text("Back up every day")
                        Text("The last 30 backups are kept")
                    }
                    LabeledContent {
                        Button("Choose…", action: chooseFolder)
                    } label: {
                        Text("Backup folder")
                        Text(folder ?? "None").textSelection(.enabled)
                    }
                }
                Section("Back Up and Restore") {
                    LabeledContent {
                        Button("Back Up Now…") { model.backUpNow(); reload() }
                    } label: {
                        Text("Back up now")
                        Text("Save a copy of this file wherever you like")
                    }
                    LabeledContent {
                        Button("Restore…") { restoreAsk = model.chooseBackupToRestore() }
                    } label: {
                        Text("Restore from a backup")
                        Text("Your current file is copied first, so you can go back to it")
                    }
                }
            }
        }
        .formStyle(.grouped)
        .id(dateStyle)
        .task(id: model.revision) { reload() }
        .restoreConfirmation(model: model, path: $restoreAsk)
    }

    private func reload() {
        guard let file = model.file, let today = Format.iso(Format.today()) else { return }
        status = try? file.backupStatus(today: today)
        folder = try? file.setting(key: "backup.folder")
    }

    private func chooseFolder() {
        let panel = NSOpenPanel()
        panel.title = "Choose Backup Folder"
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.canCreateDirectories = true
        guard panel.runModal() == .OK, let url = panel.url else { return }
        setFolder(url.path)
    }

    /// nil turns the daily backup off. A new folder gets today's backup at once, even if another folder had it already, so a problem shows now.
    private func setFolder(_ path: String?) {
        model.run {
            try $0.setSetting(key: "backup.folder", value: path)
            try $0.setSetting(key: "backup.last_auto_date", value: nil)
        }
        model.backupIfDue()
        reload()
    }
}

extension View {
    /// Asks before Restore: the current file is copied aside first, so the restore can be undone.
    func restoreConfirmation(model: AppModel, path: Binding<String?>) -> some View {
        confirmationDialog("Restore from “\(path.wrappedValue.map { URL(fileURLWithPath: $0).lastPathComponent } ?? "")”?",
                           isPresented: Binding(get: { path.wrappedValue != nil }, set: { if !$0 { path.wrappedValue = nil } })) {
            Button("Restore", role: .destructive) { if let p = path.wrappedValue { model.restore(from: p) } }
        } message: {
            Text("Your current file is copied beside it first (“\(model.fileName) before-restore …”), so you can go back to it.")
        }
    }
}

extension View {
    /// Opens the balance check in its own window when an import finishes.
    func opensImportWindow(model: AppModel) -> some View {
        modifier(OpensImportWindow(model: model))
    }
}

private struct OpensImportWindow: ViewModifier {
    let model: AppModel
    @Environment(\.openWindow) private var openWindow
    func body(content: Content) -> some View {
        content.onChange(of: model.pendingImport != nil) { _, pending in
            // Back to the main window after Done or Cancel, so it is active without a click.
            openWindow(id: pending ? "import" : "main")
        }
    }
}

/// The Import from Quicken window: closes itself on Done or Cancel. Closing it first counts as Cancel.
struct ImportWindow: View {
    let model: AppModel
    @Environment(\.dismissWindow) private var dismissWindow
    var body: some View {
        Group {
            if let p = model.pendingImport {
                ImportCheckView(model: model, report: p.report).textControlSize()
                    .frame(minWidth: 520, idealWidth: 560, maxWidth: 560, minHeight: 420)
            }
        }
        .onChange(of: model.pendingImport == nil, initial: true) { _, done in
            if done { dismissWindow(id: "import") }
        }
        .onDisappear { model.cancelImport() }  // no-op after Done or Cancel
    }
}

/// Wireframe 14: the last step of Import. Continue only when every account matches Quicken to the cent.
struct ImportCheckView: View {
    let model: AppModel
    let report: ImportReport
    @State private var typed: [String: String] = [:]
    @State private var confirmCancel = false
    /// Step 2: which accounts are closed. Back keeps the balances and ticks.
    @State private var closedStep = false
    @State private var closed: Set<Int64> = []
    @FocusState private var field: String?

    private var accounts: [AccountReport] { report.accounts.filter { !$0.placeholder } }
    private func off(_ a: AccountReport) -> Int64? {
        guard let s = typed[a.name], !s.isEmpty, let c = parseMoney(text: s) else { return nil }
        return a.endingBalanceCents - c
    }
    private var matched: Int { accounts.filter { off($0) == 0 }.count }
    /// "0" becomes "0.00", as Quicken shows it.
    private func tidy(_ name: String) {
        if let s = typed[name] { typed[name] = Format.tidyMoney(s) }
    }

    var body: some View {
        VStack(spacing: 0) {
            if closedStep { closedPage } else { balancesPage }
        }
        // The first balance is ready to type into, every time: the window is reused, so .defaultFocus works only once.
        .onAppear { field = accounts.first?.name }
        // Once balances are typed, the close button is off: Cancel asks before throwing them away.
        .windowDismissBehavior(typed.values.contains { !$0.isEmpty } ? .disabled : .automatic)
        .confirmationDialog("Cancel this import?", isPresented: $confirmCancel) {
            Button("Cancel Import", role: .destructive) { model.cancelImport() }
            Button("Keep Checking", role: .cancel) {}
        } message: {
            Text("The imported file and the balances you typed are removed. Your Quicken export isn’t changed.")
        }
    }

    /// Title on the left, "Step 1 of 2" on the right, as in Lumenor's sheets.
    private func header(_ title: String, step: Int, back: (() -> Void)? = nil) -> some View {
        HStack(spacing: 8) {
            if let back {
                Button(action: back) { Image(systemName: "chevron.left") }
                    .buttonBorderShape(.circle)
                    .help("Back")
                    .accessibilityLabel("Back")
                    // Taller than the title: centred on it without making the row taller, so the title
                    // sits at the same height on both steps (as Lumenor's header does).
                    .frame(height: 0)
            }
            HStack(alignment: .firstTextBaseline) {
                Text(title).font(.headline)
                Spacer()
                Text("Step \(step) of 2").font(.caption).monospacedDigit().foregroundStyle(.secondary)
            }
        }
    }

    private var cancelButton: some View {
        Button("Cancel", role: .cancel) {
            if typed.values.contains(where: { !$0.isEmpty }) { confirmCancel = true } else { model.cancelImport() }
        }
        .keyboardShortcut(.cancelAction)
    }

    @ViewBuilder private var balancesPage: some View {
        VStack(alignment: .leading, spacing: 4) {
            header("Check Your Balances", step: 1)
            Text("\(report.memorizedPayees) payees · \(report.categories) categories").foregroundStyle(.secondary)
        }
        .padding(20)
        // A Grid, not a Table: a table cell's field needs a click to select the row first, and Tab stays in the row.
        ScrollViewReader { proxy in
        ScrollView {
            Grid(alignment: .leading, horizontalSpacing: 16, verticalSpacing: 8) {
                GridRow {
                    Text("Account")
                    Text("Imported").gridColumnAlignment(.trailing)
                    Text("Quicken Says").gridColumnAlignment(.trailing)
                    Text("")
                }
                .font(.subheadline).foregroundStyle(.secondary)
                ForEach(accounts) { a in
                    GridRow {
                        Text(a.name)
                        Text(Format.money(a.endingBalanceCents))
                        TextField("Quicken says", text: Binding(get: { typed[a.name] ?? "" }, set: { typed[a.name] = $0 }), prompt: Text("Balance"))
                            .labelsHidden().multilineTextAlignment(.trailing).textFieldStyle(.roundedBorder).frame(width: 120)
                            .focused($field, equals: a.name)
                            .id(a.name)
                        if let d = off(a) {
                            Text(d == 0 ? "Match" : "Off \(Format.money(abs(d)))").foregroundStyle(d == 0 ? Color.green : Color.red)
                        } else {
                            Text("")
                        }
                    }
                }
            }
            .monospacedDigit()
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 20)
        }
        .onChange(of: field) { left, now in
            // Tab past the bottom of the list shows the next field.
            if let now { proxy.scrollTo(now) }
            if let left { tidy(left) }
        }
        }
        if !report.skippedAccounts.isEmpty {
            Text("Not imported: " + report.skippedAccounts.map { "\($0.name) (\($0.qifType))" }.joined(separator: ", "))
                .foregroundStyle(.secondary).frame(maxWidth: .infinity, alignment: .leading).padding([.horizontal, .top], 20)
        }
        Divider().padding(.top, 12)
        HStack {
            Text("\(matched) of \(accounts.count) match").foregroundStyle(.secondary)
            Spacer()
            cancelButton
            Button("Continue") { field.map(tidy); closedStep = true }  // the field still being typed in, too
                .keyboardShortcut(.defaultAction)
                .buttonStyle(.borderedProminent)
                .disabled(matched != accounts.count)
        }
        .padding(20)
    }

    /// After the balance check: a QIF export doesn't say which accounts are closed (as on Windows).
    @ViewBuilder private var closedPage: some View {
        header("Which accounts are closed?", step: 2) { closedStep = false }
            .padding([.horizontal, .top], 20)
            .padding(.bottom, 12)
        Form {
            Section {
                ForEach(accounts) { a in
                    // One line: checkbox and name on the left, the amount at the far right.
                    HStack {
                        Toggle(a.name, isOn: Binding(get: { closed.contains(a.id) }, set: { if $0 { closed.insert(a.id) } else { closed.remove(a.id) } }))
                            .toggleStyle(.checkbox)
                        Spacer()
                        Text(Format.money(a.endingBalanceCents)).monospacedDigit().foregroundStyle(.secondary)
                    }
                }
            } footer: {
                Text("Quicken’s export doesn’t say. Closed accounts keep their entries but leave the sidebar. You can also do this later by right-clicking an account.")
            }
        }
        .formStyle(.grouped)
        Divider()
        HStack {
            Spacer()
            cancelButton
            Button("Done") {
                let ids = closed
                model.finishImport {
                    if !ids.isEmpty { model.run { f in for id in ids { try f.setAccountClosed(id: id, closed: true) } } }
                }
            }
            .keyboardShortcut(.defaultAction)
            .buttonStyle(.borderedProminent)
        }
        .padding(20)
    }
}

extension AccountReport: Identifiable {}

/// Wireframe 16: File > Export CSV. One row per split line; the save dialog picks where.
struct ExportSheet: View {
    let model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var account: Int64?
    @State private var from = Format.date("\(Format.calendar.component(.year, from: Date()))-01-01")
    @State private var to = Format.date("\(Format.calendar.component(.year, from: Date()))-12-31")
    @State private var error: String?

    var body: some View {
        FormSheet(title: "Export CSV", error: error, main: "Export…", action: export) {
            Picker("Account", selection: $account) {
                Text("All accounts").tag(Int64?.none)
                ForEach(model.accounts, id: \.id) { Text($0.name).tag(Int64?.some($0.id)) }
            }
            TextField("From", text: $from)
            TextField("To", text: $to)
        }
    }

    private func export() {
        guard let f = Format.iso(from), let t = Format.iso(to) else { error = "Enter the dates as \(DateStyle.current.hint)."; return }
        guard let file = model.file else { return }
        let panel = NSSavePanel()
        panel.title = "Export CSV"
        panel.nameFieldStringValue = model.accounts.first { $0.id == account }?.name ?? model.fileName
        panel.allowedContentTypes = [.commaSeparatedText]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            _ = try file.exportCsv(path: url.path, accountId: account, from: f, to: t)
            dismiss()
        } catch {
            self.error = AppModel.message(error)
        }
    }
}
