import AppKit
import Charts
import SwiftUI

// The Reports window's Transactions, Summary, Comparison and Net Worth (docs/REPORTS.md, plans/reports-more.md). Same
// toolbar as Itemized Categories. The core does the grouping, totals, columns and differences; this only draws the rows.

/// A choice in a report's own menu, kept between launches by its name.
protocol ReportChoice: RawRepresentable<String>, CaseIterable, Hashable {}
extension ReportChoice {
    public init?(rawValue: String) {
        guard let c = Self.allCases.first(where: { $0.rawValue == rawValue }) else { return nil }
        self = c
    }
}

extension TransactionsBy: ReportChoice {
    public static let allCases: [Self] = [.account, .category, .payee, .month]
    public var rawValue: String {
        switch self { case .account: "By Account"; case .category: "By Category"; case .payee: "By Payee"; case .month: "By Month" }
    }
}

extension SummaryBy: ReportChoice {
    public static let allCases: [Self] = [.category, .payee]
    public var rawValue: String { "By \(name)" }
    /// A switch: == on an enum with a raw value compares raw values, which would call this again without end.
    var name: String { switch self { case .category: "Category"; case .payee: "Payee" } }
}

extension ReportInterval: ReportChoice {
    public static let allCases: [Self] = [.total, .month, .quarter, .year]
    public var rawValue: String {
        switch self { case .total: "Total Only"; case .month: "By Month"; case .quarter: "By Quarter"; case .year: "By Year" }
    }
}

extension ReportCompare: ReportChoice {
    public static let allCases: [Self] = [.monthToLastMonth, .yearToDateToLastYear, .lastYearToYearBefore]
    public var rawValue: String {
        switch self {
        case .monthToLastMonth: "This Month vs. Last Month"
        case .yearToDateToLastYear: "Year to Date vs. Last Year"
        case .lastYearToYearBefore: "Last Year vs. Year Before"
        }
    }
}

private struct ChoicePicker<C: ReportChoice>: View {
    let title: String
    @Binding var selection: C
    var choices = Array(C.allCases)

    var body: some View {
        Picker(title, selection: $selection) {
            ForEach(choices, id: \.self) { Text($0.rawValue).tag($0) }
        }
        .help(title)
    }
}

/// Print and Export, at the end of the toolbar as on Itemized Categories.
private struct ReportOutput: ToolbarContent {
    let ready: Bool
    let print: () -> Void
    let export: () -> Void

    var body: some ToolbarContent {
        ToolbarGap()
        ToolbarItem { Button("Print…", systemImage: "printer", action: print).help("Print").disabled(!ready) }
        ToolbarItem { Button("Export as CSV…", systemImage: "square.and.arrow.up", action: export).help("Export as CSV").disabled(!ready) }
    }
}

/// `-debugPrintPDF` and `-debugCsv`: prints and exports a report as soon as it is loaded.
@MainActor private func debugOutput(print: @escaping () -> Void, export: @escaping () -> Void) {
    #if DEBUG
    if UserDefaults.standard.string(forKey: "debugPrintPDF") != nil { DispatchQueue.main.async(execute: print) }
    if UserDefaults.standard.string(forKey: "debugCsv") != nil { DispatchQueue.main.async(execute: export) }
    #endif
}

/// Money in green and balances below 0 in red, as in the register (View > Show Deposits in Green).
private struct ReportAmount: View {
    let cents: Int64?
    var balance = false
    @AppStorage(greenDepositsKey) private var greenDeposits = true

    var body: some View {
        MoneyCell(cents)
            .monospacedDigit()
            .foregroundStyle((cents ?? 0) == 0 ? .primary : balance ? (cents! < 0 ? Color.red : .primary) : cents! > 0 && greenDeposits ? .green : .primary)
    }
}

// MARK: - Transactions

struct TransactionsReportView: View {
    let model: AppModel
    private var dates = ReportDatesSetting("reports.transactions.dates", start: .yearToDate)
    @AppStorage("reports.transactions.by") private var by = TransactionsBy.account
    @State private var accountIds: Set<Int64> = []
    @State private var report: TransactionsReport?
    /// What `report` was made for: the menu can be a step ahead of it.
    @State private var shownBy = TransactionsBy.account
    @State private var range = (from: "", to: "")

    /// An entry, or a group's or the report's total.
    private struct Row: Identifiable {
        let id: String
        var line: TransactionLine?
        var total: (name: String, cents: Int64)?
    }

