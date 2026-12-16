import AppKit
import SwiftUI

// The Reports window (docs/REPORTS.md, wireframe option A, Chris 2026-12-16): a fixed sidebar like Manage's, and each
// report's settings as menus in its toolbar instead of Quicken's Customize tabs. Print goes through the system print
// panel, whose PDF button saves the PDF dad sends.

enum ReportPage: String, CaseIterable, Identifiable {
    case categories, balances
    static let key = "reports.page"
    var id: String { rawValue }
    var title: String {
        switch self { case .categories: "Itemized Categories"; case .balances: "Account Balances" }
    }
    var symbol: String {
        switch self { case .categories: "list.bullet.indent"; case .balances: "building.columns" }
    }
}

/// The Reports menu: each item opens the one Reports window at its page.
struct ReportsMenu: View {
    let model: AppModel
    @Environment(\.openWindow) private var openWindow
    @AppStorage(ReportPage.key) private var page = ReportPage.categories

    var body: some View {
        ForEach(ReportPage.allCases) { p in
            Button(p.title) { page = p; openWindow(id: "reports") }.disabled(model.file == nil)
        }
    }
}

/// Same layout as ManageView.
struct ReportsView: View {
    let model: AppModel
    @AppStorage(ReportPage.key) private var page = ReportPage.categories

    var body: some View {
        NavigationSplitView {
            List(ReportPage.allCases, selection: Binding(get: { page }, set: { if let p = $0 { page = p } })) {
                Label($0.title, systemImage: $0.symbol).tag($0)
            }
            .listStyle(.sidebar)
            .textControlSize()
            .navigationSplitViewColumnWidth(200)
            .toolbar(removing: .sidebarToggle)
        } detail: {
            switch page {
            case .categories: CategoryReportView(model: model).navigationTitle("Itemized Categories")
            case .balances: BalancesReportView(model: model).navigationTitle("Account Balances")
            }
        }
    }
}

// MARK: - Itemized Categories

/// A row of the report: the category, a subcategory, or one entry.
private struct ReportNode: Identifiable {
    let id: String
    let title: String
    var line: ReportLine?
    var total: Int64?
    var children: [ReportNode] = []
}

struct CategoryReportView: View {
    let model: AppModel
    @AppStorage("reports.period") private var period = Period.lastYear
    /// The last category picked, kept so the window reopens on it; 0 = none. Checked against the file on load.
    @AppStorage("reports.category") private var savedCategory = 0
    private var categoryId: Int64? { savedCategory == 0 ? nil : Int64(savedCategory) }
    /// Empty = every account, closed ones included, like Quicken's All Accounts.
    @State private var accountIds: Set<Int64> = []
    @State private var categories: [CategoryRow] = []
    @State private var report: CategoryReport?
    @State private var collapsed: Set<String> = []

    var body: some View {
        content
            .textControlSize()
            .task(id: "\(model.revision) \(period.rawValue) \(String(describing: categoryId)) \(accountIds.sorted())") { reload() }
            .toolbar {
                ToolbarItem {
                    Picker("Dates", selection: $period) {
                        ForEach(Period.allCases) { Text($0.rawValue).tag($0) }
                    }
                    .help("Dates")
                }
                ToolbarItem { AccountsMenu(accounts: model.accounts, selected: $accountIds) }
                ToolbarItem {
                    Picker("Category", selection: Binding(get: { categoryId }, set: { savedCategory = Int($0 ?? 0) })) {
                        Text("Choose a Category").tag(Int64?.none)
                        ForEach(categories) { Text($0.fullName).tag(Int64?.some($0.id)) }
                    }
                    .help("Category")
                }
                ToolbarGap()
                ToolbarItem {
                    Button("Print…", systemImage: "printer") { printReport() }.help("Print").disabled(report == nil)
                }
                ToolbarItem {
                    Button("Export as CSV…", systemImage: "square.and.arrow.up") { exportCsv() }.help("Export as CSV").disabled(report == nil)
                }
            }
    }

