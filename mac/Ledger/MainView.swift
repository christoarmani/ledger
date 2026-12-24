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
/// View > Show Deposits in Green.
let greenDepositsKey = "greenDeposits"

/// Wireframe 1: sidebar of accounts, register on the right (the register arrives in M3.3).
struct MainView: View {
    @Environment(\.openWindow) private var openWindow
    @Bindable var model: AppModel
    @AppStorage(showClosedKey) private var showClosed = false
    /// The page on screen: an account id, or `dashboardTag`.
    @State private var selection: Int64? = dashboardTag
    /// The sidebar's highlight; goes back to `selection` when leaving is canceled.
    @State private var highlighted: Int64? = dashboardTag
    @State private var transfer = false
    @State private var renaming: Account?
    /// Shown at the bottom of the sidebar only when backups have a problem (Chris, 2026-12-02: stock Label).
    @State private var backupProblem: String?
    @AppStorage(DateStyle.key) private var dateStyle = 0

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

    /// The sidebar's rows in the order shown.
    private var rowOrder: [Int64] {
        [dashboardTag] + Self.groups.flatMap { _, kinds in
            model.accounts.filter { kinds.contains($0.kind) && (showClosed || !$0.closed) }.map(\.id)
        }
    }

    private func edit(_ a: Account) { model.leaving { renaming = a } }
    private func toggleClosed(_ a: Account) { model.run { try $0.setAccountClosed(id: a.id, closed: !a.closed) } }

    private func step(_ by: Int) {
        let order = rowOrder
        guard let i = order.firstIndex(where: { $0 == highlighted }), order.indices.contains(i + by) else { return }
        go(order[i + by])
    }

