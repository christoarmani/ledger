import SwiftUI

/// Wireframes 7 and 8: what schedules entered this month, and every schedule. Replaces the register.
struct ScheduledView: View {
    let model: AppModel
    @Environment(\.openWindow) private var openWindow
    private enum Tab { case month, all }
    @State private var tab = Tab.all
    @State private var month = Format.calendar.dateComponents([.year, .month], from: Date())
    @State private var entered: MonthSchedules?
    @State private var schedules: [Schedule] = []
    @State private var editing: Schedule?
    @State private var creating = false
    @State private var deleting: Schedule?
    /// The schedule that made each entry of the month.
    @State private var makers: [Int64: Schedule] = [:]
    @State private var pickingMonth = false
    /// The year the month picker shows; picking a month is what moves the page.
    @State private var pickYear = 2026
    /// Row highlight on each tab, like Payees.
    @State private var selectedEntry: Int64?
    @State private var selectedSchedule: Int64?
    /// False until the first load, so an empty file's zero state doesn't flash on a full one.
    @State private var loaded = false
    /// The Paused section at the bottom of All; remembered.
    @AppStorage("scheduled.pausedExpanded") private var pausedExpanded = true
    /// Resuming would enter more than one missed entry at once: ask first, as the editor does.
    @State private var catchUp: MissedEntries?

    private var monthTitle: String {
        "\(Format.calendar.monthSymbols[(month.month ?? 1) - 1]) \(String(month.year ?? 0))"
    }
    private func accountName(_ id: Int64) -> String { model.accounts.first { $0.id == id }?.name ?? "" }

