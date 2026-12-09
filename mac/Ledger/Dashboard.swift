import AppKit
import Charts
import SwiftUI
import UniformTypeIdentifiers

// The Dashboard page: six cards in a two-column grid, as in the "Ledger Dashboard Home" design (approved by Chris,
// 2026-12-05). Bespoke parts he approved the same day: the card surface (quinary fill, 12 pt continuous corners, no
// outline) and the tinted capsules (system colour on a 15% wash of it). The figures come from core/src/dashboard.rs.

/// The sidebar tag of the Dashboard row; account ids start at 1.
let dashboardTag: Int64 = 0

enum DashCard: String, CaseIterable, Identifiable {
    case category, income, netWorth, payees, recent, uncategorized
    var id: String { rawValue }

    var title: String {
        switch self {
        case .category: "Spending by Category"
        case .income: "Income & Expense"
        case .netWorth: "Net Worth"
        case .payees: "Top Spending Payees"
        case .recent: "Recent Transactions"
        case .uncategorized: "Uncategorized Transactions"
        }
    }
    var defaultPeriod: Period { self == .recent ? .last90Days : .last12Months }

    /// The zero state: symbol, title, message, and the header's summary.
    var empty: (symbol: String, title: String, message: String, summary: String) {
        switch self {
        case .category: ("chart.pie", "No spending yet", "Categorized expenses in this period appear here.", "Total: $0.00")
        case .income: ("chart.bar", "No income or expenses", "Try a longer time period, or add a transaction.", "No activity")
        case .netWorth: ("chart.xyaxis.line", "No balances to chart", "Add an account to start tracking your net worth.", "No accounts")
        case .payees: ("cart", "No payees yet", "The payees you spend the most with appear here.", "$0.00 of $0.00")
        case .recent: ("list.bullet.rectangle", "No transactions found", "Try changing the time period at the top of this card.", "None")
        case .uncategorized: ("checkmark.circle", "All caught up", "Every transaction in this period has a category.", "No transactions")
        }
    }

    /// Where the card's accounts are kept: in the file, since account ids belong to it.
    var accountsKey: String { "dashboard.accounts.\(rawValue)" }

    static let orderKey = "dashboard.order"
    static let hiddenKey = "dashboard.hidden"
    /// "a,b,c" → cards in that order, with any missing ones added at the end.
    static func ordered(_ s: String) -> [DashCard] {
        let listed = s.split(separator: ",").compactMap { DashCard(rawValue: String($0)) }
        return listed + allCases.filter { !listed.contains($0) }
    }
}

enum Period: String, CaseIterable, Identifiable {
    case monthToDate = "Month to Date", quarterToDate = "Quarter to Date", yearToDate = "Year to Date"
    case lastMonth = "Last Month", lastQuarter = "Last Quarter", lastYear = "Last Year"
    case last7Days = "Last 7 Days", last14Days = "Last 14 Days", last30Days = "Last 30 Days"
    case last60Days = "Last 60 Days", last90Days = "Last 90 Days", last6Months = "Last 6 Months", last12Months = "Last 12 Months"
    var id: String { rawValue }

    /// First and last day, inclusive.
    func range(today: Date = Date()) -> (Date, Date) {
        let c = Format.calendar
        let day = c.startOfDay(for: today)
        func start(_ unit: Calendar.Component) -> Date { c.dateInterval(of: unit, for: day)!.start }
        func previous(_ unit: Calendar.Component) -> (Date, Date) {
            // Foundation ignores adding a .quarter, so a quarter back is three months back.
            let before = unit == .quarter ? c.date(byAdding: .month, value: -3, to: day)! : c.date(byAdding: unit, value: -1, to: day)!
            let i = c.dateInterval(of: unit, for: before)!
            return (i.start, c.date(byAdding: .day, value: -1, to: i.end)!)
        }
        func back(_ n: Int, _ unit: Calendar.Component) -> (Date, Date) {
            (c.date(byAdding: .day, value: 1, to: c.date(byAdding: unit, value: -n, to: day)!)!, day)
        }
        switch self {
        case .monthToDate: return (start(.month), day)
        case .quarterToDate: return (start(.quarter), day)
        case .yearToDate: return (start(.year), day)
        case .lastMonth: return previous(.month)
        case .lastQuarter: return previous(.quarter)
        case .lastYear: return previous(.year)
        case .last7Days: return back(7, .day)
        case .last14Days: return back(14, .day)
        case .last30Days: return back(30, .day)
        case .last60Days: return back(60, .day)
        case .last90Days: return back(90, .day)
        case .last6Months: return back(6, .month)
        case .last12Months: return back(12, .month)
        }
    }