    var body: some View {
        content
            .textControlSize()
            .task(id: "\(model.revision) \(dates.id) \(by.rawValue) \(accountIds.sorted())") { reload() }
            .toolbar {
                DatesMenu(dates: dates)
                ToolbarItem { AccountsMenu(accounts: model.accounts, selected: $accountIds) }
                ToolbarItem { ChoicePicker(title: "Group by", selection: $by) }
                ReportOutput(ready: report?.groups.isEmpty == false, print: printReport, export: exportCsv)
            }
    }

    @ViewBuilder private var content: some View {
        if let report, report.groups.isEmpty {
            ContentUnavailableView("No Entries", systemImage: ReportPage.transactions.symbol, description: Text("Nothing for \(dates.choice.inSentence)."))
        } else if let report {
            Table(of: Row.self) {
                TableColumn("Date") { r in Text(r.line.map { Format.date($0.date) } ?? "").monospacedDigit() }.width(Col.reconcileDate)
                // A total's name goes in the first wide column.
                if shownBy != .account {
                    TableColumn("Account") { r in cell(r.line?.account ?? r.total?.name, bold: r.line == nil) }
                }
                if shownBy != .payee {
                    TableColumn("Payee") { r in cell(r.line?.payee ?? (shownBy == .account ? r.total?.name : nil), bold: r.line == nil) }
                }
                if shownBy != .category {
                    TableColumn("Category") { r in cell(r.line?.category) }
                }
                TableColumn("Memo") { r in cell(r.line?.memo) }
                TableColumn("Amount") { r in
                    ReportAmount(cents: r.line?.amountCents ?? r.total?.cents).fontWeight(r.line == nil ? .semibold : .regular)
                }
                .width(Col.reconcileAmount + 16)
                .alignment(.trailing)
            } rows: {
                ForEach(Array(report.groups.enumerated()), id: \.offset) { i, g in
                    Section(g.name) {
                        ForEach(rows(i, g)) { TableRow($0) }
                    }
                }
                TableRow(Row(id: "total", total: ("Total", report.totalCents)))
            }
            .id(shownBy)
        } else {
            Color.clear
        }
    }

    private func rows(_ i: Int, _ g: TransactionGroup) -> [Row] {
        g.lines.enumerated().map { Row(id: "\(i).\($0)", line: $1) } + [Row(id: "\(i)", total: ("Total \(g.name)", g.totalCents))]
    }

    private func cell(_ text: String?, bold: Bool = false) -> some View {
        Text(text ?? "").fontWeight(bold ? .semibold : .regular).lineLimit(1).help(text ?? "")
    }

    private func reload() {
        guard let file = model.file else { return }
        do {
            range = try dates.range(file)
            report = try file.transactionsReport(by: by, from: range.from, to: range.to, accounts: Array(accountIds))
            shownBy = by
            debugOutput(print: printReport, export: exportCsv)
        } catch {
            model.alert = AppModel.message(error)
        }
    }

    private var title: String { "Transactions \(shownBy.rawValue.replacingOccurrences(of: "By", with: "by"))" }

    private func printReport() {
        guard let report else { return }
        let skipped = [TransactionsBy.account, .payee, .category].firstIndex(of: shownBy)
        func texts(_ all: [String]) -> [String] { all.enumerated().filter { $0.offset != skipped }.map(\.element) }
        printTransactions(report, title: title, dates: dates.choice.titleEnd, subtitle: reportSubtitle(range, model.accounts, accountIds),
                          columns: texts(["Account", "Payee", "Category", "Memo"]), fileName: model.fileName) { texts([$0.account, $0.payee, $0.category, $0.memo]) }
    }

    private func exportCsv() {
        guard let report else { return }
        let rows = report.groups.flatMap { $0.lines.map { [$0.date, $0.account, $0.payee, $0.category, $0.memo, Format.money($0.amountCents)] } }
        saveCsv(name: title + " " + dates.choice.rawValue, rows: [["Date", "Account", "Payee", "Category", "Memo", "Amount"]] + rows, model: model)
    }
}

// MARK: - Summary

struct SummaryReportView: View {
    let model: AppModel
    private var dates = ReportDatesSetting("reports.summary.dates", start: .yearToDate)
    @AppStorage("reports.summary.by") private var by = SummaryBy.category
    @AppStorage("reports.summary.interval") private var interval = ReportInterval.total
    @State private var accountIds: Set<Int64> = []
    @State private var shown: ReportSheet?