    var body: some View {
        VStack(spacing: 0) {
            if loaded && schedules.isEmpty {
                ContentUnavailableView {
                    Label("No Schedules", systemImage: "calendar")
                } description: {
                    Text("Set up a bill, paycheck or transfer that repeats, and it will be listed here with its next due date.")
                } actions: {
                    Button("New Schedule…") { creating = true }.controlSize(.large)
                }
            } else if tab == .month { monthTable } else { allTable }
        }
        .task(id: "\(model.revision) \(month.year ?? 0) \(month.month ?? 0)") { reload() }
        .missedEntriesDialog($catchUp) { c, input in resume(c.scheduleId ?? 0, input) }
        .sheet(isPresented: $creating) { ScheduleEditor(model: model, schedule: nil) }
        .sheet(item: $editing) { ScheduleEditor(model: model, schedule: $0) }
        .deleteScheduleDialog(name: deleting?.input.name ?? "", isPresented: Binding(isSet: $deleting),
                              presenting: deleting) { d in model.run { try $0.deleteSchedule(id: d.id) } }
        .textControlSize()  // the toolbar stays outside it, or its circles turn into ovals
        .toolbar {
            // Nothing to switch between in a file with no schedules.
            if !(loaded && schedules.isEmpty) {
                ToolbarItem(placement: .principal) {
                    Picker("Show", selection: $tab) {
                        Text("This Month").tag(Tab.month)
                        Text("All").tag(Tab.all)
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                }
            }
            ToolbarGap()
            ToolbarItem(placement: .primaryAction) {
                Button("New Schedule…", systemImage: "plus") { creating = true }.help("New Schedule")
            }
        }
    }

    /// Year arrows and twelve months.
    private var monthPicker: some View {
        VStack(spacing: 12) {
            HStack {
                Button("Previous Year", systemImage: "chevron.left") { pickYear -= 1 }.labelStyle(.iconOnly)
                Text(String(pickYear)).font(.headline).frame(maxWidth: .infinity)
                Button("Next Year", systemImage: "chevron.right") { pickYear += 1 }.labelStyle(.iconOnly)
            }
            Grid(horizontalSpacing: 8, verticalSpacing: 8) {
                ForEach(0..<3, id: \.self) { row in
                    GridRow {
                        ForEach(row * 4 + 1...row * 4 + 4, id: \.self) { m in
                            let current = month.year == pickYear && month.month == m
                            Button {
                                month = DateComponents(year: pickYear, month: m)
                                pickingMonth = false
                            } label: {
                                Text(Format.calendar.shortMonthSymbols[m - 1]).frame(maxWidth: .infinity)
                            }
                            .accessibilityLabel("\(Format.calendar.monthSymbols[m - 1]) \(String(pickYear))")
                            .tint(current ? .accentColor : nil)
                            .accessibilityAddTraits(current ? .isSelected : [])
                        }
                    }
                }
            }
        }
        .monospacedDigit()
        .padding(12)
        .frame(width: 260)
    }

    private static func method(_ kind: String) -> String {
        switch kind { case "bill": "Payment"; case "income": "Deposit"; case "group": "Transaction"; default: "" }
    }

    /// The payee, or how many when a Group has several.
    private static func payee(_ s: ScheduleInput) -> String {
        let names = s.lines.map(\.payee).filter { !$0.isEmpty }
        let n = Set(names.map { $0.lowercased() }).count
        return n > 1 ? "\(n) payees" : names.first ?? ""
    }

    @ViewBuilder private func goItem(_ title: String, _ t: Txn) -> some View {
        Button(title) {
            openWindow(id: "main")  // the register is in the main window
            model.leaving { model.jump = .init(accountId: t.accountId, txnId: t.id) }  // asks about a half-typed entry first, as Reconcile does
        }
    }

    /// On All, Go to Transaction means what the schedule made last; a Group made several.
    @ViewBuilder private func allMenu(_ s: Schedule) -> some View {
        let made = (try? model.file?.scheduleLastEntries(id: s.id)) ?? []
        Button("Edit…") { editing = s }
        if made.count > 1 {
            Menu("Go to Transaction") {
                ForEach(made) { t in goItem("\(t.payee)  \(Format.money(t.amountCents))", t) }
            }
        } else if let t = made.first {
            goItem("Go to Transaction", t)
        } else {
            Button("Go to Transaction") {}.disabled(true)
        }
        if s.input.active {
            Button("Pause") { var input = s.input; input.active = false; model.run { try $0.editSchedule(id: s.id, input: input) } }
        } else {
            Button("Resume") {
                var input = s.input
                input.active = true
                if case let today = Format.todayIso(), let count = input.missedEntries(today: today) {
                    catchUp = MissedEntries(input: input, count: count, today: today, scheduleId: s.id)
                } else {
                    resume(s.id, input)
                }
            }
        }
        Divider()
        Button("Delete", role: .destructive) { deleting = s }
    }

    /// Saves a resumed schedule; one due today or earlier is entered right away, as the editor does.
    private func resume(_ id: Int64, _ input: ScheduleInput) {
        if let e = model.tried({ try $0.editSchedule(id: id, input: input) }) { model.alert = e; return }
        // runDueSchedules doesn't refresh the screen itself; changed() after it shows what it entered (as the editor does).
        model.runDueSchedules(confirmed: input.missedEntries(today: Format.todayIso()) ?? 0)  // asked about by now
        model.changed()
    }

    private var monthTable: some View {
        VStack(spacing: 0) {
            HStack {
                Button("Previous Month", systemImage: "chevron.left") { shift(-1) }.labelStyle(.iconOnly)
                Button { pickYear = month.year ?? pickYear; pickingMonth = true } label: {
                    Text(monthTitle).font(.headline).frame(minWidth: 140)
                }
                .help("Choose Month")
                .popover(isPresented: $pickingMonth, arrowEdge: .bottom) { monthPicker }
                Button("Next Month", systemImage: "chevron.right") { shift(1) }.labelStyle(.iconOnly)
                Spacer()
            }
            .padding(12)
            if loaded && entered?.transactions.isEmpty ?? true {
                // The month arrows stay above it, so another month is one click away.
                let now = Format.calendar.dateComponents([.year, .month], from: Date())
                ContentUnavailableView {
                    // Year and month only: the picker's DateComponents lack the calendar's other fields.
                    Label(now.year == month.year && now.month == month.month ? "Nothing Entered This Month" : "Nothing Entered in \(monthTitle)", systemImage: "calendar")
                } description: {
                    Text("Schedules due later are under All.")
                } actions: {
                    Button("Show All") { tab = .all }.controlSize(.large)
                }
                .frame(maxHeight: .infinity)  // keeps the month arrows at the top
            } else {
                Table(entered?.transactions ?? [], selection: $selectedEntry) {
                    TableColumn("Status") { t in Text(t.amountCents > 0 ? "Received" : "Paid") }.width(Col.enteredStatus)
                    TableColumn("Pay To/Receive From") { t in Text(t.payee) }.width(min: 110)
                    TableColumn("Account") { t in Text(accountName(t.accountId)) }.width(min: 80)
                    TableColumn("Type") { t in Text(makers[t.id]?.input.kind.capitalized ?? "") }.width(Col.type)
                    TableColumn("Method") { t in Text(Self.method(makers[t.id]?.input.kind ?? "")) }.width(80)
                    TableColumn("Date") { t in Text(Format.date(t.date)) }.width(Col.date).alignment(.trailing)
                    TableColumn("Payment") { t in MoneyCell(t.amountCents < 0 ? -t.amountCents : nil) }.width(Col.amount)
                    TableColumn("Deposit") { t in MoneyCell(t.amountCents > 0 ? t.amountCents : nil) }.width(Col.amount)
                }
                .contextMenu(forSelectionType: Txn.ID.self) { ids in
                    if let t = entered?.transactions.first(where: { ids.contains($0.id) }) {
                        Button("Edit…") { editing = makers[t.id] }.disabled(makers[t.id] == nil)
                        goItem("Go to Transaction", t)
                    }
                } primaryAction: { ids in
                    if let id = ids.first { editing = makers[id] }
                }
                Divider()
                HStack(spacing: 24) {
                    Spacer()
                    LabeledContent("Payments", value: Format.money(-(entered?.paymentsCents ?? 0)))
                    LabeledContent("Deposits", value: Format.money(entered?.depositsCents ?? 0))
                }
                .bottomBar()
            }
        }
        .monospacedDigit()
    }

    /// A schedule, or (schedule nil) the Paused section's header row.
    struct Row: Identifiable {
        let schedule: Schedule?
        var id: Int64 { schedule?.id ?? -1 }
    }

    /// Active schedules by next due, then the Paused section when there are any.
    private var allTable: some View {
        let paused = schedules.filter { !$0.input.active }.map { Row(schedule: $0) }
        return Table(of: Row.self, selection: $selectedSchedule) {
            TableColumn("Name") { r in
                if let s = r.schedule {
                    cell(s.input.name, s)
                } else {
                    // A symbol, so the header reads as the paused group, not a schedule.
                    GroupHeaderRow(title: "Paused", count: paused.count, symbol: "pause.circle", one: "schedule", many: "schedules")
                }
            }
            TableColumn("Pay To/Receive From") { r in if let s = r.schedule { cell(Self.payee(s.input), s) } }
            TableColumn("Type") { r in if let s = r.schedule { cell(s.input.kind.capitalized, s) } }.width(Col.type)
            TableColumn("Frequency") { r in if let s = r.schedule { cell(ScheduleEditor.frequencyName(s.input.frequency), s) } }.width(96)
            TableColumn("Next Due") { r in if let s = r.schedule { cell(Format.date(s.input.nextDue), s) } }.width(Col.date).alignment(.trailing)
            TableColumn("Payment") { r in if let s = r.schedule { MoneyCell(s.amountCents < 0 ? -s.amountCents : nil).foregroundStyle(s.input.active ? .primary : .secondary) } }.width(Col.amount)
            TableColumn("Deposit") { r in if let s = r.schedule { MoneyCell(s.amountCents > 0 ? s.amountCents : nil).foregroundStyle(s.input.active ? .primary : .secondary) } }.width(Col.amount)
        } rows: {
            ForEach(schedules.filter(\.input.active).map { Row(schedule: $0) }) { TableRow($0) }
            if !paused.isEmpty {
                DisclosureTableRow(Row(schedule: nil), isExpanded: $pausedExpanded) {
                    ForEach(paused) { TableRow($0) }
                }
            }
        }
        .monospacedDigit()
        .contextMenu(forSelectionType: Int64.self) { ids in
            if let s = schedules.first(where: { ids.contains($0.id) }) { allMenu(s) }
        } primaryAction: { ids in
            editing = schedules.first { ids.contains($0.id) }
        }
        .onDeleteCommand { deleting = schedules.first { $0.id == selectedSchedule } }  // the Delete key asks, as the menu's Delete does (N18)
    }

    /// Paused schedules are greyed out.
    private func cell(_ text: String, _ s: Schedule) -> some View { GreyedText(text, !s.input.active) }

    private func shift(_ by: Int) {
        guard let d = Format.calendar.date(from: month), let n = Format.calendar.date(byAdding: .month, value: by, to: d) else { return }
        month = Format.calendar.dateComponents([.year, .month], from: n)
    }

    private func reload() {
        guard let file = model.file else { return }
        do {
            entered = try file.schedulesThisMonth(year: Int32(month.year ?? 2026), month: UInt32(month.month ?? 1))
            schedules = try file.schedules().sorted { $0.input.nextDue < $1.input.nextDue }
            let byId = Dictionary(uniqueKeysWithValues: schedules.map { ($0.id, $0) })
            makers = [:]
            for t in entered?.transactions ?? [] {
                if let id = try file.scheduleOf(txn: t.id) { makers[t.id] = byId[id] }
            }
            loaded = true
        } catch {
            model.alert = AppModel.message(error)
        }
    }
}

extension Schedule: Identifiable {}

/// Wireframe 9. Bill and Income have one line; Group has several, all entered together on the due date.
struct ScheduleEditor: View {
    let model: AppModel
    let schedule: Schedule?
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    /// Set in init, not onAppear, so loading a Group doesn't run the Type-change sign flip.
    @State private var kind: String
    @State private var frequency = Frequency.monthly
    @State private var nextDue = Format.today()
    @State private var active = true
    @State private var lines: [Line] = []
    @State private var maps: ([Int64: String], [Int64: String], [String: Int64], [String: Int64]) = ([:], [:], [:], [:])
    @State private var payeeNames: [String] = []
    /// What each line's Category box offers, by the line's account (its own transfer is left out).
    @State private var boxNames: [Int64: BoxNames] = [:]
    @State private var error: String?
    @State private var confirmDelete = false
    /// Saving would enter more than one missed entry at once: ask first.
    @State private var catchUp: MissedEntries?
    /// Payees renamed on the saved schedule whose old name entries and the payee list still use: ask to rename them too.
    @State private var renames: [Rename] = []
    /// The type picked for a group that has more lines than it can keep: ask first.
    @State private var oneLine: String?
    /// Lines with something in them.
    private var filled: Int { lines.count(where: \.isFilled) }

