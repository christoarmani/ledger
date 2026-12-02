import SwiftUI

// MARK: - Invented history (no real data)

struct Entry: Identifiable, Equatable {
    let id: Int
    var date: Date
    var chk: String
    var payee: String
    var cents: Int          // + deposit, - payment
    var clr: String         // "", "c", "R"
    var category: String
    var memo: String
}

enum History {
    static let payees = ["Corner Grocer", "City Water", "Power & Light", "Gas Station", "Pharmacy", "Hardware Barn",
                         "Book Nook", "Pizza Place", "Phone Co", "Insurance Co", "Paycheck", "Transfer Money"]
    static let categories = ["Food:Groceries", "Utilities:Water", "Utilities:Electric", "Auto:Fuel", "Medical",
                             "Home:Repairs", "Books", "Food:Dining", "Utilities:Phone", "Insurance", "Salary", "[Savings]"]

    /// Roughly `count` entries from Jan 2012 to today, deterministic.
    static func make(count: Int) -> [Entry] {
        var rng = UInt64(42)
        func next() -> Int { rng = rng &* 6364136223846793005 &+ 1442695040888963407; return Int(rng >> 33) }
        let start = DateComponents(calendar: .current, year: 2012, month: 1, day: 1).date!
        let span = Date().timeIntervalSince(start)
        var check = 1000
        return (0..<count).map { i in
            let p = next() % payees.count
            let isPay = p == 10
            if !isPay && p % 4 == 0 { check += 1 }
            let cents = isPay ? 150_000 + next() % 50_000 : -(500 + next() % 25_000)
            return Entry(id: i,
                         date: start.addingTimeInterval(span * Double(i) / Double(count)),
                         chk: isPay ? "DEP" : (p == 11 ? "TXFR" : (p % 4 == 0 ? String(check) : "")),
                         payee: payees[p], cents: cents,
                         clr: i < count - 40 ? "R" : (i < count - 10 ? "c" : ""),
                         category: categories[p], memo: i % 7 == 0 ? "memo \(i)" : "")
        }
    }
}

// MARK: - Formatting

let dateFormat: DateFormatter = { let f = DateFormatter(); f.dateFormat = "M/d/yyyy"; return f }()
func money(_ c: Int) -> String {
    let f = NumberFormatter(); f.numberStyle = .decimal; f.minimumFractionDigits = 2; f.maximumFractionDigits = 2
    return f.string(from: NSNumber(value: Double(c) / 100)) ?? ""
}

// Fixed register columns (approved by Chris 2026-12-01: custom List row with fixed widths).
enum Col {
    static let date: CGFloat = 84, chk: CGFloat = 56, amount: CGFloat = 96, clr: CGFloat = 24, balance: CGFloat = 104
}

// MARK: - Model

@Observable final class Register {
    var entries: [Entry]
    var balances: [Int]
    var editing: Int?
    var draft: Entry?
    var version = 0
    init(count: Int) {
        let t = Date()
        entries = History.make(count: count)
        balances = []
        recompute()
        print(String(format: "generated %d rows in %.0f ms", count, Date().timeIntervalSince(t) * 1000))
    }
    func recompute() {
        var b = 0
        balances = entries.map { b += $0.cents; return b }
        version += 1
    }
    func beginEdit(_ id: Int) { editing = id; draft = entries.first { $0.id == id }; version += 1 }
    func save() {
        guard let d = draft, let i = entries.firstIndex(where: { $0.id == d.id }) else { return }
        entries[i] = d
        recompute()
    }
    /// Enter: save the row and open a new blank one.
    func saveAndNew() -> Int {
        save()
        let new = Entry(id: (entries.map(\.id).max() ?? 0) + 1, date: Date(), chk: "", payee: "", cents: 0, clr: "", category: "", memo: "")
        entries.append(new)
        recompute()
        beginEdit(new.id)
        return new.id
    }
    func cancel() {
        // A brand-new row that was never filled in goes away on Esc.
        if let d = draft, d.payee.isEmpty, d.cents == 0, let i = entries.firstIndex(where: { $0.id == d.id }), entries[i].payee.isEmpty {
            entries.remove(at: i); recompute()
        }
        editing = nil; draft = nil; version += 1
    }
}

// MARK: - Views

struct ReadRow: View {
    let e: Entry
    let balance: Int
    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 8) {
                Text(dateFormat.string(from: e.date)).frame(width: Col.date, alignment: .leading)
                Text(e.chk).frame(width: Col.chk, alignment: .leading)
                Text(e.payee).lineLimit(1).frame(maxWidth: .infinity, alignment: .leading)
                Text(e.cents < 0 ? money(-e.cents) : "").frame(width: Col.amount, alignment: .trailing)
                Text(e.clr).frame(width: Col.clr)
                Text(e.cents > 0 ? money(e.cents) : "").frame(width: Col.amount, alignment: .trailing)
                Text(money(balance)).frame(width: Col.balance, alignment: .trailing)
            }
            HStack(spacing: 8) {
                Color.clear.frame(width: Col.date + Col.chk + 8, height: 1)
                Text(e.category).foregroundStyle(.secondary).lineLimit(1).frame(width: 220, alignment: .leading)
                Text(e.memo).foregroundStyle(.secondary).lineLimit(1).frame(maxWidth: .infinity, alignment: .leading)
            }
            .font(.callout)
        }
        .monospacedDigit()
        .padding(.vertical, 2)
    }
}

enum Field: Hashable { case date, chk, payee, payment, deposit, category, memo }

struct EditRow: View {
    @Bindable var reg: Register
    @FocusState.Binding var focus: Field?
    @State private var dateText = ""
    @State private var payment = ""
    @State private var deposit = ""