    var body: some View {
        ReportSheetView(sheet: shown, page: .summary, nothing: "Nothing for \(dates.choice.inSentence).")
            .textControlSize()
            .task(id: "\(model.revision) \(dates.id) \(by.rawValue) \(interval.rawValue) \(accountIds.sorted())") { reload() }
            .toolbar {
                DatesMenu(dates: dates)
                ToolbarItem { AccountsMenu(accounts: model.accounts, selected: $accountIds) }
                ToolbarItem { ChoicePicker(title: "Rows", selection: $by) }
                ToolbarItem { ChoicePicker(title: "Columns", selection: $interval) }
                ReportOutput(ready: shown?.isReady == true, print: { shown?.print(model) }, export: { shown?.export(model) })
            }
    }

    private func reload() {
        guard let file = model.file else { return }
        do {
            let range = try dates.range(file)
            let table = try file.summaryReport(by: by, interval: interval, from: range.from, to: range.to, accounts: Array(accountIds))
            let periods = interval != .total
            shown = ReportSheet(table: table, headers: table.columns.map(\.label), nameHeader: by.name,
                                report: "\(by.name) Summary" + interval.titleEnd, titleEnd: dates.choice.titleEnd,
                                subtitle: reportSubtitle(range, model.accounts, accountIds),
                                landscape: periods, chart: periods ? ("Expenses", .bar) : nil)
            debugOutput(print: { shown?.print(model) }, export: { shown?.export(model) })
        } catch {
            model.alert = AppModel.message(error)
        }
    }
}

// MARK: - Comparison

/// No Dates menu: Compare sets both periods.
struct ComparisonReportView: View {
    let model: AppModel
    @AppStorage("reports.comparison.by") private var by = SummaryBy.category
    @AppStorage("reports.comparison.compare") private var compare = ReportCompare.monthToLastMonth
    @State private var accountIds: Set<Int64> = []
    @State private var shown: ReportSheet?

    var body: some View {
        ReportSheetView(sheet: shown, page: .comparison, nothing: "Nothing in either period.")
            .textControlSize()
            .task(id: "\(model.revision) \(by.rawValue) \(compare.rawValue) \(accountIds.sorted())") { reload() }
            .toolbar {
                ToolbarItem { ChoicePicker(title: "Compare", selection: $compare) }
                ToolbarItem { AccountsMenu(accounts: model.accounts, selected: $accountIds) }
                ToolbarItem { ChoicePicker(title: "Rows", selection: $by) }
                ReportOutput(ready: shown?.isReady == true, print: { shown?.print(model) }, export: { shown?.export(model) })
            }
    }

    private func reload() {
        guard let file = model.file else { return }
        do {
            let table = try file.comparisonReport(by: by, compare: compare, today: Format.todayIso(), accounts: Array(accountIds))
            shown = ReportSheet(table: table, headers: table.columns.map { "\(Format.date($0.from)) – \(Format.date($0.to))" }, nameHeader: by.name,
                                report: "\(by.name) Comparison", titleEnd: " · \(compare.rawValue)", changes: true,
                                subtitle: accountsLine(model.accounts, accountIds))
            debugOutput(print: { shown?.print(model) }, export: { shown?.export(model) })
        } catch {
            model.alert = AppModel.message(error)
        }
    }
}

// MARK: - Net Worth

struct NetWorthReportView: View {
    let model: AppModel
    private var dates = ReportDatesSetting("reports.netWorth.dates", start: .yearToDate)
    @AppStorage("reports.netWorth.interval") private var interval = ReportInterval.month
    @State private var accountIds: Set<Int64> = []
    @State private var shown: ReportSheet?

    var body: some View {
        ReportSheetView(sheet: shown, page: .netWorth, nothing: "Add an account to see your net worth.")
            .textControlSize()
            .task(id: "\(model.revision) \(dates.id) \(interval.rawValue) \(accountIds.sorted())") { reload() }
            .toolbar {
                DatesMenu(dates: dates)
                ToolbarItem { AccountsMenu(accounts: model.accounts, selected: $accountIds) }
                ToolbarItem { ChoicePicker(title: "Columns", selection: $interval, choices: [.month, .quarter, .year]) }
                ReportOutput(ready: shown?.isReady == true, print: { shown?.print(model) }, export: { shown?.export(model) })
            }
    }

