import Foundation

/// Settings > Date format.
enum DateStyle: Int, CaseIterable {
    case short, padded, yearFirst
    static let key = "dateFormat"
    static var current: DateStyle { DateStyle(rawValue: UserDefaults.standard.integer(forKey: key)) ?? .short }
    /// The format's name, for the menu and for messages: "Enter the date as M/D/YYYY."
    var hint: String { switch self { case .short: "M/D/YYYY"; case .padded: "MM/DD/YYYY"; case .yearFirst: "YYYY/MM/DD" } }
}

/// Display formats: money as 1,234.56 (no currency sign, like the register), dates as chosen in Settings > Date format.
enum Format {
    /// The same on every Mac, whatever its region: the core reads money and dates back as US text.
    private static let locale = Locale(identifier: "en_US")
    static var calendar: Calendar { var c = Calendar(identifier: .gregorian); c.locale = locale; return c }

    /// The core's money text, the same on Windows.
    static func money(_ cents: Int64) -> String { formatMoney(cents: cents) }
    /// Typed money shown the way it is saved ("0" → 0.00); anything else is returned as typed.
    static func tidyMoney(_ text: String) -> String { parseMoney(text: text).map(money) ?? text }

    /// The core's YYYY-MM-DD → the chosen format.
    static func date(_ iso: String) -> String {
        let p = iso.split(separator: "-").compactMap { Int($0) }
        return p.count == 3 ? text(p[0], p[1], p[2]) : iso
    }

    static func date(_ d: Date) -> String {
        let c = calendar.dateComponents([.year, .month, .day], from: d)
        return text(c.year!, c.month!, c.day!)
    }

    private static func text(_ y: Int, _ m: Int, _ d: Int) -> String {
        switch DateStyle.current {
        case .short: "\(m)/\(d)/\(y)"
        case .padded: String(format: "%02d/%02d/%04d", m, d, y)
        case .yearFirst: String(format: "%04d/%02d/%02d", y, m, d)
        }
    }

    static func today() -> String { date(Date()) }

    /// Today as the core's YYYY-MM-DD, without going through the display format.
    static func todayIso() -> String { iso(Date()) }

    /// A day as the core's YYYY-MM-DD.
    static func iso(_ d: Date) -> String {
        let c = calendar.dateComponents([.year, .month, .day], from: d)
        return String(format: "%04d-%02d-%02d", c.year!, c.month!, c.day!)
    }

    /// The core's YYYY-MM-DD as a day.
    static func day(iso s: String) -> Date? {
        let p = s.split(separator: "-").compactMap { Int($0) }
        return p.count == 3 ? calendar.date(from: DateComponents(year: p[0], month: p[1], day: p[2])) : nil
    }

    /// "December 5, 2026", for a sentence.
    static func longDate(_ d: Date) -> String { d.formatted(Date.FormatStyle(date: .long, time: .omitted, locale: locale, calendar: calendar)) }

    /// "Dec 5": the Dashboard's short dates.
    static func shortDate(_ d: Date) -> String { shortDay.string(from: d) }
    private static let shortDay: DateFormatter = {
        let f = DateFormatter()
        f.locale = locale
        f.setLocalizedDateFormatFromTemplate("MMM d")
        return f
    }()

    /// A typed date → the core's YYYY-MM-DD, by the core's rules (the same on Windows). Nil if it isn't a date.
    static func iso(_ s: String) -> String? {
        parseDate(text: s, today: todayIso(), yearFirst: DateStyle.current == .yearFirst)
    }

    /// A typed date as a day, for the date keys (+, −, T).
    static func day(_ s: String) -> Date? { iso(s).flatMap { day(iso: $0) } }
}

extension ScheduleInput {
    /// How many entries saving it would enter at once, when that is more than one due date's worth; else nil.
    /// A Group makes one entry per line on each date, so 2 lines due today is not "missed". (Here so mac/Checks can run it.)
    func missedEntries(today: String) -> UInt64? {
        let n = scheduleCatchUpCount(s: self, today: today)
        return n > UInt64(lines.count) ? n : nil
    }
}

