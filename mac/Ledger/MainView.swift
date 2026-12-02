import SwiftUI

/// Wireframe 1: sidebar of accounts, register on the right (the register arrives in M3.3).
struct MainView: View {
    @Bindable var model: AppModel
    @AppStorage("showClosedAccounts") private var showClosed = false
    @State private var selection: Int64?
    @State private var newAccount = false
    @State private var transfer = false
    /// Shown at the bottom of the sidebar only when backups have a problem (Chris, 2026-12-02: stock Label).
    @State private var backupProblem: String?
    /// Sidebar tag for the Scheduled row (account ids are positive).
    private static let scheduled: Int64 = -100
    private static let payees: Int64 = -101
    private static let categories: Int64 = -102

    private static let groups: [(String, Set<AccountKind>)] = [
        ("Spending", [.checking, .cash]), ("Savings", [.savings]), ("Credit", [.credit]),
    ]

    var body: some View {
        NavigationSplitView {
            List(selection: $selection) {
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
            .safeAreaInset(edge: .bottom) {
                if let p = backupProblem {
                    Label(p, systemImage: "exclamationmark.triangle")
                        .foregroundStyle(.orange)
                        .font(.callout)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(12)
                        .help("See Settings > Backup")
                }
            }
            .task(id: model.revision) {
                guard let today = Format.iso(Format.today()), let s = try? model.file?.backupStatus(today: today) else { backupProblem = nil; return }
                backupProblem = s.lastError ?? (s.warning ? (s.daysSince.map { "No backup for \($0) days" } ?? "No backup yet") : nil)
            }
            .navigationSplitViewColumnWidth(min: 200, ideal: 240, max: 320)
            .contextMenu(forSelectionType: Int64.self) { ids in
                if let id = ids.first, let a = model.accounts.first(where: { $0.id == id }) {
                    Button(a.closed ? "Reopen Account" : "Close Account") {
                        model.run { try $0.setAccountClosed(id: id, closed: !a.closed) }
                    }
                }
            }
            .toolbar {
                ToolbarItem {
                    Button("New Account…", systemImage: "plus") { newAccount = true }
                        .help("New Account")
                }
            }
        } detail: {
            if selection == Self.scheduled {
                ScheduledView(model: model) { selection = $0 }
                    .navigationTitle("Scheduled")
            } else if selection == Self.payees {
                PayeesView(model: model).navigationTitle("Payees")
            } else if selection == Self.categories {
                CategoriesView(model: model).navigationTitle("Categories")
            } else if let a = model.accounts.first(where: { $0.id == selection }) {
                RegisterView(model: model, reg: RegisterState(accountId: a.id))
                    .id(a.id)
                    .navigationTitle(a.name)
            } else {
                ContentUnavailableView("No Account Selected", systemImage: "building.columns",
                                       description: Text("Choose an account in the sidebar."))
            }
        }
        .onChange(of: model.jump) { _, j in if let j { selection = j.accountId } }
        .sheet(isPresented: $model.exporting) { ExportSheet(model: model) }
        .sheet(isPresented: $newAccount) { NewAccountSheet(model: model) }
        .sheet(isPresented: $transfer) { TransferMoneySheet(model: model, fromAccount: selection) }
        .toolbar {
            ToolbarItem {
                Button("Transfer Money…", systemImage: "arrow.left.arrow.right") { transfer = true }
                    .help("Transfer Money")
                    .disabled(model.accounts.filter { !$0.closed }.count < 2)
            }
        }
    }
}

struct AccountRow: View {
    let account: Account
    let balance: Int64

    var body: some View {
        HStack(alignment: .firstTextBaseline) {
            VStack(alignment: .leading, spacing: 2) {
                Text(account.name)
                if let d = account.lastReconciledOn {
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

    var body: some View {
        VStack(spacing: 0) {
            Text("New Account").font(.headline)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding([.horizontal, .top], 20)
            Form {
                TextField("Name", text: $name)
                Picker("Type", selection: $kind) {
                    Text("Checking").tag(AccountKind.checking)
                    Text("Savings").tag(AccountKind.savings)
                    Text("Credit Card").tag(AccountKind.credit)
                    Text("Cash").tag(AccountKind.cash)
                }
            }
            .formStyle(.grouped)
            Divider()
            HStack {
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Create") {
                    let n = name.trimmingCharacters(in: .whitespaces)
                    model.run { _ = try $0.createAccount(name: n, kind: kind) }
                    dismiss()
                }
                .keyboardShortcut(.defaultAction)
                .buttonStyle(.borderedProminent)
                .disabled(name.trimmingCharacters(in: .whitespaces).isEmpty)
            }
            .padding(20)
        }
        .frame(width: 480)
        .navigationTitle("New Account")
    }
}

/// Display formats: money as 1,234.56 (no currency sign, like the register), dates as M/D/YYYY.
enum Format {
    static func money(_ cents: Int64) -> String {
        (Decimal(cents) / 100).formatted(.number.precision(.fractionLength(2)))
    }

    static func date(_ iso: String) -> String {
        let p = iso.split(separator: "-").compactMap { Int($0) }
        return p.count == 3 ? "\(p[1])/\(p[2])/\(p[0])" : iso
    }

    static let dateFormat: DateFormatter = {
        let f = DateFormatter(); f.locale = Locale(identifier: "en_US_POSIX"); f.dateFormat = "M/d/yyyy"; f.isLenient = false; return f
    }()

    static func today() -> String { dateFormat.string(from: Date()) }

    /// "3/7/2026" → a date; "3/7" means this year.
    static func parseDate(_ s: String) -> Date? {
        let p = s.trimmingCharacters(in: .whitespaces).split(separator: "/").compactMap { Int($0) }
        guard p.count == 2 || p.count == 3 else { return nil }
        let year = p.count == 3 ? (p[2] < 100 ? 2000 + p[2] : p[2]) : Calendar.current.component(.year, from: Date())
        var c = DateComponents(); c.year = year; c.month = p[0]; c.day = p[1]
        guard let d = Calendar.current.date(from: c), Calendar.current.component(.day, from: d) == p[1] else { return nil }
        return d
    }

    /// M/D/YYYY → the core's YYYY-MM-DD.
    static func iso(_ s: String) -> String? {
        guard let d = parseDate(s) else { return nil }
        let c = Calendar.current.dateComponents([.year, .month, .day], from: d)
        return String(format: "%04d-%02d-%02d", c.year!, c.month!, c.day!)
    }
}
