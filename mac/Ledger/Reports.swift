import AppKit
import SwiftUI

// The Reports window (docs/REPORTS.md, wireframe option A, Chris 2026-12-16): a fixed sidebar like Manage's, and each
// report's settings as menus in its toolbar instead of Quicken's Customize tabs. Print goes through the system print
// panel, whose PDF button saves the PDF dad sends.

enum ReportPage: String, CaseIterable, Identifiable {
    case categories, balances, transactions, summary, comparison, netWorth
    static let key = "reports.page"
    var id: String { rawValue }
    var title: String {
        switch self {
        case .categories: "Categories"
        case .balances: "Balances"
        case .transactions: "Transactions"
        case .summary: "Summary"
        case .comparison: "Comparison"
        case .netWorth: "Net Worth"
        }
    }
    var symbol: String {
        switch self {
        case .categories: "list.bullet.indent"
        case .balances: "building.columns"
        case .transactions: "list.bullet.rectangle"
        case .summary: "chart.bar"
        case .comparison: "arrow.left.arrow.right"
        case .netWorth: "chart.xyaxis.line"
        }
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
            case .transactions: TransactionsReportView(model: model).navigationTitle("Transactions")
            case .summary: SummaryReportView(model: model).navigationTitle("Summary")
            case .comparison: ComparisonReportView(model: model).navigationTitle("Comparison")
            case .netWorth: NetWorthReportView(model: model).navigationTitle("Net Worth")
            }
        }
    }
}

// MARK: - Dates

/// The Dates menu's choices: the Dashboard's periods, then All Dates and Custom.
enum ReportDates: RawRepresentable, Hashable, CaseIterable {
    case preset(Period), all, custom
    static let allCases = Period.allCases.map(ReportDates.preset) + [.all, .custom]

    init?(rawValue: String) {
        guard let d = Self.allCases.first(where: { $0.rawValue == rawValue }) else { return nil }
        self = d
    }
    var rawValue: String {
        switch self { case .preset(let p): p.rawValue; case .all: "All Dates"; case .custom: "Custom" }
    }
    /// At the end of a report's title; custom dates are on the line under it.
    var titleEnd: String { self == .custom ? "" : " · \(rawValue)" }
    /// "Nothing in Auto for last year."
    var inSentence: String {
        switch self { case .preset(let p): p.rawValue.lowercased(); case .all: "any date"; case .custom: "these dates" }
    }
}

/// A report's dates: its own choice in the Dates menu, and the custom days, which all reports share.
struct ReportDatesSetting: DynamicProperty {
    @AppStorage var choice: ReportDates
    /// YYYY-MM-DD; empty until the first custom date is picked, which stands for this year up to today.
    @AppStorage("reports.customFrom") var customFrom = ""
    @AppStorage("reports.customTo") var customTo = ""

    init(_ key: String, start: Period) { _choice = AppStorage(wrappedValue: .preset(start), key) }

    var id: String { "\(choice.rawValue) \(customFrom) \(customTo)" }

    /// First and last day as YYYY-MM-DD, inclusive.
    func range(_ file: LedgerFile) throws -> (from: String, to: String) {
        switch choice {
        case .preset(let p):
            let (from, to) = p.range()
            return (Format.iso(from), Format.iso(to))
        case .all:
            let d = try file.allDates(today: Format.todayIso())
            return (d.from, d.to)
        case .custom:
            let (from, to) = (Format.iso(from.wrappedValue), Format.iso(to.wrappedValue))
            return (min(from, to), max(from, to))  // picked the wrong way around
        }
    }

    var from: Binding<Date> {
        Binding(get: { Format.day(iso: customFrom) ?? Period.yearToDate.range().0 }, set: { customFrom = Format.iso($0) })
    }
    var to: Binding<Date> { Binding(get: { Format.day(iso: customTo) ?? Date() }, set: { customTo = Format.iso($0) }) }
}

/// The toolbar's Dates menu, with the two days beside it while it is on Custom.
struct DatesMenu: ToolbarContent {
    let dates: ReportDatesSetting

    var body: some ToolbarContent {
        ToolbarItem {
            Picker("Dates", selection: dates.$choice) {
                ForEach(ReportDates.allCases, id: \.self) { Text($0.rawValue).tag($0) }
            }
            .help("Dates")
        }
        if dates.choice == .custom {
            ToolbarItem { DatePicker("From", selection: dates.from, displayedComponents: .date).help("First day") }
            ToolbarItem { DatePicker("To", selection: dates.to, displayedComponents: .date).help("Last day") }
        }
    }
}