/// A date box's keys, as in Quicken: + or = a day later, − a day earlier, T today. Register and Transfer Money.
func shiftedDate(_ text: String, _ k: String) -> String {
    let base = Format.day(text) ?? Date()
    let new: Date = switch k {
    case "+", "=": Format.calendar.date(byAdding: .day, value: 1, to: base)!
    case "-": Format.calendar.date(byAdding: .day, value: -1, to: base)!
    default: Date()
    }
    return Format.date(new)
}

extension String {
    var trimmed: String { trimmingCharacters(in: .whitespaces) }
}

/// An account's name in a list of accounts to choose from.
extension Account {
    var shownName: String { closed ? "\(name) (closed)" : name }
}

extension [Account] {
    /// A credit card account: its balances are what is owed.
    func isCard(_ id: Int64) -> Bool { first { $0.id == id }?.kind == .credit }
}

/// A card's balances are what is owed, typed and shown without a minus (Chris, 2026-12-05): typed and shown amounts × this.
extension AccountKind {
    var shownSign: Int64 { self == .credit ? -1 : 1 }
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

extension Period {
    /// Income & Expense's bars for `accounts` (empty: every account). While none of them has an entry before this month,
    /// Last 6 and 12 Months show this month alone, so the first month isn't empty (Chris, 2026-12-24).
    func incomeBars(_ file: LedgerFile, accounts: [Int64], today: Date = Date()) throws -> (bars: [MonthFlow], weekly: Bool) {
        let (from, to, weekly) = barRange(today: today)
        let bars = weekly ? try file.incomeExpenseByWeek(from: Format.iso(from), to: Format.iso(to), accounts: accounts)
                          : try file.incomeExpenseByMonth(from: Format.iso(from), to: Format.iso(to), accounts: accounts)
        let c = Format.calendar, month = c.dateInterval(of: .month, for: today)!.start
        guard self == .last6Months || self == .last12Months, bars.allSatisfy({ $0.incomeCents == 0 && $0.expenseCents == 0 }),
              try file.dashboardTransactions(from: "1900-01-01", to: Format.iso(c.date(byAdding: .day, value: -1, to: month)!),
                                             accounts: accounts, uncategorizedOnly: false).isEmpty
        else { return (bars, weekly) }
        return (try file.incomeExpenseByMonth(from: Format.iso(month), to: Format.iso(today), accounts: accounts), false)
    }
}

/// The bar chart's money axis: steps of 1, 2 or 5 × 10ⁿ from $0. A small negative bar gets just the room it needs below $0,
/// not a whole step with a "−$5K" label (Chris, 2026-12-06).
func moneyScale(_ values: [Double]) -> (domain: ClosedRange<Double>, ticks: [Double]) {
    let hi = max(values.max() ?? 0, 0), lo = min(values.min() ?? 0, 0)
    let raw = max(hi - lo, 100) / 4, p = pow(10, floor(log10(raw)))
    let step = [1.0, 2, 5, 10].map { $0 * p }.first { $0 >= raw } ?? 10 * p
    let top = max((hi / step).rounded(.up), 1) * step
    let bottom = -lo >= step / 2 ? (lo / step).rounded(.down) * step : lo * 1.2
    return (bottom...top, Array(stride(from: (bottom / step).rounded(.up) * step, through: top, by: step)))
}

/// A schedule's payees renamed everywhere on Save (Chris, 2026-12-06).
struct Rename { let old: Payee; let new: String; let merge: Bool }

extension Rename {
    /// Lines whose payee was changed, where the old name is still a payee. Lines are matched by position, so only when no
    /// line was added or removed (the caller checks). A new name that is another payee in other capitals takes that
    /// payee's name, as Merge/Rename does.
    static func all(from old: [String], to new: [String], payees: [Payee]) -> [Rename] {
        var out: [Rename] = []
        for (o, n) in zip(old, new) {
            let to = n.trimmed
            guard !to.isEmpty, to != o, let p = payees.first(where: { $0.name == o }), !out.contains(where: { $0.old.id == p.id }) else { continue }
            let into = payees.first { $0.name == to } ?? payees.first { $0.id != p.id && $0.name.caseInsensitiveCompare(to) == .orderedSame }
            out.append(Rename(old: p, new: into?.name ?? to, merge: into != nil))
        }
        return out
    }
}