    private func reload() {
        guard let file = model.file else { return }
        do {
            let range = try dates.range(file)
            let table = try file.netWorthReport(interval: interval, from: range.from, to: range.to, accounts: Array(accountIds))
            shown = ReportSheet(table: table, headers: table.columns.map { Format.date($0.to) }, nameHeader: "Account",
                                report: "Net Worth" + interval.titleEnd, titleEnd: dates.choice.titleEnd, balances: true,
                                subtitle: reportSubtitle(range, model.accounts, accountIds),
                                landscape: true, chart: table.columns.count > 1 ? ("Net Worth", .line) : nil)  // one point is no line
            debugOutput(print: { shown?.print(model) }, export: { shown?.export(model) })
        } catch {
            model.alert = AppModel.message(error)
        }
    }
}

extension ReportInterval {
    /// "Category Summary by Month"
    fileprivate var titleEnd: String { self == .total ? "" : " " + rawValue.replacingOccurrences(of: "By", with: "by") }
}

// MARK: - The table Summary, Comparison and Net Worth share

/// A loaded report with what its page, its printout and its CSV need around the core's rows.
private struct ReportSheet {
    enum Mark { case bar, line }
    let table: ReportTable
    /// One per column of the table.
    let headers: [String]
    let nameHeader: String
    /// "Category Summary by Month": the title without its dates, for the footer.
    let report: String
    var titleEnd = ""
    var changes = false
    var balances = false
    let subtitle: String
    var landscape = false
    var chart: (title: String, mark: Mark)?

    var isEmpty: Bool { table.rows.isEmpty }
    /// shortcut: 20 years of months at most, as every column is a real one in the table; a mistyped year would ask for thousands.
    var isTooWide: Bool { headers.count > 241 }
    var isReady: Bool { !isEmpty && !isTooWide }

    /// Every column's text but the name's, as printed.
    func texts(_ r: ReportTableRow) -> [String] {
        r.cents.map(Format.money) + (r.change.map { [Format.money($0.cents), $0.percent] } ?? [])
    }
    var allHeaders: [String] { headers + (changes ? ["Difference", "%"] : []) }

    @MainActor func print(_ model: AppModel) {
        printTable(report: report, title: report + titleEnd, subtitle: subtitle, landscape: landscape, columns: [nameHeader] + allHeaders,
                   rows: table.rows.map { (Int($0.depth), $0.name, $0.kind != .entry, texts($0)) }, fileName: model.fileName)
    }

    /// Subcategories by their full names ("Auto:Fuel"), and the percent as a plain number.
    @MainActor func export(_ model: AppModel) {
        let rows = table.rows.map { r in
            [r.fullName] + (r.kind == .heading ? allHeaders.map { _ in "" } : r.cents.map(Format.money))
                + (r.change.map { [Format.money($0.cents), $0.percent == "–" ? "" : $0.percent.replacingOccurrences(of: "%", with: "")] } ?? [])
        }
        saveCsv(name: (report + titleEnd).replacingOccurrences(of: " ·", with: ""), rows: [[nameHeader] + allHeaders] + rows, model: model)
    }
}

private struct ReportSheetView: View {
    let sheet: ReportSheet?
    let page: ReportPage
    let nothing: String
    @AppStorage(greenDepositsKey) private var greenDeposits = true

    private struct Row: Identifiable { let id: Int; let row: ReportTableRow }

    var body: some View {
        // Too wide first: the core sends such a table without rows.
        if let sheet, sheet.isTooWide {
            ContentUnavailableView("Too Many Columns", systemImage: page.symbol, description: Text("Choose fewer dates, or quarters or years as the columns."))
        } else if let sheet, sheet.isEmpty {
            ContentUnavailableView("No Entries", systemImage: page.symbol, description: Text(nothing))
        } else if let sheet {
            VStack(spacing: 0) {
                if let chart = sheet.chart {
                    ReportChart(title: chart.title, mark: chart.mark, labels: sheet.table.columns.map(\.label), cents: sheet.table.chartCents)
                    Divider()
                }
                table(sheet)
            }
        } else {
            Color.clear
        }
    }