    /// Income & Expense's bars (Chris, 2026-12-06): weekly for periods under 3 months (13–14 bars at most), else monthly. Last N Days rounds out to whole weeks
    /// back from today, so no bar is short; Last 6 and 12 Months are whole months ending last month, so none is empty.
    func barRange(today: Date = Date()) -> (from: Date, to: Date, weekly: Bool) {
        let c = Format.calendar
        let day = c.startOfDay(for: today)
        func days(_ n: Int) -> (Date, Date, Bool) { (c.date(byAdding: .day, value: 1 - 7 * ((n + 6) / 7), to: day)!, day, true) }
        func months(_ n: Int) -> (Date, Date, Bool) {
            let thisMonth = c.dateInterval(of: .month, for: day)!.start
            return (c.date(byAdding: .month, value: -n, to: thisMonth)!, c.date(byAdding: .day, value: -1, to: thisMonth)!, false)
        }
        switch self {
        case .last7Days: return days(7)
        case .last14Days: return days(14)
        case .last30Days: return days(30)
        case .last60Days: return days(60)
        case .last90Days: return days(90)
        case .last6Months: return months(6)
        case .last12Months: return months(12)
        default:
            let (from, to) = range(today: today)
            return (from, to, c.dateComponents([.day], from: from, to: to).day! < 92)
        }
    }
}

/// The core's YYYY-MM-DD for a day, and back.
private func iso(_ d: Date) -> String {
    let c = Format.calendar.dateComponents([.year, .month, .day], from: d)
    return String(format: "%04d-%02d-%02d", c.year!, c.month!, c.day!)
}
private func day(_ s: String) -> Date {
    let p = s.split(separator: "-").compactMap { Int($0) }
    return Format.calendar.date(from: DateComponents(year: p[0], month: p[1], day: p[2])) ?? Date()
}

/// "$1,234.56", "−$12.00": the design's money, built on the core's number text.
func dollars(_ cents: Int64, sign: Bool = false) -> String {
    (cents < 0 ? "−" : sign && cents > 0 ? "+" : "") + "$" + Format.money(abs(cents))
}

private let shortDate: DateFormatter = {
    let f = DateFormatter()
    f.locale = Locale(identifier: "en_US")
    f.setLocalizedDateFormatFromTemplate("MMM d")
    return f
}()

// MARK: - Page

struct DashboardView: View {
    let model: AppModel
    @AppStorage(DashCard.orderKey) private var order = ""
    @AppStorage(DashCard.hiddenKey) private var hidden = ""
    @State private var customizing = false

    private var cards: [DashCard] {
        let off = Set(hidden.split(separator: ",").map(String.init))
        return DashCard.ordered(order).filter { !off.contains($0.rawValue) }
    }

    var body: some View {
        Group {
            if cards.isEmpty {
                ContentUnavailableView {
                    Label("No Cards Shown", systemImage: "square.grid.2x2")
                } description: {
                    Text("Choose the cards to show on the dashboard.")
                } actions: {
                    Button("Customize Dashboard…") { customizing = true }
                }
            } else {
                ScrollView {
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 400), spacing: 16)], spacing: 16) {
                        ForEach(cards) { c in
                            DashboardCard(model: model, card: c) {
                                hidden = (hidden.split(separator: ",").map(String.init) + [c.rawValue]).joined(separator: ",")
                            }
                        }
                    }
                    .padding(.horizontal, 20)
                    .padding(.top, 20)  // same as the sides, like Lumenor (Chris, 2026-12-06)
                    .padding(.bottom, 20)
                }
            }
        }
        .toolbar {
            ToolbarItem {
                Button { customizing = true } label: { Label("Customize Dashboard", systemImage: "slider.horizontal.3") }
                    .help("Customize Dashboard")
            }
        }
        .sheet(isPresented: $customizing) { CustomizeDashboardSheet(order: $order, hidden: $hidden).textControlSize() }
    }
}