    @ViewBuilder private var content: some View {
        if categoryId == nil {
            ContentUnavailableView("Choose a Category", systemImage: "list.bullet.indent",
                                   description: Text("Pick a category in the toolbar to list its entries and totals."))
        } else if let report, report.groups.isEmpty {
            ContentUnavailableView("No Entries", systemImage: "list.bullet.indent",
                                   description: Text("Nothing in \(report.name) for \(period.rawValue.lowercased())."))
        } else if let top = tree {
            Table(of: ReportNode.self) {
                TableColumn("Description") { n in
                    Text(n.line?.payee ?? n.title).fontWeight(n.line == nil ? .semibold : .regular).lineLimit(1)
                }
                TableColumn("Date") { n in Text(n.line.map { Format.date($0.date) } ?? "").monospacedDigit() }.width(Col.reconcileDate)
                TableColumn("Memo") { n in Text(n.line?.memo ?? "").lineLimit(1) }
                TableColumn("Amount") { n in
                    Text(Format.money(n.line?.amountCents ?? n.total ?? 0))
                        .monospacedDigit()
                        .fontWeight(n.line == nil ? .semibold : .regular)
                        .frame(maxWidth: .infinity, alignment: .trailing)
                }
                .width(Col.reconcileAmount + 16)
            } rows: {
                // Open by default, as Quicken prints them; a click folds a subcategory away.
                DisclosureTableRow(top, isExpanded: expanded(top.id)) {
                    ForEach(top.children) { g in
                        DisclosureTableRow(g, isExpanded: expanded(g.id)) {
                            ForEach(g.children) { TableRow($0) }
                        }
                    }
                }
            }
        } else {
            Color.clear
        }
    }

    private func expanded(_ id: String) -> Binding<Bool> {
        Binding(get: { !collapsed.contains(id) }, set: { if $0 { collapsed.remove(id) } else { collapsed.insert(id) } })
    }

    private var tree: ReportNode? {
        guard let report else { return nil }
        let groups = report.groups.enumerated().map { i, g in
            ReportNode(id: "g\(i)", title: g.name, total: g.totalCents,
                       children: g.lines.enumerated().map { j, l in ReportNode(id: "g\(i).\(j)", title: "", line: l) })
        }
        return ReportNode(id: "top", title: report.name, total: report.totalCents, children: groups)
    }

    private func reload() {
        guard let file = model.file else { return }
        do {
            categories = try file.categories(search: "", filter: .all).filter { $0.kind != "transfer" }
            if let id = categoryId, !categories.contains(where: { $0.id == id }) { savedCategory = 0 }
            guard let id = categoryId else { report = nil; return }
            let (from, to) = period.range()
            report = try file.categoryReport(categoryId: id, from: Format.iso(from), to: Format.iso(to), accounts: Array(accountIds))
            #if DEBUG
            if UserDefaults.standard.string(forKey: "debugPrintPDF") != nil { DispatchQueue.main.async { printReport() } }
            #endif
        } catch {
            model.alert = AppModel.message(error)
        }
    }

    private var subtitle: String {
        let (from, to) = period.range()
        let accounts = accountIds.isEmpty ? "All accounts" : model.accounts.filter { accountIds.contains($0.id) }.map(\.name).joined(separator: ", ")
        return "\(Format.date(from)) through \(Format.date(to)) · \(accounts)"
    }

    private func printReport() {
        guard let report else { return }
        var rows: [PrintRow] = [.heading(report.name, report.totalCents)]
        for g in report.groups {
            rows.append(.subheading(g.name, g.totalCents))
            rows += g.lines.map { .entry(Format.date($0.date), $0.payee, $0.memo, $0.amountCents) }
        }
        printRows(title: "\(report.name) · \(period.rawValue)", subtitle: subtitle, rows: rows)
    }

    private func exportCsv() {
        guard let report else { return }
        var rows = [["Subcategory", "Date", "Description", "Memo", "Amount"]]
        for g in report.groups { rows += g.lines.map { [g.name, $0.date, $0.payee, $0.memo, Format.money($0.amountCents)] } }
        saveCsv(name: "\(report.name) \(period.rawValue)", rows: rows, model: model)
    }
}

