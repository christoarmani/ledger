import SwiftUI

/// Wireframe 3. Lines are typed in the entry's own direction (a payment's lines as positive amounts);
/// Done is allowed only when Remaining is 0.00. For an entry that is already split the total follows the lines (N1).
/// Cancel leaves the entry as it was.
struct SplitEditor: View {
    let reg: RegisterState
    /// Called with the new lines (amounts signed from the account's point of view).
    let onDone: ([SplitInput]) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var lines: [Line] = []
    @State private var error: String?

    struct Line: Identifiable {
        let id = UUID()
        var category = ""
        var memo = ""
        var amount = ""
    }

    /// −1 for a payment, +1 for a deposit.
    private var sign: Int64 { reg.draft.deposit.isEmpty ? -1 : 1 }
    /// The entry's total as typed; nil when no amount was typed or the entry is already split (the total then follows the lines).
    private var total: Int64? {
        guard reg.draft.keptSplits == nil else { return nil }
        let s = reg.draft.deposit.isEmpty ? reg.draft.payment : reg.draft.deposit
        return s.isEmpty ? nil : parseMoney(text: s)
    }
    private var sum: Int64? { RegisterState.splitSum(lines.map(\.amount)) }
    private var remaining: Int64? { sum.map { (total ?? $0) - $0 } }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text("Split: \(reg.draft.payee.isEmpty ? "New Entry" : reg.draft.payee)").font(.headline)
                Spacer()
                Text("Total \(Format.money(total ?? sum ?? 0))").monospacedDigit().foregroundStyle(.secondary)
            }
            .padding([.horizontal, .top], 20)
            .padding(.bottom, 12)

            ScrollView {
                Grid(alignment: .leading, horizontalSpacing: 8, verticalSpacing: 6) {
                    GridRow {
                        Text("Category"); Text("Memo"); Text("Amount").gridColumnAlignment(.trailing)
                    }
                    .font(.subheadline).foregroundStyle(.secondary)
                    ForEach($lines) { $l in
                        GridRow {
                            SuggestField(title: "Category", text: $l.category, names: reg.boxNames.all, pick: reg.boxNames.pick, parts: true).frame(width: Col.category)
                            TextField("Memo", text: $l.memo)
                            TextField("Amount", text: $l.amount).moneyField($l.amount).frame(width: Col.amount).multilineTextAlignment(.trailing)
                        }
                    }
                }
                .textFieldStyle(.roundedBorder)
                .monospacedDigit()
                .padding(.horizontal, 20)
            }
            .frame(minHeight: 160, maxHeight: 320)
            .onChange(of: lines.last?.category ?? "x") { addBlankLineIfNeeded() }
            .onChange(of: lines.last?.amount ?? "x") { addBlankLineIfNeeded() }

            if error != nil { ErrorLine(error).frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 20) }
            Divider().padding(.top, 12)
            SheetFooter(main: "Done", disabled: remaining != 0, action: done) {
                Text("Remaining \(remaining.map(Format.money) ?? "—")").monospacedDigit()
                    .foregroundStyle(remaining == 0 ? Color.secondary : Color.red)
            }
        }
        .frame(width: 640)
        .onAppear(perform: load)
    }

    private func load() {
        if let kept = reg.draft.keptSplits {
            lines = kept.map { s in
                Line(category: RegisterState.categoryText(category: s.categoryId, transfer: s.transferAccountId, reg.categoryNames, reg.transferNames),
                     memo: s.memo, amount: Format.money(s.amountCents * sign))
            }
        } else if !reg.draft.category.isEmpty || total != nil {
            lines = [Line(category: reg.draft.category, amount: total.map(Format.money) ?? "")]
        }
        addBlankLineIfNeeded()
    }

    private func addBlankLineIfNeeded() {
        if lines.last.map({ !$0.category.isEmpty || !$0.amount.isEmpty }) ?? true { lines.append(Line()) }
    }

    private func done() {
        var out: [SplitInput] = []
        for l in lines where !(l.category.isEmpty && l.amount.isEmpty && l.memo.isEmpty) {
            var s = SplitInput(categoryId: nil, transferAccountId: nil, amountCents: (parseMoney(text: l.amount) ?? 0) * sign, memo: l.memo)
            do { try s.setCategory(l.category, reg.categoryIds, reg.transferIds) } catch { self.error = error.message; return }
            out.append(s)
        }
        guard !out.isEmpty else { error = "Add at least one line."; return }
        onDone(out)
        dismiss()
    }
}

/// Wireframe 4. From is always the account on screen. To starts as the account last used from there (kept in the file).
struct TransferMoneySheet: View {
    let model: AppModel
    let from: Account
    @Environment(\.dismiss) private var dismiss
    @State private var to: Int64 = 0
    @State private var amount = ""
    @State private var date = Format.today()
    @State private var memo = ""
    @State private var error: String?

    private var others: [Account] { model.accounts.filter { !$0.closed && $0.id != from.id } }
    private var key: String { "transfer.to.\(from.id)" }

    var body: some View {
        FormSheet(title: "Transfer Money", error: error, main: "Transfer", disabled: to == 0 || (parseMoney(text: amount) ?? 0) <= 0 || Format.iso(date) == nil, action: {
            guard let cents = parseMoney(text: amount), let iso = Format.iso(date) else { return }
            error = model.tried {
                try $0.setSetting(key: key, value: String(to))
                _ = try $0.transferMoney(from: from.id, to: to, amountCents: cents, date: iso, memo: memo)
            }
            if error == nil { dismiss() }
        }) {
            LabeledContent("From", value: from.name)
            Picker("To", selection: $to) { ForEach(others, id: \.id) { Text($0.name).tag($0.id) } }
            TextField("Amount", text: $amount).moneyField($amount)
            TextField("Date", text: $date)
            TextField("Memo", text: $memo)
        }
        .onAppear {
            // The last one may have been closed since; then it's the first in the list.
            let last = (try? model.file?.setting(key: key)).flatMap { Int64($0) }
            to = (others.first { $0.id == last } ?? others.first)?.id ?? 0
        }
    }
}