/// The line under a report's title: "1/1/2025 through 12/31/2025 · All accounts".
func reportSubtitle(_ range: (from: String, to: String), _ accounts: [Account], _ picked: Set<Int64>) -> String {
    "\(Format.date(range.from)) through \(Format.date(range.to)) · \(accountsLine(accounts, picked))"
}

func accountsLine(_ accounts: [Account], _ picked: Set<Int64>) -> String {
    picked.isEmpty ? "All accounts" : accounts.filter { picked.contains($0.id) }.map(\.name).joined(separator: ", ")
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
    private var dates = ReportDatesSetting("reports.period", start: .lastYear)
    /// The last category picked, kept so the window reopens on it; 0 = none. Checked against the file on load.
    @AppStorage("reports.category") private var savedCategory = 0
    private var categoryId: Int64? { savedCategory == 0 ? nil : Int64(savedCategory) }
    /// Empty = every account, closed ones included, like Quicken's All Accounts.
    @State private var accountIds: Set<Int64> = []
    @State private var categories: [CategoryRow] = []
    @State private var report: CategoryReport?
    @State private var collapsed: Set<String> = []
    /// The dates `report` covers.
    @State private var range = (from: "", to: "")

    var body: some View {
        content
            .textControlSize()
            .task(id: "\(model.revision) \(dates.id) \(String(describing: categoryId)) \(accountIds.sorted())") { reload() }
            .toolbar {
                DatesMenu(dates: dates)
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
                                   description: Text("Nothing in \(report.name) for \(dates.choice.inSentence)."))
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
            range = try dates.range(file)
            report = try file.categoryReport(categoryId: id, from: range.from, to: range.to, accounts: Array(accountIds))
            #if DEBUG
            if UserDefaults.standard.string(forKey: "debugPrintPDF") != nil { DispatchQueue.main.async { printReport() } }
            #endif
        } catch {
            model.alert = AppModel.message(error)
        }
    }

    private func printReport() {
        guard let report else { return }
        var rows: [PrintRow] = [.heading(report.name, report.totalCents)]
        for g in report.groups {
            rows.append(.subheading(g.name, g.totalCents))
            rows += g.lines.map { .entry(Format.date($0.date), $0.payee, $0.memo, $0.amountCents) }
        }
        printRows(report: "Itemized Categories", title: report.name + dates.choice.titleEnd, subtitle: reportSubtitle(range, model.accounts, accountIds),
                  columns: ["Date", "Description", "Memo", "Amount"], rows: rows, fileName: model.fileName)
    }

    private func exportCsv() {
        guard let report else { return }
        var rows = [["Subcategory", "Date", "Description", "Memo", "Amount"]]
        for g in report.groups { rows += g.lines.map { [g.name, $0.date, $0.payee, $0.memo, Format.money($0.amountCents)] } }
        saveCsv(name: "\(report.name) \(dates.choice.rawValue)", rows: rows, model: model)
    }
}

/// The toolbar's Accounts menu: All Accounts, or a tick per account.
struct AccountsMenu: View {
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
            #if DEBUG
            if UserDefaults.standard.string(forKey: "debugPrintPDF") != nil { DispatchQueue.main.async { printReport() } }
            #endif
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
        printRows(report: "Account Balances", title: "Account Balances", subtitle: "As of \(Format.date(asOf))",
                  columns: ["Account", "Balance"], rows: rows, fileName: model.fileName)
    }
}

// MARK: - Print and export

private enum PrintRow {
    case heading(String, Int64?)
    case subheading(String, Int64?)
    /// Date, description, memo, amount.
    case entry(String, String, String, Int64)
}

/// Lays the rows out as text with tab stops and hands them to the system print panel (Print or Save as PDF). Every page
/// repeats the title, the dates line and the column headings at the top and a footer at the bottom, as Quicken prints.
/// Portrait or landscape, as chosen in the panel: the layout is made again for the paper's width.
@MainActor private func printRows(report: String, title: String, subtitle: String, columns: [String], rows: [PrintRow], fileName: String) {
    let body = NSFont.systemFont(ofSize: 10), bold = NSFont.boldSystemFont(ofSize: 10)
    /// The header (title, dates line, column headings) and the rows for a printable width: 540 pt on portrait Letter.
    func layout(_ width: CGFloat) -> PrintSheet {
        func style(indent: CGFloat, tabs: [CGFloat]) -> NSParagraphStyle {
            let p = NSMutableParagraphStyle()
            p.firstLineHeadIndent = indent
            p.headIndent = indent
            p.tabStops = tabs.map { NSTextTab(textAlignment: .left, location: $0) } + [NSTextTab(textAlignment: .right, location: width)]
            p.lineBreakMode = .byTruncatingTail
            p.paragraphSpacing = 2
            return p
        }
        // Description and Memo share the room after the date: Memo starts at 300 on portrait, further right on wider paper,
        // and both may hold more characters.
        let wider = (width - 100) / 440
        // Entries: date, description, memo, amount; or account, balance.
        let entryTabs: [CGFloat] = columns.count > 2 ? [100, 100 + 200 * wider] : []
        // shortcut: long text is clipped by character count, not measured; measure with NSString.size if it ever overlaps.
        func clip(_ s: String, _ portrait: Int) -> String {
            let n = Int(CGFloat(portrait) * wider)
            return s.count > n ? String(s.prefix(n - 1)) + "…" : s
        }

        let header = printHeader(title, subtitle, NSAttributedString(string: columns.joined(separator: "\t"),
                                                                     attributes: [.font: bold, .paragraphStyle: style(indent: 28, tabs: entryTabs)]))

        let out = NSMutableAttributedString()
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
                out.append(NSAttributedString(string: text, attributes: [.font: body, .paragraphStyle: style(indent: 28, tabs: entryTabs)]))
            }
        }
        return (header, out)
    }

    runPrint(report: report, title: title, fileName: fileName) { [layout($0)] }
}

