import SwiftUI

extension AccountKind {
    /// The order and names of the Type menus.
    static let all: [AccountKind] = [.checking, .savings, .credit, .cash]
    var title: String {
        switch self { case .checking: "Checking"; case .savings: "Savings"; case .credit: "Credit Card"; case .cash: "Cash" }
    }
}

/// View > Show Reconciled Dates.
let showReconciledKey = "showReconciledDates"
/// View > Show Closed Accounts.
let showClosedKey = "showClosedAccounts"

/// Wireframe 1: sidebar of accounts, register on the right (the register arrives in M3.3).
struct MainView: View {
    @Bindable var model: AppModel
    @AppStorage(showClosedKey) private var showClosed = false
    /// The page on screen.
    @State private var selection: Int64?
    /// The sidebar's highlight; goes back to `selection` when leaving is canceled.
    @State private var highlighted: Int64?
    @State private var transfer = false
    @State private var moving = false
    @State private var renaming: Account?
    /// Shown at the bottom of the sidebar only when backups have a problem (Chris, 2026-12-02: stock Label).
    @State private var backupProblem: String?
    @AppStorage(DateStyle.key) private var dateStyle = 0
    /// Sidebar tag for the Scheduled row (account ids are positive).
    private static let scheduled: Int64 = -100
    private static let payees: Int64 = -101
    private static let categories: Int64 = -102

    private static let groups: [(String, Set<AccountKind>)] = [
        ("Spending", [.checking, .cash]), ("Savings", [.savings]), ("Credit", [.credit]),
    ]

    /// Transfers go from the account on screen, so it must be open, with another open one to send to.
    private var canTransfer: Bool {
        let open = model.accounts.filter { !$0.closed }
        return open.count >= 2 && open.contains { $0.id == selection }
    }

    /// Going to another page closes the entry being edited, asking first if it was changed. After the click is done with,
    /// because the question is modal.
    private func go(_ to: Int64?) {
        highlighted = to
        guard to != selection else { return }
        DispatchQueue.main.async {
            model.leaving { selection = to }
            highlighted = selection
        }
    }

    var body: some View {
        NavigationSplitView {
            // The backup warning sits below the list, not over it, so rows never scroll under it (as in Relabel's sidebar footer).
            VStack(spacing: 0) {
                List(selection: Binding(get: { highlighted }, set: go)) {
                    ForEach(Self.groups, id: \.0) { title, kinds in
                        let rows = model.accounts.filter { kinds.contains($0.kind) && (showClosed || !$0.closed) }
                        if !rows.isEmpty {
                            Section(title) {
                                ForEach(rows, id: \.id) { AccountRow(account: $0, balance: model.balances[$0.id] ?? 0).tag($0.id) }
                                    .onMove { model.move(in: rows, from: $0, to: $1) }
                            }
                        }
                    }
                    Section {
                        Label("Scheduled", systemImage: "calendar").tag(Self.scheduled)
                        Label("Payees", systemImage: "person.2").tag(Self.payees)
                        Label("Categories", systemImage: "folder").tag(Self.categories)
                    }
                }
                .listStyle(.sidebar)
                .task(id: model.revision) {
                    guard let file = model.file, let today = Format.iso(Format.today()), let s = try? file.backupStatus(today: today) else { backupProblem = nil; return }
                    if (try? file.setting(key: "backup.folder")) == nil { backupProblem = "Backup not set up"; return }
                    backupProblem = s.lastError ?? (s.warning ? s.daysSince.map { "No backup for \($0) days" } ?? "No backup yet" : nil)
                }
                .textControlSize()
                .navigationSplitViewColumnWidth(min: 200, ideal: 240, max: 320)
                .contextMenu(forSelectionType: Int64.self) { ids in
                    if let id = ids.first, let a = model.accounts.first(where: { $0.id == id }) {
                        // The type decides which group the account is listed in.
                        Picker("Account Type", selection: Binding(get: { a.kind }, set: { k in
                            if k != a.kind { model.run { try $0.setAccountKind(ids: [id], kind: k) } }
                        })) {
                            ForEach(AccountKind.all, id: \.self) { Text($0.title).tag($0) }
                        }
                        .pickerStyle(.menu)
                        Button("Rename Account…") { renaming = a }
                        Button("Move Accounts…") { moving = true }
                        Button(a.closed ? "Reopen Account" : "Close Account") {
                            model.run { try $0.setAccountClosed(id: id, closed: !a.closed) }
                        }
                    }
                }
                if let p = backupProblem {
                    SettingsLink {
                        Label(p, systemImage: "exclamationmark.triangle")
                            .foregroundStyle(.orange)
                            .font(.callout)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .contentShape(.rect)
                    }
                    .buttonStyle(.plain)
                    .padding(12)
                    .help("Open Backup Settings")
                }
            }
        } detail: {
            Group {
                if selection == Self.scheduled {
                    ScheduledView(model: model).navigationTitle("Scheduled")
                } else if selection == Self.payees {
                    PayeesView(model: model, canTransfer: canTransfer) { transfer = true }.navigationTitle("Payees")
                } else if selection == Self.categories {
                    CategoriesView(model: model, canTransfer: canTransfer) { transfer = true }.navigationTitle("Categories")
                } else if let a = model.accounts.first(where: { $0.id == selection }) {
                    RegisterView(model: model, reg: RegisterState(accountId: a.id), canTransfer: canTransfer) { transfer = true }
                        .id(a.id)
                        .navigationTitle(a.name)
                } else {
                    ContentUnavailableView("No Account Selected", systemImage: "building.columns",
                                           description: Text("Choose an account in the sidebar."))
                }
            }
            .id(dateStyle)  // rebuilt so every date follows View > Date Format
        }
        .onChange(of: selection) { highlighted = selection }
        .onChange(of: model.jump) { _, j in if let j { selection = j.accountId } }
        .sheet(isPresented: $model.exporting) { ExportSheet(model: model).textControlSize() }
        .sheet(isPresented: $model.creatingAccount) { NewAccountSheet(model: model).textControlSize() }
        .sheet(isPresented: Binding(get: { renaming != nil }, set: { if !$0 { renaming = nil } })) {
            if let a = renaming { RenameAccountSheet(model: model, account: a).textControlSize() }
        }
        .sheet(isPresented: $moving) { MoveAccountsSheet(model: model, accounts: model.accounts.filter { showClosed || !$0.closed }).textControlSize() }
        .sheet(isPresented: $transfer) {
            if let from = model.accounts.first(where: { $0.id == selection }) { TransferMoneySheet(model: model, from: from).textControlSize() }
        }
        .toolbar {
            // An account's register, Payees and Categories show their own, after Filter (Chris, 2026-12-04): this toolbar's
            // items always come first.
            if !model.accounts.contains(where: { $0.id == selection }), selection != Self.payees, selection != Self.categories {
                ToolbarItem {
                    Button("Transfer Money…", systemImage: "arrow.left.arrow.right") { transfer = true }
                        .help("Transfer Money")
                        .disabled(!canTransfer)
                }
            }
        }
    }
}