    var body: some View {
        NavigationSplitView {
            // The backup warning sits below the list, not over it, so rows never scroll under it (as in Relabel's sidebar footer).
            VStack(spacing: 0) {
                List(selection: Binding(get: { highlighted }, set: go)) {
                    Label("Dashboard", systemImage: "square.grid.2x2").tag(dashboardTag)
                    ForEach(Self.groups, id: \.0) { title, kinds in
                        let rows = model.accounts.filter { kinds.contains($0.kind) && (showClosed || !$0.closed) }
                        if !rows.isEmpty {
                            Section(title) {
                                ForEach(rows, id: \.id) { AccountRow(account: $0, balance: model.balances[$0.id] ?? 0).tag($0.id) }
                                    .onMove { model.move(in: rows, from: $0, to: $1) }
                            }
                        }
                    }
                }
                .listStyle(.sidebar)
                // Tab and Shift-Tab step down and up the list, as the arrow keys do (Chris, 2026-12-05).
                .onKeyPress(keys: [.tab, backTab]) { press in
                    step(press.key == backTab || press.modifiers.contains(.shift) ? -1 : 1)
                    return .handled
                }
                // Return, or the keypad's Enter, goes to the account's register (Chris, 2026-12-23).
                .onKeyPress(keys: [.return, KeyEquivalent("\u{3}")]) { _ in
                    guard selection != dashboardTag, let focus = model.focusRegister else { return .ignored }
                    focus()
                    return .handled
                }
                .task(id: model.revision) {
                    guard let file = model.file, case let today = Format.todayIso() else { backupProblem = nil; return }
                    do { backupProblem = try file.backupStatus(today: today).problem } catch { backupProblem = AppModel.message(error) }
                }
                .textControlSize()
                .navigationSplitViewColumnWidth(min: 200, ideal: 240, max: 320)
                .contextMenu(forSelectionType: Int64.self) { ids in
                    if let id = ids.first, let a = model.accounts.first(where: { $0.id == id }) {
                        // A new type can rebuild the register, so a half-typed entry is asked about first.
                        Button("Edit Account…") { edit(a) }
                        if a.kind == .credit && !a.closed { Button("Import Statement…") { chooseStatement(id, openWindow) } }
                        Button("Move Accounts…") { model.leaving { model.movingAccounts = true } }
                        Button(a.closed ? "Reopen Account" : "Close Account") { toggleClosed(a) }
                    }
                }
                // Under the accounts, above the backup warning, as on Windows.
                NetWorthRow(total: model.netWorth)
                if let p = backupProblem {
                    SettingsLink {
                        Label(p, systemImage: "exclamationmark.triangle")
                            .foregroundStyle(.orange)
                            .font(.callout)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .contentShape(.rect)
                    }
                    .buttonStyle(.plain)
                    .bottomBar(material: false)
                    .help("Open Backup Settings")
                }
            }
        } detail: {
            Group {
                if selection == dashboardTag, model.file != nil {
                    DashboardView(model: model).navigationTitle("Dashboard")
                } else if let a = model.accounts.first(where: { $0.id == selection }) {
                    RegisterView(model: model, reg: RegisterState(accountId: a.id, showsChk: a.kind.hasChecks, names: a.kind == .credit ? .card : .bank),
                                 canTransfer: canTransfer) { transfer = true }
                        .id("\(a.id) \(a.kind.hasChecks) \(a.kind == .credit)")  // a new type in Edit Account can change the columns
                        .navigationTitle(a.name)
                } else {
                    ContentUnavailableView("No Account Selected", systemImage: "building.columns",
                                           description: Text("Choose an account in the sidebar."))
                }
            }
            .id(dateStyle)  // rebuilt so every date follows Settings > Date format
        }
        .focusedSceneValue(\.shownAccount, model.accounts.first { $0.id == selection }.map { a in
            ShownAccount(closed: a.closed, edit: { edit(a) }, toggleClosed: { toggleClosed(a) })
        })
        .onChange(of: selection) { highlighted = selection }
        .onChange(of: model.jump, initial: true) { _, j in if let j { selection = j.accountId } }  // initial: a jump from Manage can reopen this window
        .sheet(isPresented: $model.exporting) { ExportSheet(model: model).textControlSize() }
        .sheet(isPresented: $model.creatingAccount) { NewAccountSheet(model: model).textControlSize() }
        .sheet(isPresented: Binding(isSet: $renaming)) {
            if let a = renaming { EditAccountSheet(model: model, account: a).textControlSize() }
        }
        .sheet(isPresented: $model.movingAccounts) { MoveAccountsSheet(model: model, accounts: model.accounts.filter { showClosed || !$0.closed }).textControlSize() }
        .sheet(isPresented: $transfer) {
            if let from = model.accounts.first(where: { $0.id == selection }) { TransferMoneySheet(model: model, account: from).textControlSize() }
        }
        .sheet(item: $model.payingCard) { p in
            if let card = model.accounts.first(where: { $0.id == p.id }) { TransferMoneySheet(model: model, account: card, payCents: p.cents, finishReconcile: p.adjust).textControlSize() }
        }
    }
}

/// Shift-Tab, which macOS sends as its own key rather than Tab with Shift.
let backTab = KeyEquivalent("\u{19}")

/// The pages of the Manage window: lists that change a few times a year, kept out of the accounts sidebar (Chris, 2026-12-04).
enum ManagePage: String, CaseIterable, Identifiable {
    case scheduled, payees, categories
    static let key = "managePage"
    var id: String { rawValue }
    var title: String {
        switch self { case .scheduled: "Scheduled"; case .payees: "Payees"; case .categories: "Categories" }
    }
    var symbol: String {
        switch self { case .scheduled: "calendar"; case .payees: "person.2"; case .categories: "folder" }
    }
}

/// The Manage menu: each item opens the one Manage window at its page.
struct ManageMenu: View {
    let model: AppModel
    @Environment(\.openWindow) private var openWindow
    @AppStorage(ManagePage.key) private var page = ManagePage.scheduled
    @FocusedValue(\.manageActions) private var m

    var body: some View {
        ForEach(ManagePage.allCases) { p in
            Button(p.title) { page = p; openWindow(id: "manage") }.disabled(model.file == nil)
        }
        Divider()
        // The row selected in the Manage window, as its right-click menu.
        Button("Merge/Rename Payee…") { unlessAsking { m?.mergePayee?() } }.disabled(m?.mergePayee == nil)
        Button(m?.categoryHidden == true ? "Unhide Category" : "Hide Category") { unlessAsking { m?.toggleHidden?() } }.disabled(m?.toggleHidden == nil)
    }
}