    struct Line: Identifiable {
        let id = UUID()
        var account: Int64 = 0
        var payee = ""
        var category = ""
        var amount = ""
        /// Not shown in the editor; kept as they were.
        var chkNo = ""
        var memo = ""
        var splitMemo = ""
        /// A line read from the file with more than one split; kept as is (the editor shows its total).
        var keptSplits: [SplitInput]?
        var isFilled: Bool { !(payee.isEmpty && amount.isEmpty && category.isEmpty) }
    }

    init(model: AppModel, schedule: Schedule?) {
        self.model = model
        self.schedule = schedule
        _kind = State(initialValue: schedule?.input.kind ?? "bill")
    }

    static func frequencyName(_ f: Frequency) -> String {
        switch f {
        case .weekly: "Weekly"
        case .biweekly: "Every 2 weeks"
        case .monthly: "Monthly"
        case .quarterly: "Quarterly"
        case .yearly: "Yearly"
        }
    }

    private var open: [Account] { model.accounts.filter { !$0.closed } }

    var body: some View {
        FormSheet(title: schedule == nil ? "New Schedule" : "Edit Schedule", width: 640, error: error, main: schedule == nil ? "Create" : "Save", action: save) {
            TextField("Name", text: $name)
            Picker("Type", selection: Binding(get: { kind }, set: { if $0 != "group" && filled > 1 { oneLine = $0 } else { kind = $0 } })) {
                Text("Bill").tag("bill")
                Text("Income").tag("income")
                Text("Group").tag("group")
            }
            .pickerStyle(.segmented)
            Picker("Frequency", selection: $frequency) {
                ForEach([Frequency.weekly, .biweekly, .monthly, .quarterly, .yearly], id: \.self) { Text(Self.frequencyName($0)).tag($0) }
            }
            FormDateField(title: "Next due", text: $nextDue)
            Toggle("Active", isOn: $active)
            Section(kind == "group" ? "Lines" : "Entry") {
                Grid(alignment: .leading, horizontalSpacing: 8, verticalSpacing: 6) {
                    GridRow {
                        Text("Account"); Text("Pay To/Receive From"); Text("Category"); Text("Amount").gridColumnAlignment(.trailing)
                    }
                    .font(.subheadline).foregroundStyle(.secondary)
                    ForEach($lines) { $l in
                        GridRow {
                            Picker("Account", selection: $l.account) {
                                // A line saved on an account closed since still shows it.
                                ForEach(model.accounts.filter { !$0.closed || $0.id == l.account }, id: \.id) {
                                    Text($0.shownName).tag($0.id)
                                }
                            }
                            .labelsHidden().frame(width: 130)
                            SuggestField(title: "Pay To/Receive From", text: $l.payee, names: payeeNames, prompt: Text("")).labelsHidden()
                            SuggestField(title: "Category", text: $l.category, names: boxNames[l.account]?.all ?? [], pick: boxNames[l.account]?.pick ?? [],
                                         parts: true, prompt: Text(l.keptSplits == nil ? "" : RegisterState.splitText))
                                .labelsHidden().disabled(l.keptSplits != nil)
                            TextField("Amount", text: $l.amount, prompt: Text("0.00")).labelsHidden().moneyField($l.amount).frame(width: Col.amount).multilineTextAlignment(.trailing)
                                .disabled(l.keptSplits != nil)
                        }
                    }
                }
                .monospacedDigit()
                // Outlined like the register's edit row (Chris, 2026-12-04), so the empty boxes read as fields.
                .textFieldStyle(.roundedBorder)
            }
        } leading: {
            if schedule != nil {
                Button("Delete Schedule", role: .destructive) { confirmDelete = true }
            }
        }
        .onChange(of: kind) { old, new in
            // Group amounts carry their sign; Bill and Income amounts are typed without one.
            if old == "bill" && new == "group" { flipAmounts { -abs($0) } }
            if old == "income" && new == "group" { flipAmounts { abs($0) } }
            if old == "group" && new != "group" { flipAmounts { abs($0) } }
            fitLines()
        }
        .onChange(of: lines.last?.payee ?? "x") { fitLines() }
        .onChange(of: lines.last?.amount ?? "x") { fitLines() }
        .onAppear(perform: load)
        .deleteScheduleDialog(name: name, isPresented: $confirmDelete, presenting: schedule) { s in
            error = model.tried { try $0.deleteSchedule(id: s.id) }
            if error == nil { dismiss() }
        }
        .missedEntriesDialog($catchUp) { _, input in commit(input) }
        .confirmationDialog("Keep only the first line?", isPresented: Binding(get: { oneLine != nil }, set: { if !$0 { oneLine = nil } }), presenting: oneLine) { new in
            Button("Keep First Line", role: .destructive) { kind = new }
            Button("Cancel", role: .cancel) {}
        } message: { new in
            Text("\(new == "bill" ? "A bill" : "Income") has one line. The other \(filled - 1) in this group \(filled == 2 ? "is" : "are") removed.")
        }
        .confirmationDialog(renameTitle, isPresented: Binding(get: { !renames.isEmpty }, set: { if !$0 { renames = []; dismiss() } })) {
            let todo = renames  // read now: closing the dialog empties `renames`
            Button(renameMerges ? "Merge Everywhere" : "Rename Everywhere") {
                for r in todo { model.run { try $0.mergePayee(id: r.old.id, newName: r.new) } }
            }
            Button("Only This Schedule", role: .cancel) {}
        } message: {
            Text("Entries already made and the payee list still use \(renames.map { "“\($0.old.name)”" }.formatted(.list(type: .and))).")
        }
    }