/// What a run of pages prints: the header at the top of each, and the rows. A table too wide for the paper is several.
typealias PrintSheet = (header: NSAttributedString, rows: NSAttributedString)

func printHeader(_ title: String, _ subtitle: String, _ columns: NSAttributedString) -> NSAttributedString {
    let header = NSMutableAttributedString()
    header.append(NSAttributedString(string: title + "\n", attributes: [.font: NSFont.boldSystemFont(ofSize: 14)]))
    header.append(NSAttributedString(string: subtitle + "\n\n", attributes: [.font: NSFont.systemFont(ofSize: 10), .foregroundColor: NSColor.darkGray]))
    header.append(columns)
    return header
}

/// The print job of every report. `layout` makes the sheets for a printable width; `landscape` is what the panel starts on.
/// `newPanel` puts Paper Size and Orientation in the panel and turns the header and footer the right way up in its preview.
/// Itemized Categories and Account Balances go without until Chris says so; with it for all, the parameter can go.
@MainActor func runPrint(report: String, title: String, fileName: String, landscape: Bool = false, newPanel: Bool = false, layout: @escaping (CGFloat) -> [PrintSheet]) {
    let info = NSPrintInfo.shared.copy() as! NSPrintInfo
    info.leftMargin = 36; info.rightMargin = 36
    info.isVerticallyCentered = false
    if landscape { info.orientation = .landscape }

    // The header sits in the top margin, the footer in the bottom one; 36 pt of paper edge stays clear above and below.
    // Its three lines are as tall on any paper.
    let header = layout(info.paperSize.width - info.leftMargin - info.rightMargin)[0].header
    let headerHeight = ceil(header.boundingRect(with: NSSize(width: 540, height: 1000), options: [.usesLineFragmentOrigin, .usesFontLeading]).height)
    info.topMargin = 36 + headerHeight + 8
    info.bottomMargin = 36 + 18

    let view = ReportPrintView(frame: NSRect(x: 0, y: 0, width: 100, height: 100))
    view.textContainer?.lineFragmentPadding = 0  // else the right tab at `width` falls outside the line and amounts clip
    view.textContainer?.widthTracksTextView = false  // the frame becomes the paper's size while the page border draws
    view.layout = layout
    view.uprightPreview = newPanel
    view.footer = "\(report) printed from \(fileName) on \(Format.today())"
    #if DEBUG
    // `-debugPrintPDF <path>`: the same print job, saved straight to that file with no panel, for checking the layout.
    // (pdfOperation(inside: bounds) would make one tall page instead of paginating.) `-debugPrintLandscape YES` turns the paper.
    let debugPath = UserDefaults.standard.string(forKey: "debugPrintPDF")
    if let debugPath {
        info.jobDisposition = .save
        info.dictionary()[NSPrintInfo.AttributeKey.jobSavingURL] = URL(fileURLWithPath: debugPath)
        if UserDefaults.standard.object(forKey: "debugPrintLandscape") != nil {
            info.orientation = UserDefaults.standard.bool(forKey: "debugPrintLandscape") ? .landscape : .portrait
        }
    }
    #endif
    let op = NSPrintOperation(view: view, printInfo: info)
    #if DEBUG
    if debugPath != nil { op.showsPrintPanel = false; op.showsProgressPanel = false }
    #endif
    if newPanel { op.printPanel.options.formUnion([.showsPaperSize, .showsOrientation]) }
    op.jobTitle = title
    op.run()
}