/// One window for Scheduled, Payees and Categories, with a fixed sidebar like the Settings window's.
struct ManageView: View {
    let model: AppModel
    @AppStorage(ManagePage.key) private var page = ManagePage.scheduled

    var body: some View {
        NavigationSplitView {
            List(ManagePage.allCases, selection: Binding(get: { page }, set: { if let p = $0 { page = p } })) {
                Label($0.title, systemImage: $0.symbol).tag($0)
            }
            .listStyle(.sidebar)
            .textControlSize()
            .navigationSplitViewColumnWidth(200)  // fixed, with no sidebar button, like Settings (Chris, 2026-12-04)
            .toolbar(removing: .sidebarToggle)
        } detail: {
            switch page {
            case .scheduled: ScheduledView(model: model).navigationTitle("Scheduled")
            case .payees: PayeesView(model: model).navigationTitle("Payees")
            case .categories: CategoriesView(model: model).navigationTitle("Categories")
            }
        }
    }
}

/// Keeps toolbar icons in a circle of their own; without it macOS 26+ joins neighbors into one pill (Chris, 2026-12-03).
struct ToolbarGap: ToolbarContent {
    var body: some ToolbarContent {
        if #available(macOS 26.0, *) { ToolbarSpacer(.fixed) }
    }
}

/// The bottom of the sidebar: the open accounts added up (ending balances, so credit cards count against it). Closed
/// accounts never count, shown or not (N6).
struct NetWorthRow: View {
    let total: Int64

    var body: some View {
        VStack(spacing: 0) {
            Divider()
            HStack(alignment: .firstTextBaseline) {
                Text("Net Worth")
                Spacer()
                Text(Format.money(total))
                    .monospacedDigit()
                    .foregroundStyle(total < 0 ? .red : .primary)
            }
            .fontWeight(.semibold)
            .textControlSize()
            .bottomBar(material: false)
            .accessibilityElement(children: .combine)
        }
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
                // Closed: secondary grey like everything else set aside (N16), not dimmed.
                // Only closed ones get a style: .primary would turn the open names brighter than the sidebar's own text.
                if account.closed { Text(account.name).foregroundStyle(.secondary) } else { Text(account.name) }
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
    }
}

/// Laid out like New Account; the core refuses an empty name or one another account has.
struct EditAccountSheet: View {
    let model: AppModel
    let account: Account
    @Environment(\.dismiss) private var dismiss
    @State private var name: String
    @State private var kind: AccountKind
    @State private var error: String?

    init(model: AppModel, account: Account) {
        self.model = model
        self.account = account
        _name = State(initialValue: account.name)
        _kind = State(initialValue: account.kind)
    }

    var body: some View {
        FormSheet(title: "Edit Account", error: error, main: "Save", disabled: name.trimmingCharacters(in: .whitespaces).isEmpty, action: {
            error = model.tried {
                if name != account.name { try $0.renameAccount(id: account.id, name: name) }
                if kind != account.kind { try $0.setAccountKind(ids: [account.id], kind: kind) }
            }
            if error == nil { dismiss() }
        }) {
            TextField("Name", text: $name)
            Picker("Type", selection: $kind) {
                ForEach(AccountKind.all, id: \.self) { Text($0.title).tag($0) }
            }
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
        // The error shows at the bottom, next to Move to and Move, which cause it (N16).
        FormSheet(title: "Move Accounts", error: error, main: "Move", disabled: ticked.isEmpty, action: {
            error = model.tried { try $0.setAccountKind(ids: ticked, kind: kind) }
            if error == nil { dismiss() }
        }) {
            Section {
                Toggle("Select All", sources: $items, isOn: \.ticked)
            }
            // Under a heading for each type, in the sidebar's order.
            ForEach([AccountKind.checking, .cash, .savings, .credit], id: \.self) { k in
                if items.contains(where: { $0.account.kind == k }) {
                    Section(k.title) {
                        ForEach($items) { $i in
                            if i.account.kind == k {
                                Toggle(i.account.shownName, isOn: $i.ticked)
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