/// Toolbar > Customize Dashboard: drag to reorder, a switch to show or hide each card.
private struct CustomizeDashboardSheet: View {
    @Binding var order: String
    @Binding var hidden: String
    @Environment(\.dismiss) private var dismiss
    @State private var items: [Item] = []
    struct Item: Identifiable { let card: DashCard; var shown: Bool; var id: String { card.rawValue } }

    var body: some View {
        // A List, not FormSheet's grouped Form: rows in a Form can't be dragged on macOS. Title and footer as FormSheet's.
        VStack(alignment: .leading, spacing: 0) {
            Text("Customize Dashboard").font(.title3.weight(.semibold)).padding(20)
            List {
                ForEach($items) { $i in
                    HStack {
                        Image(systemName: "line.3.horizontal").foregroundStyle(.tertiary).accessibilityHidden(true)
                        Text(i.card.title)
                        Spacer()
                        Toggle(i.card.title, isOn: $i.shown).toggleStyle(.switch).labelsHidden().controlSize(.small)
                    }
                }
                .onMove { items.move(fromOffsets: $0, toOffset: $1) }
            }
            .listStyle(.inset)
            .alternatingRowBackgrounds()
            .frame(height: 196)  // six rows with small switches, no empty stripe below
            .padding(.horizontal, 20)
            Text("Drag the cards to change their order.").font(.callout).foregroundStyle(.secondary).padding(20)
            Divider()
            SheetFooter(main: "Save", action: {
                order = items.map(\.id).joined(separator: ",")
                hidden = items.filter { !$0.shown }.map(\.id).joined(separator: ",")
                dismiss()
            }) { EmptyView() }
        }
        .frame(width: 480)
        .onAppear {
            let off = Set(hidden.split(separator: ",").map(String.init))
            items = DashCard.ordered(order).map { Item(card: $0, shown: !off.contains($0.rawValue)) }
        }
    }
}

// MARK: - Card

/// What a card shows, loaded from the core for its period and accounts.
private enum CardData {
    case category([CategorySpend])
    case income([MonthFlow], weekly: Bool)
    case netWorth([BalancePoint])
    case payees([PayeeSpend], total: Int64)
    case transactions([DashTxn])

    var isEmpty: Bool {
        switch self {
        case .category(let r): r.isEmpty
        case .income(let r, _): r.allSatisfy { $0.incomeCents == 0 && $0.expenseCents == 0 }
        case .netWorth(let r): r.isEmpty
        case .payees(let r, _): r.isEmpty
        case .transactions(let r): r.isEmpty
        }
    }
}

private struct DashboardCard: View {
    let model: AppModel
    let card: DashCard
    let hide: () -> Void
    @AppStorage private var period: Period
    @State private var data: CardData?
    @State private var error: String?
    @State private var customizing = false

    init(model: AppModel, card: DashCard, hide: @escaping () -> Void) {
        self.model = model
        self.card = card
        self.hide = hide
        _period = AppStorage(wrappedValue: card.defaultPeriod, "dashboard.period.\(card.rawValue)")
    }

    /// The accounts this card follows; empty = all. Customize Card saves through the model, so a new list comes with a new revision.
    private func accounts(_ file: LedgerFile) throws -> [Int64] {
        try file.setting(key: card.accountsKey)?.split(separator: ",").compactMap { Int64($0) } ?? []
    }

    private var empty: Bool { data?.isEmpty ?? true }