    private var renameMerges: Bool { renames.contains(where: \.merge) }
    private var renameTitle: String {
        guard renames.count == 1, let r = renames.first else { return "Rename \(renames.count) payees everywhere?" }
        return r.merge ? "Merge “\(r.old.name)” into “\(r.new)” everywhere?" : "Rename “\(r.old.name)” to “\(r.new)” everywhere?"
    }

    private func renamed(from old: Schedule?, to new: ScheduleInput, _ file: LedgerFile) throws -> [Rename] {
        guard let old, old.input.lines.count == new.lines.count else { return [] }
        return Rename.all(from: old.input.lines.map(\.payee), to: new.lines.map(\.payee), payees: try file.payees(search: ""))
    }

    private func load() {
        if let file = model.file {
            do {
                maps = try RegisterState.categoryMaps(file)
                payeeNames = try file.payees(search: "").map(\.name)
                for a in model.accounts { boxNames[a.id] = try BoxNames(file, account: a.id) }
            } catch {
                self.error = AppModel.message(error)
            }
        }
        guard let s = schedule else { lines = [Line(account: open.first?.id ?? 0)]; return }
        name = s.input.name; frequency = s.input.frequency
        nextDue = Format.date(s.input.nextDue); active = s.input.active
        lines = s.input.lines.map { l in
            let total = l.splits.reduce(0) { $0 + $1.amountCents }
            var line = Line(account: l.accountId, payee: l.payee, amount: Format.money(s.input.kind == "group" ? total : abs(total)),
                            chkNo: l.chkNo, memo: l.memo, splitMemo: l.splits.first?.memo ?? "")
            if l.splits.count == 1, let sp = l.splits.first {
                line.category = RegisterState.categoryText(category: sp.categoryId, transfer: sp.transferAccountId, maps.0, maps.1)
            } else {
                line.keptSplits = l.splits
            }
            return line
        }
        fitLines()
    }