/// Keeps toolbar icons in a circle of their own; without it macOS 26+ joins neighbors into one pill (Chris, 2026-12-03).
/// Goes before each page's own items, to part them from Transfer Money: at the end of MainView's toolbar it is dropped.
struct ToolbarGap: ToolbarContent {
    var body: some ToolbarContent {
        if #available(macOS 26.0, *) { ToolbarSpacer(.fixed) }
    }
}

struct AccountRow: View {
    let account: Account
    let balance: Int64
    @AppStorage(DateStyle.key) private var dateStyle = 0
    @AppStorage(showReconciledKey) private var showReconciled = true

    var body: some View {
        HStack(alignment: .firstTextBaseline) {
            VStack(alignment: .leading, spacing: 2) {
                Text(account.name)
                let _ = dateStyle
                if showReconciled, let d = account.lastReconciledOn {
                    Text("Reconciled \(Format.date(d))").font(.caption).foregroundStyle(.secondary)
                }
            }
            Spacer()
            Text(Format.money(balance))
                .monospacedDigit()
                .foregroundStyle(balance < 0 ? .red : .secondary)
        }
        .opacity(account.closed ? 0.5 : 1)
    }
}

struct NewAccountSheet: View {
    let model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    @State private var kind = AccountKind.checking
    @State private var error: String?

    var body: some View {
        FormSheet(title: "New Account", error: error, main: "Create", disabled: name.trimmingCharacters(in: .whitespaces).isEmpty, action: {
            let n = name.trimmingCharacters(in: .whitespaces)
            error = model.tried { _ = try $0.createAccount(name: n, kind: kind) }
            if error == nil { dismiss() }
        }) {
            TextField("Name", text: $name)
            Picker("Type", selection: $kind) {
                ForEach(AccountKind.all, id: \.self) { Text($0.title).tag($0) }
            }
        }
        .navigationTitle("New Account")
    }
}

/// Laid out like New Account; the core refuses an empty name or one another account has.
struct RenameAccountSheet: View {
    let model: AppModel
    let account: Account
    @Environment(\.dismiss) private var dismiss
    @State private var name: String
    @State private var error: String?

    init(model: AppModel, account: Account) {
        self.model = model
        self.account = account
        _name = State(initialValue: account.name)
    }

    var body: some View {
        FormSheet(title: "Rename Account", error: error, main: "Rename", disabled: name.trimmingCharacters(in: .whitespaces).isEmpty, action: {
            error = model.tried { try $0.renameAccount(id: account.id, name: name) }
            if error == nil { dismiss() }
        }) {
            TextField("Name", text: $name)
        }
    }
}

/// Changes the type of several accounts at once, as one undo step, so a whole import can be sorted into groups.
struct MoveAccountsSheet: View {
    let model: AppModel
    @Environment(\.dismiss) private var dismiss
    struct Item: Identifiable { let account: Account; var ticked = false; var id: Int64 { account.id } }
    @State private var items: [Item]
    @State private var kind = AccountKind.savings
    @State private var error: String?

    init(model: AppModel, accounts: [Account]) {
        self.model = model
        _items = State(initialValue: accounts.map { Item(account: $0) })
    }

    private var ticked: [Int64] { items.filter(\.ticked).map(\.id) }

    var body: some View {
        FormSheet(title: "Move Accounts", main: "Move", disabled: ticked.isEmpty, action: {
            error = model.tried { try $0.setAccountKind(ids: ticked, kind: kind) }
            if error == nil { dismiss() }
        }) {
            Section {
                Toggle("Select All", sources: $items, isOn: \.ticked)
                ErrorLine(error)
            }
            // Under a heading for each type, in the sidebar's order.
            ForEach([AccountKind.checking, .cash, .savings, .credit], id: \.self) { k in
                if items.contains(where: { $0.account.kind == k }) {
                    Section(k.title) {
                        ForEach($items) { $i in
                            if i.account.kind == k {
                                Toggle(i.account.closed ? "\(i.account.name) (closed)" : i.account.name, isOn: $i.ticked)
                            }
                        }
                    }
                }
            }
        } leading: {
            // Beside Move, so the accounts are ticked first and where they go is picked last, always in view.
            Picker("Move to", selection: $kind) {
                ForEach(AccountKind.all, id: \.self) { Text($0.title).tag($0) }
            }
            .fixedSize()
        }
        .toggleStyle(.checkbox)
    }
}
