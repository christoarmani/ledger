import SwiftUI

/// Wireframe 15: a pane in Settings.
struct BackupSettings: View {
    let model: AppModel
    @State private var restoreAsk: String?
    @State private var status: BackupStatus?
    @State private var folder: String?
    /// The folder before the daily backup was turned off, so turning it on again needs no new choice.
    @State private var lastFolder: String?
    /// The folder picked has another ledger's backups under this file's name.
    @State private var folderTaken = false
    @AppStorage(DateStyle.key) private var dateStyle = 0

    var body: some View {
        Form {
            if model.file == nil {
                Text("Open a file to set up its backups.").foregroundStyle(.secondary)
            } else {
                Section {
                    LabeledContent("Last backup", value: status?.lastSuccess.map { d in
                        Format.date(d) + (status?.lastSuccessTimeText.map { " at \($0)" } ?? "")
                    } ?? "Never")
                    // The core's sentence, the same as the sidebar warning that links here (N9).
                    if let p = status?.problem {
                        Label(p, systemImage: "exclamationmark.triangle").labelStyle(.titleAndIcon).foregroundStyle(.orange)
                    }
                }
                Section("Daily Automatic Backup") {
                    Toggle(isOn: Binding(get: { folder != nil }, set: { on in
                        if !on { lastFolder = folder; setFolder(nil) } else if let lastFolder { useFolder(lastFolder) } else { chooseFolder() }
                    })) {
                        Text("Back up every day")
                        Text(status?.keptNote ?? "")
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
        .confirmationDialog("This folder already has backups of another ledger called “\(model.fileName)”.", isPresented: $folderTaken) {
            // After the question has gone: the panel is modal.
            Button("Choose Another Folder…") { DispatchQueue.main.async { chooseFolder() } }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("Choose a different folder so they don’t replace each other.")
        }
    }

    private func reload() {
        guard let file = model.file, case let today = Format.todayIso() else { return }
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
        useFolder(url.path)
    }

    /// Refused when another ledger with this name backs up there (Chris, 2026-12-22). The daily backup checks it again.
    /// A sleeping NAS can take a minute to answer, so it is woken off the main thread first, as for the daily backup.
    private func useFolder(_ path: String) {
        Task { [weak file = model.file] in
            await Task.detached { _ = try? FileManager.default.contentsOfDirectory(atPath: path) }.value
            guard let file, model.file === file else { return }
            do {
                if try file.otherLedgerIn(folder: path) { folderTaken = true } else { setFolder(path) }
            } catch { model.alert = AppModel.message(error) }
        }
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
                           isPresented: Binding(isSet: path)) {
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

    /// The shared sheet title (N12) with "Step 1 of 2" at the far end, as in Lumenor's sheets.
    private func header(_ title: String, step: Int, back: (() -> Void)? = nil) -> some View {
        SheetTitle(title: title, back: back) {
            Text("Step \(step) of 2").font(.caption).monospacedDigit().foregroundStyle(.secondary)
        }
    }

    private func cancel() {
        if typed.values.contains(where: { !$0.isEmpty }) { confirmCancel = true } else { model.cancelImport() }
    }

    @ViewBuilder private var balancesPage: some View {
        header("Check Your Balances", step: 1)
        Text("\(report.memorizedPayees) \(report.memorizedPayees == 1 ? "payee" : "payees") · \(report.categories) \(report.categories == 1 ? "category" : "categories")").foregroundStyle(.secondary)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 20)
            .padding(.vertical, underHeader)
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
        if !report.warnings.isEmpty {
            // Shut at first: most are harmless, but an amount that couldn't be read came in as 0.00.
            DisclosureGroup("\(report.warnings.count) \(report.warnings.count == 1 ? "line" : "lines") in the file to check") {
                ScrollView {
                    LazyVStack(alignment: .leading) {
                        ForEach(Array(report.warnings.enumerated()), id: \.offset) { Text($1) }
                    }
                    .textSelection(.enabled)
                }
                .frame(height: 100)
            }
            .foregroundStyle(.secondary).padding([.horizontal, .top], 20)
        }
        if !report.skippedAccounts.isEmpty {
            Text("Not imported: " + report.skippedAccounts.map { "\($0.name) (\($0.qifType))" }.joined(separator: ", "))
                .foregroundStyle(.secondary).frame(maxWidth: .infinity, alignment: .leading).padding([.horizontal, .top], 20)
        }
        Divider().padding(.top, 12)
        // The field still being typed in is tidied too.
        SheetFooter(main: "Continue", disabled: matched != accounts.count, cancel: cancel, action: { field.map(tidy); closedStep = true }) {
            Text("\(matched) of \(accounts.count) match").foregroundStyle(.secondary)
        }
    }

    /// After the balance check: a QIF export doesn't say which accounts are closed (as on Windows).
    @ViewBuilder private var closedPage: some View {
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
        .sheetHeader { header("Which accounts are closed?", step: 2) { closedStep = false } }
        Divider()
        SheetFooter(main: "Done", cancel: cancel, action: {
            let ids = closed
            model.finishImport {
                if !ids.isEmpty { model.run { f in for id in ids { try f.setAccountClosed(id: id, closed: true) } } }
            }
        }) { EmptyView() }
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