    var body: some View {
        if reg.draft != nil {
            let d = Binding(get: { reg.draft! }, set: { reg.draft = $0 })
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 8) {
                    TextField("Date", text: $dateText).frame(width: Col.date).focused($focus, equals: .date)
                        .onKeyPress(characters: CharacterSet(charactersIn: "+-=tT")) { k in shiftDate(k.characters); return .handled }
                    TextField("Chk #", text: d.chk).frame(width: Col.chk).focused($focus, equals: .chk)
                    TextField("Payee", text: d.payee).focused($focus, equals: .payee)
                    TextField("Payment", text: $payment).frame(width: Col.amount).multilineTextAlignment(.trailing).focused($focus, equals: .payment)
                    Text(reg.draft!.clr).frame(width: Col.clr)
                    TextField("Deposit", text: $deposit).frame(width: Col.amount).multilineTextAlignment(.trailing).focused($focus, equals: .deposit)
                    Color.clear.frame(width: Col.balance, height: 1)
                }
                HStack(spacing: 8) {
                    Color.clear.frame(width: Col.date + Col.chk + 8, height: 1)
                    TextField("Category", text: d.category).frame(width: 220).focused($focus, equals: .category)
                    TextField("Memo", text: d.memo).focused($focus, equals: .memo)
                    Button("Save") { commit(); reg.save(); reg.editing = nil; reg.version += 1 }.controlSize(.small)
                }
            }
            .textFieldStyle(.roundedBorder)
            .monospacedDigit()
            .onAppear(perform: load)
            .onChange(of: reg.editing) { load() }
            .onSubmit { commit(); _ = reg.saveAndNew(); focus = .date }
            .onExitCommand { reg.cancel() }
        }
    }

    func load() {
        guard let e = reg.draft else { return }
        dateText = dateFormat.string(from: e.date)
        payment = e.cents < 0 ? money(-e.cents) : ""
        deposit = e.cents > 0 ? money(e.cents) : ""
    }
    func cents(_ s: String) -> Int { Int(((Double(s.replacingOccurrences(of: ",", with: "")) ?? 0) * 100).rounded()) }
    func commit() {
        if let dt = dateFormat.date(from: dateText) { reg.draft?.date = dt }
        reg.draft?.cents = cents(deposit) - cents(payment)
    }
    func shiftDate(_ k: String) {
        let base = dateFormat.date(from: dateText) ?? Date()
        let new: Date = switch k {
        case "+", "=": Calendar.current.date(byAdding: .day, value: 1, to: base)!
        case "-": Calendar.current.date(byAdding: .day, value: -1, to: base)!
        default: Date()
        }
        dateText = dateFormat.string(from: new)
    }
}

struct RegisterView: View {
    @State var reg: Register
    @State private var selection: Int?
    @FocusState private var focus: Field?
    let opened = Date()

    var body: some View {
        if ProcessInfo.processInfo.environment["LIST"] == nil {
            RegisterTable(reg: reg, version: reg.version)
                .toolbar {
                    Button("New Entry", systemImage: "plus") { reg.save(); _ = reg.saveAndNew() }
                        .keyboardShortcut("n")
                }
                .navigationTitle("Checking — \(reg.entries.count) entries")
        } else {
            listBody
        }
    }

    var listBody: some View {
        ScrollViewReader { proxy in
            List(selection: $selection) {
                ForEach(Array(reg.entries.enumerated()), id: \.element.id) { i, e in
                    Group {
                        if reg.editing == e.id {
                            EditRow(reg: reg, focus: $focus)
                        } else {
                            ReadRow(e: e, balance: reg.balances[i])
                        }
                    }
                    .tag(e.id)
                    .frame(height: ProcessInfo.processInfo.environment["FIXED"] != nil ? 40 : nil)
                }
            }
            .defaultScrollAnchor(ProcessInfo.processInfo.environment["NOANCHOR"] == nil ? .bottom : nil)
            .onAppear {
                if ProcessInfo.processInfo.environment["SCROLLTO"] != nil {
                    // After the first layout pass, not inside it.
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) {
                        let t = Date()
                        proxy.scrollTo(reg.entries.last?.id, anchor: .bottom)
                        DispatchQueue.main.async { print(String(format: "scrolled to bottom in %.0f ms", Date().timeIntervalSince(t) * 1000)) }
                    }
                }
                DispatchQueue.main.async {
                    print(String(format: "first screen shown %.0f ms after view creation", Date().timeIntervalSince(opened) * 1000))
                }
            }
            .onChange(of: reg.editing) { _, id in
                if let id { proxy.scrollTo(id, anchor: .bottom); DispatchQueue.main.async { focus = .date } }
            }
            .contextMenu(forSelectionType: Int.self) { _ in } primaryAction: { ids in
                if let id = ids.first { reg.beginEdit(id) }
            }
            .onKeyPress(.return) {
                guard reg.editing == nil, let s = selection else { return .ignored }
                reg.beginEdit(s); return .handled
            }
            .toolbar {
                Button("New Entry", systemImage: "plus") { reg.save(); _ = reg.saveAndNew() }
                    .keyboardShortcut("n")
            }
        }
        .navigationTitle("Checking — \(reg.entries.count) entries")
    }
}

@main
struct PrototypeApp: App {
    let count = CommandLine.arguments.dropFirst().first.flatMap(Int.init) ?? 30_000
    init() { setvbuf(stdout, nil, _IOLBF, 0); NSApplication.shared.setActivationPolicy(.regular); NSApplication.shared.activate() }
    var body: some Scene {
        WindowGroup { RegisterView(reg: Register(count: count)).frame(minWidth: 820, minHeight: 500) }
    }
}
