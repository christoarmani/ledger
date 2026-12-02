import SwiftUI

/// Wireframes 7 and 8: what schedules entered this month, and every schedule. Replaces the register.
struct ScheduledView: View {
    let model: AppModel
    /// Double-click on This Month jumps to that entry's account.
    let openAccount: (Int64) -> Void
    private enum Tab { case month, all }
    @State private var tab = Tab.month
    @State private var month = Calendar.current.dateComponents([.year, .month], from: Date())
    @State private var entered: MonthSchedules?
    @State private var schedules: [Schedule] = []
    @State private var editing: Schedule?
    @State private var creating = false

    private var monthTitle: String {
        Calendar.current.date(from: month).map { $0.formatted(.dateTime.month(.wide).year()) } ?? ""
    }
    private func accountName(_ id: Int64) -> String { model.accounts.first { $0.id == id }?.name ?? "" }

    var body: some View {
        VStack(spacing: 0) {
            if tab == .month { monthTable } else { allTable }
        }
        .toolbar {
            ToolbarItem(placement: .principal) {
                Picker("Show", selection: $tab) {
                    Text("This Month").tag(Tab.month)
                    Text("All").tag(Tab.all)
                }
                .pickerStyle(.segmented)
                .labelsHidden()
            }
            ToolbarItem {
                Button("New Schedule…", systemImage: "plus") { creating = true }.help("New Schedule")
            }
        }
        .task(id: "\(model.revision) \(month.year ?? 0) \(month.month ?? 0)") { reload() }
        .sheet(isPresented: $creating) { ScheduleEditor(model: model, schedule: nil) }
        .sheet(item: $editing) { ScheduleEditor(model: model, schedule: $0) }
    }

    private var monthTable: some View {
        VStack(spacing: 0) {
            HStack {
                Button("Previous Month", systemImage: "chevron.left") { shift(-1) }.labelStyle(.iconOnly)
                Text(monthTitle).font(.headline).frame(minWidth: 140)
                Button("Next Month", systemImage: "chevron.right") { shift(1) }.labelStyle(.iconOnly)
                Spacer()
            }
            .padding(12)
            Table(entered?.transactions ?? []) {
                TableColumn("Date") { t in Text(Format.date(t.date)) }.width(90)
                TableColumn("Name") { t in Text(t.payee) }
                TableColumn("Account") { t in Text(accountName(t.accountId)) }
                TableColumn("Payment") { t in amount(t.amountCents < 0 ? -t.amountCents : nil) }.width(100)
                TableColumn("Deposit") { t in amount(t.amountCents > 0 ? t.amountCents : nil) }.width(100)
            }
            .contextMenu(forSelectionType: Txn.ID.self) { _ in } primaryAction: { ids in
                if let t = entered?.transactions.first(where: { ids.contains($0.id) }) { openAccount(t.accountId) }
            }
            Divider()
            HStack(spacing: 24) {
                Spacer()
                LabeledContent("Payments", value: Format.money(-(entered?.paymentsCents ?? 0)))
                LabeledContent("Deposits", value: Format.money(entered?.depositsCents ?? 0))
            }
            .padding(12)
        }
        .monospacedDigit()
    }

    private var allTable: some View {
        Table(schedules) {
            TableColumn("Name") { s in Text(s.input.name) }
            TableColumn("Type") { s in Text(s.input.kind.capitalized) }.width(80)
            TableColumn("Frequency") { s in Text(ScheduleEditor.frequencyName(s.input.frequency)) }.width(110)
            TableColumn("Next Due") { s in Text(s.input.active ? Format.date(s.input.nextDue) : "Paused") }.width(90)
            TableColumn("Amount") { s in amount(s.amountCents) }.width(100)
        }
        .monospacedDigit()
        .contextMenu(forSelectionType: Int64.self) { _ in } primaryAction: { ids in
            editing = schedules.first { ids.contains($0.id) }
        }
    }

    private func amount(_ cents: Int64?) -> some View {
        Text(cents.map(Format.money) ?? "").frame(maxWidth: .infinity, alignment: .trailing)
    }

    private func shift(_ by: Int) {
        guard let d = Calendar.current.date(from: month), let n = Calendar.current.date(byAdding: .month, value: by, to: d) else { return }
        month = Calendar.current.dateComponents([.year, .month], from: n)
    }