    var body: some View {
        VStack(spacing: 0) {
            header
            Divider()
            Group {
                if let error {
                    ContentUnavailableView("Couldn’t Load", systemImage: "exclamationmark.triangle", description: Text(error))
                } else if let data, !data.isEmpty {
                    content(data)
                } else if data != nil {
                    ContentUnavailableView {
                        Label(card.empty.title, systemImage: card.empty.symbol)
                    } description: {
                        Text(card.empty.message)
                    } actions: {
                        if card == .netWorth { Button("Add Account…") { model.creatingAccount = true } }
                    }
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .frame(height: 304)
        .background(.quinary, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        .task(id: "\(model.revision) \(period.rawValue)") { load() }
        .sheet(isPresented: $customizing) { CustomizeCardSheet(model: model, card: card).textControlSize() }
    }

    private var header: some View {
        HStack(alignment: .top, spacing: 8) {
            VStack(alignment: .leading, spacing: 6) {
                Text(card.title).font(.headline)
                HStack(spacing: 8) {
                    Text(summary).font(.subheadline).foregroundStyle(.secondary).monospacedDigit()
                    Divider().frame(height: 14)
                    Picker("Period", selection: $period) {
                        ForEach(Period.allCases) { Text($0.rawValue).tag($0) }
                    }
                    .pickerStyle(.menu)
                    .labelsHidden()
                    .fixedSize()
                    .controlSize(.small)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            Menu {
                Button("Export as CSV…", action: exportCsv).disabled(empty)
                Divider()
                Button("Customize Card…") { customizing = true }
                Button("Hide Card", action: hide)
            } label: {
                Image(systemName: "ellipsis.circle")
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .fixedSize()
            .foregroundStyle(.secondary)
            .accessibilityLabel("\(card.title) options")
            .help("Options")
        }
        .padding(EdgeInsets(top: 12, leading: 16, bottom: 10, trailing: 10))
    }

    private var summary: String {
        guard let data, !data.isEmpty else { return card.empty.summary }
        switch data {
        case .category(let r): return "Total: \(dollars(r.reduce(0) { $0 + $1.cents }))"
        case .income(let r, _): return "Net: \(dollars(r.reduce(0) { $0 + $1.incomeCents - $1.expenseCents }, sign: true))"
        case .netWorth(let r):
            let change = (r.last.map { $0.assetsCents + $0.liabilitiesCents } ?? 0) - (r.first.map { $0.assetsCents + $0.liabilitiesCents } ?? 0)
            return change < 0 ? "Down \(dollars(-change))" : "Up \(dollars(change))"
        case .payees(let r, let total): return "\(dollars(r.reduce(0) { $0 + $1.cents })) of \(dollars(total))"
        case .transactions(let r): return r.count == 1 ? "1 Transaction" : "\(r.count) Transactions"
        }
    }

    private func load() {
        guard let file = model.file else { data = nil; return }
        let (from, to) = period.range()
        let f = iso(from), t = iso(to)
        do {
            let a = try accounts(file)
            switch card {
            case .category: data = .category(try file.spendingByCategory(from: f, to: t, accounts: a))
            case .income:
                let (bf, bt, weekly) = period.barRange()
                data = .income(weekly ? try file.incomeExpenseByWeek(from: iso(bf), to: iso(bt), accounts: a)
                                      : try file.incomeExpenseByMonth(from: iso(bf), to: iso(bt), accounts: a), weekly: weekly)
            case .netWorth:
                // All Accounts adds up the open accounts, as the sidebar's Net Worth row does: closed ones never count (N6).
                let shown = a.isEmpty ? model.accounts.filter { !$0.closed } : model.accounts.filter { a.contains($0.id) }
                data = .netWorth(shown.isEmpty ? [] : try file.balanceHistory(dates: chartDays(from, to).map(iso), accounts: shown.map(\.id)))
            case .payees:
                let total = try file.spendingByCategory(from: f, to: t, accounts: a).reduce(0) { $0 + $1.cents }
                data = .payees(try file.topPayees(from: f, to: t, accounts: a, limit: 10), total: total)
            case .recent: data = .transactions(try file.dashboardTransactions(from: f, to: t, accounts: a, uncategorizedOnly: false))
            case .uncategorized: data = .transactions(try file.dashboardTransactions(from: f, to: t, accounts: a, uncategorizedOnly: true))
            }
            error = nil
        } catch {
            self.error = AppModel.message(error)
        }
    }

    /// Net worth points: each day for a month or less, else the end of each month, and today.
    private func chartDays(_ from: Date, _ to: Date) -> [Date] {
        let c = Format.calendar
        var out: [Date] = []
        if c.dateComponents([.day], from: from, to: to).day! <= 31 {
            var d = from
            while d <= to { out.append(d); d = c.date(byAdding: .day, value: 1, to: d)! }
        } else {
            var d = c.date(byAdding: .day, value: -1, to: c.dateInterval(of: .month, for: from)!.end)!
            while d < to { out.append(d); d = c.date(byAdding: .day, value: -1, to: c.dateInterval(of: .month, for: c.date(byAdding: .day, value: 1, to: d)!)!.end)! }
            out.append(to)
        }
        return out
    }

    @ViewBuilder
    private func content(_ data: CardData) -> some View {
        switch data {
        case .category(let r): CategoryBody(rows: r)
        case .income(let r, let weekly): IncomeBody(months: r, weekly: weekly)
        case .netWorth(let r): NetWorthBody(points: r)
        case .payees(let r, _): PayeesBody(rows: r)
        case .transactions(let r): TransactionsBody(model: model, rows: r, uncategorized: card == .uncategorized)
        }
    }

    // MARK: Export

    private func exportCsv() {
        guard let data else { return }
        let rows: [[String]]
        switch data {
        case .category(let r): rows = [["Category", "Count", "Value"]] + r.map { [$0.name, "\($0.count)", Format.money($0.cents)] }
        case .income(let r, let weekly): rows = [[weekly ? "Week" : "Month", "Income", "Expense"]] + r.map { [weekly ? $0.month : String($0.month.prefix(7)), Format.money($0.incomeCents), Format.money($0.expenseCents)] }
        case .netWorth(let r): rows = [["Date", "Assets", "Liabilities", "Net Worth"]] + r.map { [$0.date, Format.money($0.assetsCents), Format.money($0.liabilitiesCents), Format.money($0.assetsCents + $0.liabilitiesCents)] }
        case .payees(let r, _): rows = [["Payee", "Spending"]] + r.map { [$0.payee, Format.money($0.cents)] }
        case .transactions(let r): rows = [["Date", "Payee", "Account", "Category", "Amount"]] + r.map { [$0.date, $0.payee, $0.accountName, $0.category, Format.money($0.amountCents)] }
        }
        let panel = NSSavePanel()
        panel.title = "Export as CSV"
        panel.nameFieldStringValue = card.title
        panel.allowedContentTypes = [.commaSeparatedText]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do { try writeCsv(path: url.path, rows: rows) } catch { model.alert = AppModel.message(error) }
    }
}

/// Options > Customize Card…: which accounts the card follows.
private struct CustomizeCardSheet: View {
    let model: AppModel
    let card: DashCard
    @Environment(\.dismiss) private var dismiss
    @State private var all = true
    @State private var picked: Set<Int64> = []
    @State private var error: String?

    var body: some View {
        FormSheet(title: "Customize \(card.title)", error: error, main: "Save", disabled: !all && picked.isEmpty, action: {
            let value = all ? nil : picked.sorted().map(String.init).joined(separator: ",")
            error = model.tried { try $0.setSetting(key: card.accountsKey, value: value) }
            if error == nil { dismiss() }
        }) {
            Section {
                Toggle("All Accounts", isOn: $all)
            }
            if !all {
                Section("Accounts") {
                    ForEach(model.accounts, id: \.id) { a in
                        Toggle(a.closed ? "\(a.name) (closed)" : a.name, isOn: Binding(
                            get: { picked.contains(a.id) },
                            set: { if $0 { picked.insert(a.id) } else { picked.remove(a.id) } }))
                    }
                }
            }
        }
        .toggleStyle(.checkbox)
        .onAppear {
            do {
                let ids = try model.file?.setting(key: card.accountsKey)?.split(separator: ",").compactMap { Int64($0) } ?? []
                all = ids.isEmpty
                picked = Set(ids)
            } catch {
                self.error = AppModel.message(error)
            }
        }
    }
}

// MARK: - Bodies

/// A system colour as text on a 15% wash of itself (Chris, 2026-12-05). Yellow text is darkened in light mode, where
/// system yellow on its own wash was hard to read (Chris, 2026-12-05).
private struct Tinted: View {
    let text: String
    let color: Color
    var width: CGFloat?
    @Environment(\.colorScheme) private var scheme
    private var textColor: Color { color == .yellow && scheme == .light ? color.mix(with: .black, by: 0.4) : color }

    var body: some View {
        Text(text)
            .font(.callout.weight(.medium))
            .monospacedDigit()
            .foregroundStyle(textColor)
            .padding(.horizontal, 6)
            .padding(.vertical, 2)
            .frame(minWidth: width)
            .background(color.opacity(0.15), in: Capsule())
    }
}

private struct CategoryBody: View {
    let rows: [CategorySpend]
    private static let colors: [Color] = [.blue, .yellow, .purple, .green, .orange, .teal, .pink]

    /// The seven largest, then "Other" in grey. Told apart by position, as a category may be named Other too.
    private var slices: [(id: Int, name: String, count: Int64, cents: Int64, color: Color)] {
        var out = rows.prefix(7).enumerated().map { (id: $0, name: $1.name, count: $1.count, cents: $1.cents, color: Self.colors[$0]) }
        let rest = rows.dropFirst(7)
        if !rest.isEmpty {
            out.append((id: 7, name: "Other", count: rest.reduce(0) { $0 + $1.count }, cents: rest.reduce(0) { $0 + $1.cents }, color: Color(nsColor: .systemGray)))
        }
        return out
    }

    var body: some View {
        let s = slices
        let total = max(s.reduce(0) { $0 + $1.cents }, 1)
        HStack(alignment: .center, spacing: 20) {
            Chart(s, id: \.id) {
                SectorMark(angle: .value("Value", $0.cents), innerRadius: .ratio(0.62), angularInset: 1)
                    .foregroundStyle($0.color)
            }
            .chartLegend(.hidden)
            .chartBackground { _ in
                VStack(spacing: 0) {
                    Text(compact(total)).font(.headline).monospacedDigit()
                    Text("spent").font(.caption).foregroundStyle(.secondary)
                }
            }
            .frame(width: 140, height: 140)
            .accessibilityLabel("Donut chart of spending by category")

            Grid(alignment: .trailing, horizontalSpacing: 10, verticalSpacing: 4) {
                GridRow {
                    Text("Category").gridColumnAlignment(.leading)
                    Text("Count"); Text("Value"); Text("Percent")
                }
                .font(.caption)
                .foregroundStyle(.secondary)
                Divider()
                ForEach(s, id: \.id) { r in
                    GridRow {
                        HStack(spacing: 8) {
                            Circle().fill(r.color).frame(width: 10, height: 10).accessibilityHidden(true)
                            Text(r.name).lineLimit(1).truncationMode(.tail).help(r.name)
                        }
                        // Figures never truncate; a long name does instead.
                        Text("\(r.count)").foregroundStyle(.secondary).fixedSize()
                        Text(dollars(r.cents)).fixedSize()
                        Tinted(text: String(format: "%.2f%%", Double(r.cents) * 100 / Double(total)), color: r.color, width: 56).fixedSize()
                    }
                    .monospacedDigit()
                }
            }
            .font(.callout)
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 12)
    }

    /// "$47.2K" for the middle of the donut.
    private func compact(_ cents: Int64) -> String {
        let d = Double(cents) / 100
        return d >= 1_000_000 ? String(format: "$%.1fM", d / 1_000_000) : d >= 1000 ? String(format: "$%.1fK", d / 1000) : String(format: "$%.0f", d)
    }
}

/// A legend entry in a chart card's footer: a colour bar, a caption, and the figure.
private struct FooterFigure: View {
    let title: String
    let cents: Int64
    let color: Color?

    var body: some View {
        HStack(spacing: 8) {
            if let color { Capsule().fill(color).frame(width: 3).accessibilityHidden(true) }
            VStack(alignment: .leading, spacing: 1) {
                Text(title).font(.caption).foregroundStyle(.secondary)
                Text(dollars(cents)).font(.callout).monospacedDigit()
            }
        }
        .fixedSize()
    }
}

private struct IncomeBody: View {
    let months: [MonthFlow]
    /// Each bar is a week, labeled by its first day ("Oct 11"); every other label when there are more than 7.
    var weekly = false
    /// The bar under the pointer, which shows its amounts (Chris, 2026-12-07).
    @State private var hoverWeek: String?
    @State private var hoverMonth: Date?

    var body: some View {
        let income = months.reduce(0) { $0 + $1.incomeCents }, expense = months.reduce(0) { $0 + $1.expenseCents }
        let scale = moneyScale(months.flatMap { [Double($0.incomeCents) / 100, Double($0.expenseCents) / 100] })
        VStack(spacing: 10) {
            Group {
                if weekly {
                    let labels = months.map { shortDate.string(from: day($0.month)) }
                    let step = labels.count > 7 ? 2 : 1
                    Chart(Array(zip(labels, months)), id: \.0) { label, m in
                        BarMark(x: .value("Week", label), y: .value("Amount", Double(m.incomeCents) / 100))
                            .foregroundStyle(by: .value("Kind", "Income"))
                            .position(by: .value("Kind", "Income"))
                        BarMark(x: .value("Week", label), y: .value("Amount", Double(m.expenseCents) / 100))
                            .foregroundStyle(by: .value("Kind", "Expense"))
                            .position(by: .value("Kind", "Expense"))
                        if label == hoverWeek {
                            RuleMark(x: .value("Week", label)).foregroundStyle(.quaternary)
                                .annotation(position: .top, spacing: 0, overflowResolution: .init(x: .fit(to: .chart), y: .disabled)) {
                                    HoverAmounts(title: "Week of \(label)", flow: m)
                                }
                        }
                    }
                    .chartXSelection(value: $hoverWeek)
                    .chartXAxis {
                        AxisMarks { v in
                            AxisValueLabel { if let l = v.as(String.self), (labels.firstIndex(of: l) ?? 0) % step == 0 { Text(l) } }
                        }
                    }
                } else {
                    Chart(months, id: \.month) { m in
                        BarMark(x: .value("Month", day(m.month), unit: .month), y: .value("Amount", Double(m.incomeCents) / 100))
                            .foregroundStyle(by: .value("Kind", "Income"))
                            .position(by: .value("Kind", "Income"))
                        BarMark(x: .value("Month", day(m.month), unit: .month), y: .value("Amount", Double(m.expenseCents) / 100))
                            .foregroundStyle(by: .value("Kind", "Expense"))
                            .position(by: .value("Kind", "Expense"))
                        if let h = hoverMonth, Calendar.current.isDate(h, equalTo: day(m.month), toGranularity: .month) {
                            RuleMark(x: .value("Month", day(m.month), unit: .month)).foregroundStyle(.quaternary)
                                .annotation(position: .top, spacing: 0, overflowResolution: .init(x: .fit(to: .chart), y: .disabled)) {
                                    HoverAmounts(title: day(m.month).formatted(.dateTime.month(.wide).year()), flow: m)
                                }
                        }
                    }
                    .chartXSelection(value: $hoverMonth)
                    .chartXAxis { AxisMarks(values: .stride(by: .month)) { _ in AxisValueLabel(format: .dateTime.month(.abbreviated), centered: true) } }
                }
            }
            .chartForegroundStyleScale(["Income": Color.blue, "Expense": Color.orange])
            .chartLegend(.hidden)
            .chartYScale(domain: scale.domain)
            .chartYAxis { AxisMarks(position: .leading, values: scale.ticks) { v in AxisGridLine(); AxisValueLabel { if let d = v.as(Double.self) { Text(axisMoney(d)) } } } }
            HStack(alignment: .bottom, spacing: 16) {
                FooterFigure(title: "Total Income", cents: income, color: .blue)
                FooterFigure(title: "Total Expense", cents: -expense, color: .orange)
                Spacer()
                VStack(alignment: .trailing, spacing: 1) {
                    Text("Net Income").font(.caption).foregroundStyle(.secondary)
                    Text(dollars(income - expense)).font(.callout).monospacedDigit().foregroundStyle(.green)
                }
            }
            .frame(height: 30)
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 12)
    }
}

/// A bar's amounts while the pointer is over it, signed as in the card's footer.
private struct HoverAmounts: View {
    let title: String
    let flow: MonthFlow

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(title).foregroundStyle(.secondary)
            Text("Income \(dollars(flow.incomeCents))")
            Text("Expense \(dollars(-flow.expenseCents))")
        }
        .font(.caption)
        .monospacedDigit()
        .padding(6)
        .background(.regularMaterial, in: .rect(cornerRadius: 6))
    }
}

/// The bar chart's money axis: steps of 1, 2 or 5 × 10ⁿ from $0. A small negative bar gets just the room it needs below $0,
/// not a whole step with a "−$5K" label (Chris, 2026-12-06).
private func moneyScale(_ values: [Double]) -> (domain: ClosedRange<Double>, ticks: [Double]) {
    let hi = max(values.max() ?? 0, 0), lo = min(values.min() ?? 0, 0)
    let raw = max(hi - lo, 100) / 4, p = pow(10, floor(log10(raw)))
    let step = [1.0, 2, 5, 10].map { $0 * p }.first { $0 >= raw } ?? 10 * p
    let top = max((hi / step).rounded(.up), 1) * step
    let bottom = -lo >= step / 2 ? (lo / step).rounded(.down) * step : lo * 1.2
    return (bottom...top, Array(stride(from: (bottom / step).rounded(.up) * step, through: top, by: step)))
}

/// "$6K", "−$2K" on a chart's money axis.
private func axisMoney(_ d: Double) -> String {
    let a = abs(d), sign = d < 0 ? "−" : ""
    return a >= 1000 ? "\(sign)$\(String(format: a.truncatingRemainder(dividingBy: 1000) == 0 ? "%.0f" : "%.1f", a / 1000))K" : "\(sign)$\(Int(a))"
}

private struct NetWorthBody: View {
    let points: [BalancePoint]

    var body: some View {
        let last = points.last
        VStack(spacing: 10) {
            Chart(points, id: \.date) { p in
                AreaMark(x: .value("Date", day(p.date)), yStart: .value("Zero", 0), yEnd: .value("Net Worth", Double(p.assetsCents + p.liabilitiesCents) / 100))
                    .foregroundStyle(Color.primary.opacity(0.08))
                LineMark(x: .value("Date", day(p.date)), y: .value("Amount", Double(p.assetsCents) / 100))
                    .foregroundStyle(by: .value("Series", "Assets"))
                LineMark(x: .value("Date", day(p.date)), y: .value("Amount", Double(p.liabilitiesCents) / 100))
                    .foregroundStyle(by: .value("Series", "Liabilities"))
                LineMark(x: .value("Date", day(p.date)), y: .value("Amount", Double(p.assetsCents + p.liabilitiesCents) / 100))
                    .foregroundStyle(by: .value("Series", "Net Worth"))
            }
            .chartForegroundStyleScale(["Assets": Color.green, "Liabilities": Color.red, "Net Worth": Color.primary])
            .chartLegend(.hidden)
            .chartXAxis { AxisMarks(values: .automatic(desiredCount: 12)) { _ in AxisValueLabel(format: .dateTime.month(.abbreviated)) } }
            .chartYAxis { AxisMarks(position: .leading) { v in AxisGridLine(); AxisValueLabel { if let d = v.as(Double.self) { Text(axisMoney(d)) } } } }
            HStack(alignment: .bottom, spacing: 16) {
                FooterFigure(title: "Net Worth (Today)", cents: (last?.assetsCents ?? 0) + (last?.liabilitiesCents ?? 0), color: .primary)
                Spacer()
                FooterFigure(title: "Assets", cents: last?.assetsCents ?? 0, color: .green)
                FooterFigure(title: "Liabilities", cents: last?.liabilitiesCents ?? 0, color: .red)
            }
            .frame(height: 30)
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 12)
    }
}

private struct PayeesBody: View {
    let rows: [PayeeSpend]

    var body: some View {
        let top = Double(rows.first?.cents ?? 1)
        ScrollView {
            Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 6) {
                ForEach(rows, id: \.payee) { r in
                    GridRow {
                        Text(r.payee).lineLimit(1).truncationMode(.tail).help(r.payee)
                        ProgressView(value: Double(r.cents), total: top).progressViewStyle(.linear)
                        Text(dollars(r.cents)).monospacedDigit().gridColumnAlignment(.trailing)
                    }
                }
            }
            .font(.callout)
            .padding(.horizontal, 16)
            .padding(.vertical, 12)
        }
    }
}

private struct TransactionsBody: View {
    let model: AppModel
    let rows: [DashTxn]
    let uncategorized: Bool

    var body: some View {
        ScrollView {
            LazyVStack(spacing: 0) {
                ForEach(rows, id: \.id) { t in
                    HStack(spacing: 12) {
                        Tinted(text: shortDate.string(from: day(t.date)), color: uncategorized ? .purple : .blue, width: 52)
                        VStack(alignment: .leading, spacing: 1) {
                            Text(t.payee.isEmpty ? "No Payee" : t.payee).lineLimit(1)
                            if uncategorized {
                                Button(t.accountName) { model.leaving { model.jump = .init(accountId: t.accountId, txnId: t.id) } }
                                    .buttonStyle(.link)
                                    .font(.callout)
                                    .help("Show in \(t.accountName)")
                            } else {
                                Text(t.accountName).font(.callout).foregroundStyle(.secondary).lineLimit(1)
                            }
                        }
                        Spacer(minLength: 8)
                        VStack(alignment: .trailing, spacing: 1) {
                            Text(dollars(t.amountCents)).monospacedDigit().foregroundStyle(t.amountCents > 0 ? .green : .primary)
                            if !uncategorized { Text(t.category).font(.callout).foregroundStyle(.secondary).lineLimit(1) }
                        }
                    }
                    .padding(.horizontal, 16)
                    .padding(.vertical, 4)
                    .frame(minHeight: 44)
                    Divider()
                }
            }
        }
    }
}