    private func table(_ sheet: ReportSheet) -> some View {
        Table(sheet.table.rows.enumerated().map { Row(id: $0, row: $1) }) {
            TableColumn(sheet.nameHeader) { r in
                Text(r.row.name).fontWeight(weight(r)).lineLimit(1).help(r.row.fullName).padding(.leading, CGFloat(r.row.depth) * 16)
            }
            .width(min: 180, ideal: 240)
            TableColumnForEach(Array(sheet.headers.enumerated()), id: \.offset) { i, header in
                TableColumn(header) { r in
                    ReportAmount(cents: r.row.cents.isEmpty ? nil : r.row.cents[i], balance: sheet.balances).fontWeight(weight(r))
                }
                // A comparison's columns are headed by two dates.
                .width(sheet.changes ? 160 * TextSize.scale : Col.reconcileAmount + 16)
                .alignment(.trailing)
            }
            if sheet.changes {
                TableColumn("Difference") { r in
                    MoneyCell(r.row.change?.cents).monospacedDigit().fontWeight(weight(r)).foregroundStyle(color(r.row.change))
                }
                .width(Col.reconcileAmount + 16)
                .alignment(.trailing)
                TableColumn("%") { r in
                    Text(r.row.change?.percent ?? "").monospacedDigit().fontWeight(weight(r)).foregroundStyle(color(r.row.change))
                        .frame(maxWidth: .infinity, alignment: .trailing)
                }
                .width(Col.reconcileAmount)
                .alignment(.trailing)
            }
        }
        .id(sheet.report + sheet.headers.joined())  // new columns, new table
    }

    private func weight(_ r: Row) -> Font.Weight { r.row.kind == .entry ? .regular : .semibold }

    /// Green is good for the wallet: more income or less spending.
    private func color(_ c: ReportChange?) -> Color {
        guard let c, c.cents != 0 else { return .primary }
        return c.cents > 0 ? .green : .red
    }
}

/// One bar or point per column, in the Dashboard's colors: spending is orange, net worth the text color over a light fill.
private struct ReportChart: View {
    let title: String
    let mark: ReportSheet.Mark
    let labels: [String]
    let cents: [Int64]

    var body: some View {
        let scale = moneyScale(cents.map { Double($0) / 100 })
        let step = (cents.count + 11) / 12  // 12 labels at most
        VStack(alignment: .leading, spacing: 10) {
            Text(title).font(.headline)
            Chart(Array(zip(labels, cents)), id: \.0) { label, c in
                switch mark {
                case .bar:
                    BarMark(x: .value("Period", label), y: .value(title, Double(c) / 100)).foregroundStyle(.orange)
                case .line:
                    AreaMark(x: .value("Period", label), yStart: .value("Zero", 0), yEnd: .value(title, Double(c) / 100)).foregroundStyle(Color.primary.opacity(0.08))
                    LineMark(x: .value("Period", label), y: .value(title, Double(c) / 100)).foregroundStyle(Color.primary)
                }
            }
            .chartYScale(domain: scale.domain)
            .chartXAxis {
                AxisMarks { v in
                    AxisValueLabel { if let l = v.as(String.self), (labels.firstIndex(of: l) ?? 0) % step == 0 { Text(l) } }
                }
            }
            .chartYAxis { AxisMarks(position: .leading, values: scale.ticks) { v in AxisGridLine(); AxisValueLabel { if let d = v.as(Double.self) { Text(axisMoney(d)) } } } }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 12)
        .frame(height: 200)
    }
}

// MARK: - Print

private var printBody: NSFont { .systemFont(ofSize: 10) }
private var printBold: NSFont { .boldSystemFont(ofSize: 10) }

private func textWidth(_ s: String, _ font: NSFont) -> CGFloat { ceil((s as NSString).size(withAttributes: [.font: font]).width) }

/// The text, cut with an ellipsis where it is wider than `width`.
private func fitted(_ s: String, _ width: CGFloat, _ font: NSFont) -> String {
    if textWidth(s, font) <= width { return s }
    var low = 0, high = s.count  // the most characters that fit
    while low < high {
        let mid = (low + high + 1) / 2
        if textWidth(s.prefix(mid) + "…", font) <= width { low = mid } else { high = mid - 1 }
    }
    return s.prefix(low) + "…"
}

private func printLine(_ text: String, _ font: NSFont, indent: CGFloat = 0, left: [CGFloat] = [], right: [CGFloat] = []) -> NSAttributedString {
    let p = NSMutableParagraphStyle()
    p.firstLineHeadIndent = indent
    p.headIndent = indent
    p.tabStops = left.map { NSTextTab(textAlignment: .left, location: $0) } + right.map { NSTextTab(textAlignment: .right, location: $0) }
    p.lineBreakMode = .byTruncatingTail
    p.paragraphSpacing = 2
    return NSAttributedString(string: text, attributes: [.font: font, .paragraphStyle: p])
}