/// The toolbar's Accounts menu: All Accounts, or a tick per account.
private struct AccountsMenu: View {
    let accounts: [Account]
    @Binding var selected: Set<Int64>

    var body: some View {
        Menu(selected.isEmpty ? "All Accounts" : selected.count == 1 ? accounts.first { selected.contains($0.id) }?.name ?? "1 Account" : "\(selected.count) Accounts") {
            Toggle("All Accounts", isOn: Binding(get: { selected.isEmpty }, set: { if $0 { selected = [] } }))
            Divider()
            ForEach(accounts, id: \.id) { a in
                Toggle(a.name, isOn: Binding(get: { selected.contains(a.id) }, set: { if $0 { selected.insert(a.id) } else { selected.remove(a.id) } }))
            }
        }
        .help("Accounts")
    }
}

// MARK: - Account Balances

struct BalancesReportView: View {
    let model: AppModel
    @State private var asOf = Date()
    @State private var sections: [(title: String, rows: [(name: String, cents: Int64)])] = []

    /// Quicken's groups, in its order.
    private static let groups: [(String, [AccountKind])] = [("Bank Accounts", [.checking, .savings]), ("Cash Accounts", [.cash]), ("Credit Card Accounts", [.credit])]

    var body: some View {
        Form {
            ForEach(sections, id: \.title) { s in
                Section(s.title) {
                    ForEach(s.rows, id: \.name) { r in LabeledContent(r.name) { Text(Format.money(r.cents)).monospacedDigit() } }
                    LabeledContent { Text(Format.money(total(s.rows))).monospacedDigit() } label: { Text("Total \(s.title)") }.fontWeight(.semibold)
                }
            }
            Section {
                LabeledContent { Text(Format.money(sections.reduce(0) { $0 + total($1.rows) })).monospacedDigit() } label: { Text("Overall Total") }
                    .fontWeight(.semibold)
            }
        }
        .formStyle(.grouped)
        .textControlSize()
        .task(id: "\(model.revision) \(Format.iso(asOf))") { reload() }
        .toolbar {
            ToolbarItem { DatePicker("As of", selection: $asOf, displayedComponents: .date).help("Balances as of this date") }
            ToolbarGap()
            ToolbarItem { Button("Print…", systemImage: "printer") { printReport() }.help("Print") }
        }
    }

    private func total(_ rows: [(name: String, cents: Int64)]) -> Int64 { rows.reduce(0) { $0 + $1.cents } }

    /// Open accounts only, as the sidebar's Net Worth counts them (N6).
    private func reload() {
        guard let file = model.file else { return }
        do {
            let day = Format.iso(asOf)
            sections = try Self.groups.compactMap { title, kinds in
                let rows = try model.accounts.filter { !$0.closed && kinds.contains($0.kind) }.map { ($0.name, try file.balanceAsOf(accountId: $0.id, date: day)) }
                return rows.isEmpty ? nil : (title, rows)
            }
        } catch {
            model.alert = AppModel.message(error)
        }
    }

    private func printReport() {
        var rows: [PrintRow] = []
        for s in sections {
            rows.append(.subheading(s.title, nil))
            rows += s.rows.map { .entry("", $0.name, "", $0.cents) }
            rows.append(.subheading("Total \(s.title)", total(s.rows)))
        }
        rows.append(.heading("Overall Total", sections.reduce(0) { $0 + total($1.rows) }))
        printRows(title: "Account Balances", subtitle: "As of \(Format.date(asOf))", rows: rows)
    }
}

// MARK: - Print and export

private enum PrintRow {
    case heading(String, Int64?)
    case subheading(String, Int64?)
    /// Date, description, memo, amount.
    case entry(String, String, String, Int64)
}