    private func flipAmounts(_ f: (Int64) -> Int64) {
        for i in lines.indices where lines[i].keptSplits == nil {
            if let c = parseMoney(text: lines[i].amount) { lines[i].amount = Format.money(f(c)) }
        }
    }

    /// Bill and Income keep exactly one line; Group always ends with a blank line to type into.
    private func fitLines() {
        if kind != "group" {
            if lines.count > 1 { lines = [lines.first(where: \.isFilled) ?? lines[0]] }
            return
        }
        if lines.last.map({ !$0.payee.isEmpty || !$0.amount.isEmpty }) ?? true {
            lines.append(Line(account: lines.last?.account ?? open.first?.id ?? 0))
        }
    }

    private func save() {
        let n = name.trimmingCharacters(in: .whitespaces)
        guard !n.isEmpty else { error = "Enter a name."; return }
        guard let due = Format.iso(nextDue) else { error = "Enter the next due date as \(DateStyle.current.hint)."; return }
        var out: [ScheduleLine] = []
        for l in lines where l.isFilled {
            if let kept = l.keptSplits {
                out.append(ScheduleLine(accountId: l.account, payee: l.payee, chkNo: l.chkNo, memo: l.memo, splits: kept)); continue
            }
            guard var cents = parseMoney(text: l.amount), cents != 0 else { error = "Enter an amount for \(l.payee.isEmpty ? "each line" : l.payee)."; return }
            // Bill amounts are payments and Income amounts deposits, whatever sign was typed; Group lines keep their sign.
            if kind == "bill" { cents = -abs(cents) } else if kind == "income" { cents = abs(cents) }
            var split = SplitInput(categoryId: nil, transferAccountId: nil, amountCents: cents, memo: l.splitMemo)
            do { try split.setCategory(l.category, maps.2, maps.3) } catch { self.error = error.message; return }
            out.append(ScheduleLine(accountId: l.account, payee: l.payee, chkNo: l.chkNo, memo: l.memo, splits: [split]))
        }
        guard !out.isEmpty else { error = "Add at least one line."; return }
        // anchor_day: the due date's day, so "the 31st" stays the last day in short months.
        // An unchanged due date keeps the saved day: the 31st may be sitting on 2/28.
        let day = schedule.flatMap { $0.input.nextDue == due ? $0.input.anchorDay : nil } ?? UInt32(due.suffix(2)) ?? 1
        let input = ScheduleInput(name: n, kind: kind, frequency: frequency, anchorDay: day, nextDue: due, active: active, lines: out)
        // Resuming a paused schedule, or a next due date long ago, would enter several entries in one go.
        if case let today = Format.todayIso(), let count = input.missedEntries(today: today) {
            catchUp = MissedEntries(input: input, count: count, today: today)
            return
        }
        commit(input)
    }