    private func reload() {
        guard let file = model.file else { return }
        do {
            entered = try file.schedulesThisMonth(year: Int32(month.year ?? 2026), month: UInt32(month.month ?? 1))
            schedules = try file.schedules().sorted { $0.input.nextDue < $1.input.nextDue }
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
    @State private var error: String?
    @State private var confirmDelete = false

    struct Line: Identifiable {
        let id = UUID()
        var account: Int64 = 0
        var payee = ""
        var category = ""
        var amount = ""
        /// A line read from the file with more than one split; kept as is (the editor shows its total).
        var keptSplits: [SplitInput]?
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
        VStack(spacing: 0) {
            Text(schedule == nil ? "New Schedule" : "Edit Schedule").font(.headline)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding([.horizontal, .top], 20)
            Form {
                TextField("Name", text: $name)
                Picker("Type", selection: $kind) {
                    Text("Bill").tag("bill")
                    Text("Income").tag("income")
                    Text("Group").tag("group")
                }
                .pickerStyle(.segmented)
                Picker("Frequency", selection: $frequency) {
                    ForEach([Frequency.weekly, .biweekly, .monthly, .quarterly, .yearly], id: \.self) { Text(Self.frequencyName($0)).tag($0) }
                }
                TextField("Next due", text: $nextDue)
                Toggle("Active", isOn: $active)
                Section(kind == "group" ? "Lines" : "Entry") {
                    Grid(alignment: .leading, horizontalSpacing: 8, verticalSpacing: 6) {
                        GridRow {
                            Text("Account"); Text("Payee"); Text("Category"); Text("Amount").gridColumnAlignment(.trailing)
                        }
                        .font(.subheadline).foregroundStyle(.secondary)
                        ForEach($lines) { $l in
                            GridRow {
                                Picker("Account", selection: $l.account) {
                                    ForEach(open, id: \.id) { Text($0.name).tag($0.id) }
                                }
                                .labelsHidden().frame(width: 130)
                                TextField("Payee", text: $l.payee, prompt: Text("Payee")).labelsHidden()
                                TextField("Category", text: $l.category, prompt: Text(l.keptSplits == nil ? "Category" : "--Split--"))
                                    .labelsHidden().disabled(l.keptSplits != nil)
                                TextField("Amount", text: $l.amount, prompt: Text("Amount")).labelsHidden().frame(width: 96).multilineTextAlignment(.trailing)
                                    .disabled(l.keptSplits != nil)
                            }
                        }
                    }
                    .monospacedDigit()
                }
                if let error { Text(error).foregroundStyle(.red) }
            }
            .formStyle(.grouped)
            .onChange(of: kind) { old, new in
                // Group amounts carry their sign; Bill and Income amounts are typed without one.
                if old == "bill" && new == "group" { flipAmounts { -abs($0) } }
                if old == "income" && new == "group" { flipAmounts { abs($0) } }
                if old == "group" && new != "group" { flipAmounts { abs($0) } }
                fitLines()
            }
            .onChange(of: lines.last?.payee ?? "x") { fitLines() }
            .onChange(of: lines.last?.amount ?? "x") { fitLines() }
            Divider()
            HStack {
                if schedule != nil {
                    Button("Delete Schedule", role: .destructive) { confirmDelete = true }
                }
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Save", action: save)
                    .keyboardShortcut(.defaultAction)
                    .buttonStyle(.borderedProminent)
            }
            .padding(20)
        }
        .frame(width: 640)
        .onAppear(perform: load)
        .confirmationDialog("Delete “\(name)”?", isPresented: $confirmDelete) {
            Button("Delete Schedule", role: .destructive) {
                if let s = schedule { model.run { try $0.deleteSchedule(id: s.id) } }
                dismiss()
            }
        } message: {
            Text("Entries it already made stay in the registers.")
        }
    }

    private func load() {
        if let file = model.file { maps = (try? RegisterState.categoryMaps(file)) ?? maps }
        guard let s = schedule else { lines = [Line(account: open.first?.id ?? 0)]; return }
        name = s.input.name; frequency = s.input.frequency
        nextDue = Format.date(s.input.nextDue); active = s.input.active
        lines = s.input.lines.map { l in
            let total = l.splits.reduce(0) { $0 + $1.amountCents }
            var line = Line(account: l.accountId, payee: l.payee, amount: Format.money(s.input.kind == "group" ? total : abs(total)))
            if l.splits.count == 1, let sp = l.splits.first {
                line.category = sp.transferAccountId.flatMap { maps.1[$0] } ?? sp.categoryId.flatMap { maps.0[$0] } ?? ""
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
            if lines.count > 1 { lines = Array(lines.prefix(1)) }
            return
        }
        if lines.last.map({ !$0.payee.isEmpty || !$0.amount.isEmpty }) ?? true {
            lines.append(Line(account: lines.last?.account ?? open.first?.id ?? 0))
        }
    }

    private func save() {
        let n = name.trimmingCharacters(in: .whitespaces)
        guard !n.isEmpty else { error = "Enter a name."; return }
        guard let due = Format.iso(nextDue) else { error = "Enter the next due date as M/D/YYYY."; return }
        var out: [ScheduleLine] = []
        for l in lines where !(l.payee.isEmpty && l.amount.isEmpty && l.category.isEmpty) {
            if let kept = l.keptSplits {
                out.append(ScheduleLine(accountId: l.account, payee: l.payee, chkNo: "", memo: "", splits: kept)); continue
            }
            guard var cents = parseMoney(text: l.amount), cents != 0 else { error = "Enter an amount for \(l.payee.isEmpty ? "each line" : l.payee)."; return }
            // Bill amounts are payments and Income amounts deposits, whatever sign was typed; Group lines keep their sign.
            if kind == "bill" { cents = -abs(cents) } else if kind == "income" { cents = abs(cents) }
            var split = SplitInput(categoryId: nil, transferAccountId: nil, amountCents: cents, memo: "")
            let cat = l.category.trimmingCharacters(in: .whitespaces)
            if cat.hasPrefix("[") {
                guard let a = maps.3[cat.lowercased()] else { error = "There's no account named \(cat)."; return }
                split.transferAccountId = a
            } else if !cat.isEmpty {
                guard let c = maps.2[cat.lowercased()] else { error = "There's no category named \(cat)."; return }
                split.categoryId = c
            }
            out.append(ScheduleLine(accountId: l.account, payee: l.payee, chkNo: "", memo: "", splits: [split]))
        }
        guard !out.isEmpty else { error = "Add at least one line."; return }
        // anchor_day: the due date's day, so "the 31st" stays the last day in short months.
        let day = UInt32(due.suffix(2)) ?? 1
        let input = ScheduleInput(name: n, kind: kind, frequency: frequency, anchorDay: day, nextDue: due, active: active, lines: out)
        guard let file = model.file else { return }
        do {
            if let s = schedule { try file.editSchedule(id: s.id, input: input) } else { _ = try file.createSchedule(input: input) }
            // A schedule due today or earlier is entered right away, as it would be at the next launch.
            model.runDueSchedules()
            model.changed()
            dismiss()
        } catch {
            self.error = AppModel.message(error)
        }
    }
}