/// A group's name, its entries, "Total <group>"; at the end the total. `columns` are the ones between Date and Amount, and share the room.
@MainActor private func printTransactions(_ report: TransactionsReport, title: String, dates: String, subtitle: String, columns: [String], fileName: String,
                                          texts: @escaping (TransactionLine) -> [String]) {
    let amount = textWidth(Format.money(-(report.groups.flatMap { $0.lines.map { abs($0.amountCents) } + [abs($0.totalCents)] } + [abs(report.totalCents)]).max()!), printBold)
    runPrint(report: title, title: title + dates, fileName: fileName) { width in
        let indent: CGFloat = 14, gap: CGFloat = 8, first: CGFloat = indent + 62
        let room = (width - first - amount - gap) / CGFloat(columns.count)
        let tabs = columns.indices.map { first + CGFloat($0) * room }
        let rows = NSMutableAttributedString()
        func total(_ name: String, _ cents: Int64, _ indent: CGFloat) {
            rows.append(printLine("\(fitted(name, width - indent - amount - gap, printBold))\t\(Format.money(cents))\n", printBold, indent: indent, right: [width]))
        }
        for g in report.groups {
            rows.append(printLine(fitted(g.name, width, printBold) + "\n", printBold))
            for l in g.lines {
                let cells = [Format.date(l.date)] + texts(l).map { fitted($0.replacingOccurrences(of: "\n", with: " "), room - gap, printBody) } + [Format.money(l.amountCents)]
                rows.append(printLine(cells.joined(separator: "\t") + "\n", printBody, indent: indent, left: tabs, right: [width]))
            }
            total("Total \(g.name)", g.totalCents, indent)
        }
        total("Total", report.totalCents, 0)
        let headings = printLine((["Date"] + columns + ["Amount"]).joined(separator: "\t"), printBold, indent: indent, left: tabs, right: [width])
        return [(printHeader(title + dates, subtitle, headings), rows)]
    }
}

/// A name and right-aligned columns. Columns that don't fit the paper go on the next pages, with the names repeated.
@MainActor private func printTable(report: String, title: String, subtitle: String, landscape: Bool, columns: [String],
                                   rows: [(depth: Int, name: String, bold: Bool, cells: [String])], fileName: String) {
    let step: CGFloat = 14, gap: CGFloat = 12
    let widest = rows.map { CGFloat($0.depth) * step + textWidth($0.name, $0.bold ? printBold : printBody) }.max() ?? 0
    let wanted = min(max(widest, textWidth(columns[0], printBold)), 200)
    let count = columns.count - 1
    let widths = (0..<count).map { i in gap + max(textWidth(columns[i + 1], printBold), rows.map { $0.cells.isEmpty ? 0 : textWidth($0.cells[i], printBold) }.max() ?? 0) }
    runPrint(report: report, title: title, fileName: fileName, landscape: landscape) { width in
        // One page, if the names can make room: the columns end at the right edge. Else equal columns fill each page, and
        // the last page's keep the same places.
        let room = width - widths.reduce(0, +), onePage = room >= min(wanted, 120)
        let names = onePage ? min(wanted, room) : wanted
        let perPage = onePage ? count : max(Int((width - names) / widths.max()!), 1)
        return stride(from: 0, to: count, by: perPage).map { start in
            let shown = start..<min(start + perPage, count)
            let ends = shown.map { i in onePage ? width - widths[(i + 1)...].reduce(0, +) : names + CGFloat(i - start + 1) * (width - names) / CGFloat(perPage) }
            let out = NSMutableAttributedString()
            for r in rows {
                let font = r.bold ? printBold : printBody, indent = CGFloat(r.depth) * step
                let cells = r.cells.isEmpty ? [] : r.cells[shown]
                out.append(printLine(([fitted(r.name, names - indent, font)] + cells).joined(separator: "\t") + "\n", font, indent: indent, right: ends))
            }
            let headings = printLine(([columns[0]] + columns[(shown.lowerBound + 1)...shown.upperBound]).joined(separator: "\t"), printBold, right: ends)
            return (printHeader(title, subtitle, headings), out)
        }
    }
}