/// The printed report: lays itself out for the paper chosen in the panel, breaks pages between whole lines (so no row is
/// cut in half and the page count is known for "Page X of Y"), and draws the header and footer in each page's margins.
private final class ReportPrintView: NSTextView {
    var layout: (CGFloat) -> [PrintSheet] = { _ in [] }
    var footer = ""
    var uprightPreview = false
    private var sheets: [PrintSheet] = []
    private var laidOutWidth: CGFloat = 0
    /// Each page's rows, and which sheet they are from.
    private var pages: [(rows: NSRect, sheet: Int)] = []

    /// Asked again whenever the panel's paper, orientation or scale changes.
    override func knowsPageRange(_ range: NSRangePointer) -> Bool {
        guard let lm = layoutManager, let tc = textContainer, let info = NSPrintOperation.current?.printInfo else { return false }
        let width = info.paperSize.width - info.leftMargin - info.rightMargin
        if width != laidOutWidth {
            sheets = layout(width)
            setFrameSize(NSSize(width: width, height: frame.height))
            tc.containerSize = NSSize(width: width, height: .greatestFiniteMagnitude)
            let all = NSMutableAttributedString()
            for s in sheets { all.append(s.rows) }
            textStorage?.setAttributedString(all)
            sizeToFit()
            laidOutWidth = width
        }
        let height = info.paperSize.height - info.topMargin - info.bottomMargin
        lm.ensureLayout(for: tc)
        pages = []
        var top: CGFloat = 0, bottom: CGFloat = 0, sheet = 0
        var sheetEnd = sheets.first?.rows.length ?? 0  // in characters
        lm.enumerateLineFragments(forGlyphRange: lm.glyphRange(for: tc)) { line, _, _, glyphs, _ in
            let nextSheet = sheet + 1 < self.sheets.count && lm.characterIndexForGlyph(at: glyphs.location) >= sheetEnd
            if nextSheet || line.maxY - top > height {
                self.pages.append((NSRect(x: 0, y: top, width: self.bounds.width, height: bottom - top), sheet))
                top = bottom
            }
            if nextSheet {
                sheet += 1
                sheetEnd += self.sheets[sheet].rows.length
            }
            bottom = line.maxY
        }
        pages.append((NSRect(x: 0, y: top, width: bounds.width, height: bottom - top), sheet))
        range.pointee = NSRange(location: 1, length: pages.count)
        return true
    }

    override func rectForPage(_ page: Int) -> NSRect { pages[page - 1].rows }

    /// Each page's rows start right under the header, whatever their height.
    override func locationOfPrintRect(_ rect: NSRect) -> NSPoint {
        guard let info = NSPrintOperation.current?.printInfo else { return super.locationOfPrintRect(rect) }
        return NSPoint(x: info.leftMargin, y: info.paperSize.height - info.topMargin - rect.height)
    }

    /// Called per page with the whole sheet of paper as the drawing area, measured from its bottom-left corner.
    override func drawPageBorder(with borderSize: NSSize) {
        guard let op = NSPrintOperation.current else { return }
        NSGraphicsContext.saveGraphicsState()
        defer { NSGraphicsContext.restoreGraphicsState() }
        // The panel's preview runs inside its own flipped list and says "flipped" of an upright page; the transform tells the truth.
        if uprightPreview, let cg = NSGraphicsContext.current?.cgContext {
            NSGraphicsContext.current = NSGraphicsContext(cgContext: cg, flipped: cg.ctm.d < 0)
        }
        let info = op.printInfo
        let width = borderSize.width - info.leftMargin - info.rightMargin
        // A band `height` tall whose top is `top` points below the paper's top edge.
        func band(_ top: CGFloat, _ height: CGFloat) -> NSRect {
            let flipped = NSGraphicsContext.current?.isFlipped ?? false
            return NSRect(x: info.leftMargin, y: flipped ? top : borderSize.height - top - height, width: width, height: height)
        }
        sheets[pages[op.currentPage - 1].sheet].header.draw(in: band(36, info.topMargin - 36))
        let small: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 8), .foregroundColor: NSColor.darkGray]
        let line = band(borderSize.height - 36 - 10, 10)
        NSAttributedString(string: footer, attributes: small).draw(in: line)
        let page = NSAttributedString(string: "Page \(op.currentPage) of \(pages.count)", attributes: small)
        page.draw(in: NSRect(x: line.maxX - page.size().width, y: line.minY, width: page.size().width, height: line.height))
    }
}

@MainActor func saveCsv(name: String, rows: [[String]], model: AppModel) {
    #if DEBUG
    // `-debugCsv <path>`: straight to that file with no panel.
    if let path = UserDefaults.standard.string(forKey: "debugCsv") {
        do { try writeCsv(path: path, rows: rows) } catch { model.alert = AppModel.message(error) }
        return
    }
    #endif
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
