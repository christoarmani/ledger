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
    static func todayIso() -> String {
        let c = calendar.dateComponents([.year, .month, .day], from: Date())
        return String(format: "%04d-%02d-%02d", c.year!, c.month!, c.day!)
    }

    /// The core's 24-hour "15:42" → "3:42 PM", the US style the dates use.
    static func time(_ hhmm: String) -> String? {
        let p = hhmm.split(separator: ":").compactMap { Int($0) }
        guard p.count == 2 else { return nil }
        return String(format: "%d:%02d %@", (p[0] + 11) % 12 + 1, p[1], p[0] < 12 ? "AM" : "PM")
    }

    /// A typed date → the core's YYYY-MM-DD, by the core's rules (the same on Windows). Nil if it isn't a date.
    static func iso(_ s: String) -> String? {
        parseDate(text: s, today: todayIso(), yearFirst: DateStyle.current == .yearFirst)
    }

    /// A typed date as a day, for the date keys (+, −, T).
    static func day(_ s: String) -> Date? {
        guard let p = iso(s)?.split(separator: "-").compactMap({ Int($0) }), p.count == 3 else { return nil }
        return calendar.date(from: DateComponents(year: p[0], month: p[1], day: p[2]))
    }
}

extension ScheduleInput {
    /// How many entries saving it would enter at once, when that is more than one due date's worth; else nil.
    /// A Group makes one entry per line on each date, so 2 lines due today is not "missed". (Here so mac/Checks can run it.)
    func missedEntries(today: String) -> UInt64? {
        let n = scheduleCatchUpCount(s: self, today: today)
        return n > UInt64(lines.count) ? n : nil
    }
}