/// Lays the rows out as text with tab stops and hands them to the system print panel (Print or Save as PDF). The
/// text view paginates, so a long report runs onto as many pages as it needs.
@MainActor private func printRows(title: String, subtitle: String, rows: [PrintRow]) {
    let info = NSPrintInfo.shared.copy() as! NSPrintInfo
    info.topMargin = 36; info.bottomMargin = 36; info.leftMargin = 36; info.rightMargin = 36
    info.horizontalPagination = .fit
    info.verticalPagination = .automatic
    info.isVerticallyCentered = false
    let width = info.paperSize.width - info.leftMargin - info.rightMargin

    let body = NSFont.systemFont(ofSize: 10), bold = NSFont.boldSystemFont(ofSize: 10)
    func style(indent: CGFloat, tabs: [CGFloat]) -> NSParagraphStyle {
        let p = NSMutableParagraphStyle()
        p.firstLineHeadIndent = indent
        p.headIndent = indent
        p.tabStops = tabs.map { NSTextTab(textAlignment: .left, location: $0) } + [NSTextTab(textAlignment: .right, location: width)]
        p.lineBreakMode = .byTruncatingTail
        p.paragraphSpacing = 2
        return p
    }
    // shortcut: long text is clipped by character count, not measured; measure with NSString.size if it ever overlaps.
    func clip(_ s: String, _ n: Int) -> String { s.count > n ? String(s.prefix(n - 1)) + "…" : s }

    let out = NSMutableAttributedString()
    out.append(NSAttributedString(string: title + "\n", attributes: [.font: NSFont.boldSystemFont(ofSize: 14)]))
    out.append(NSAttributedString(string: subtitle + "\n\n", attributes: [.font: body, .foregroundColor: NSColor.darkGray]))
    for r in rows {
        switch r {
        case .heading(let name, let cents):
            out.append(NSAttributedString(string: name + (cents.map { "\t" + Format.money($0) } ?? "") + "\n",
                                          attributes: [.font: bold, .paragraphStyle: style(indent: 0, tabs: [])]))
        case .subheading(let name, let cents):
            out.append(NSAttributedString(string: name + (cents.map { "\t" + Format.money($0) } ?? "") + "\n",
                                          attributes: [.font: bold, .paragraphStyle: style(indent: 14, tabs: [])]))
        case .entry(let date, let payee, let memo, let cents):
            let text = date.isEmpty ? "\(clip(payee, 60))\t\(Format.money(cents))\n" : "\(date)\t\(clip(payee, 38))\t\(clip(memo, 34))\t\(Format.money(cents))\n"
            out.append(NSAttributedString(string: text, attributes: [.font: body, .paragraphStyle: style(indent: 28, tabs: date.isEmpty ? [] : [100, 300])]))
        }
    }

    let view = NSTextView(frame: NSRect(x: 0, y: 0, width: width, height: 100))
    view.textContainer?.lineFragmentPadding = 0  // else the right tab at `width` falls outside the line and amounts clip
    view.textStorage?.setAttributedString(out)
    view.sizeToFit()
    var op = NSPrintOperation(view: view, printInfo: info)
    #if DEBUG
    // `-debugPrintPDF <path>`: save straight to that file, no panel, for checking the layout.
    if let path = UserDefaults.standard.string(forKey: "debugPrintPDF") {
        op = NSPrintOperation.pdfOperation(with: view, inside: view.bounds, toPath: path, printInfo: info)
        op.showsProgressPanel = false
    }
    #endif
    op.jobTitle = title
    op.run()
}

@MainActor private func saveCsv(name: String, rows: [[String]], model: AppModel) {
    let panel = NSSavePanel()
    panel.title = "Export as CSV"
    panel.nameFieldStringValue = name
    panel.allowedContentTypes = [.commaSeparatedText]
    guard panel.runModal() == .OK, let url = panel.url else { return }
    do { try writeCsv(path: url.path, rows: rows) } catch { model.alert = AppModel.message(error) }
}

#if DEBUG
/// `-debugReports YES` opens the Reports window at launch, for checking it without the menu bar.
struct DebugOpensReports: ViewModifier {
    @Environment(\.openWindow) private var openWindow
    func body(content: Content) -> some View {
        content.onAppear { if UserDefaults.standard.bool(forKey: "debugReports") { openWindow(id: "reports") } }
    }
}
#endif