    private func commit(_ input: ScheduleInput) {
        guard let file = model.file else { return }
        do {
            if let s = schedule { try file.editSchedule(id: s.id, input: input) } else { _ = try file.createSchedule(input: input) }
            // A schedule due today or earlier is entered right away, as it would be at the next launch.
            model.runDueSchedules(confirmed: input.missedEntries(today: Format.todayIso()) ?? 0)  // asked about by now
            model.changed()
            renames = try renamed(from: schedule, to: input, file)
            if renames.isEmpty { dismiss() }
        } catch {
            self.error = AppModel.message(error)
        }
    }
}

/// Saving or resuming a schedule would enter more than one missed date's entries; `input` is what would be saved.
struct MissedEntries {
    let input: ScheduleInput
    let count: UInt64
    let today: String
    /// Set when resuming from the list (the editor saves its own schedule).
    var scheduleId: Int64?
}

extension View {
    /// "Enter N missed entries?", for the Scheduled list's Resume and the schedule editor's Save. `save` gets the schedule to save:
    /// moved to its next date from today, or as it was. Same kind of question as Reconcile's "The prior balance doesn't match";
    /// Resume From Today is first, the default.
    func missedEntriesDialog(_ ask: Binding<MissedEntries?>, save: @escaping (MissedEntries, ScheduleInput) -> Void) -> some View {
        confirmationDialog("Enter \(ask.wrappedValue?.count ?? 0) missed entries?", isPresented: Binding(isSet: ask)) {
            if let c = ask.wrappedValue {
                Button("Resume From Today") {
                    var resumed = c.input
                    resumed.nextDue = scheduleDueFrom(s: c.input, today: c.today)
                    save(c, resumed)
                }
                Button("Enter All \(c.count)") { save(c, c.input) }
                Button("Cancel", role: .cancel) {}
            }
        } message: {
            if let c = ask.wrappedValue {
                Text("This schedule was due on \(Format.date(c.input.nextDue)) and hasn’t been entered since. Resume From Today skips the missed entries; the next one is \(Format.date(scheduleDueFrom(s: c.input, today: c.today))).")
            }
        }
    }

    /// "Delete “Rent”?" for a schedule, from the list's menu and from the editor.
    func deleteScheduleDialog<T>(name: String, isPresented: Binding<Bool>, presenting: T?, delete: @escaping (T) -> Void) -> some View {
        deleteDialog(name, isPresented: isPresented, presenting: presenting, message: "Entries it already made stay in the registers.", delete: delete)
    }
}
