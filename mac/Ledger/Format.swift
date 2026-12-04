import Foundation

/// View > Date Format.
enum DateStyle: Int, CaseIterable {
    case short, padded, yearFirst
    static let key = "dateFormat"
    static var current: DateStyle { DateStyle(rawValue: UserDefaults.standard.integer(forKey: key)) ?? .short }
    /// The format's name, for the menu and for messages: "Enter the date as M/D/YYYY."
    var hint: String { switch self { case .short: "M/D/YYYY"; case .padded: "MM/DD/YYYY"; case .yearFirst: "YYYY/MM/DD" } }
}

/// Display formats: money as 1,234.56 (no currency sign, like the register), dates as chosen in View > Date Format.
enum Format {
    /// The same on every Mac, whatever its region: the core reads money and dates back as US text.
    private static let locale = Locale(identifier: "en_US")
    static var calendar: Calendar { var c = Calendar(identifier: .gregorian); c.locale = locale; return c }

    static func money(_ cents: Int64) -> String {
        (Decimal(cents) / 100).formatted(.number.precision(.fractionLength(2)).locale(locale))
    }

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

    /// M/D/YYYY, M/D/YY (20YY), M/D (this year) or YYYY/M/D, whichever format is chosen. Three short parts are YY/M/D when
    /// the year is shown first. Same rules as LedgerKit/Format.cs.
    static func parseDate(_ s: String) -> Date? {
        var p = s.trimmingCharacters(in: .whitespaces).split(separator: "/", omittingEmptySubsequences: false).map(String.init)
        guard p.count == 2 || p.count == 3,
              p.allSatisfy({ (1...4).contains($0.count) && $0.allSatisfy { $0.isASCII && $0.isNumber } }) else { return nil }
        if p.count == 3, p[0].count == 4 || (DateStyle.current == .yearFirst && p[2].count <= 2) { p = [p[1], p[2], p[0]] }
        var year = p.count == 3 ? Int(p[2])! : calendar.component(.year, from: Date())
        if p.count == 3, p[2].count <= 2 { year += 2000 }
        guard year >= 1900 else { return nil }
        let c = DateComponents(year: year, month: Int(p[0])!, day: Int(p[1])!)
        guard c.isValidDate(in: calendar) else { return nil }
        return calendar.date(from: c)
    }

    /// A typed date → the core's YYYY-MM-DD.
    static func iso(_ s: String) -> String? {
        guard let d = parseDate(s) else { return nil }
        let c = calendar.dateComponents([.year, .month, .day], from: d)
        return String(format: "%04d-%02d-%02d", c.year!, c.month!, c.day!)
    }
}
