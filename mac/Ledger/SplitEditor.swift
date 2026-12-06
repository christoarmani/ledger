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
            // The shared sheet title (N12), with the total at the far end.
            SheetTitle(title: "Split: \(reg.draft.payee.isEmpty ? "New Entry" : reg.draft.payee)") {
                Text("Total \(Format.money(total ?? sum ?? 0))").monospacedDigit().foregroundStyle(.secondary)
            }
            .padding(.bottom, underHeader)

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

/// Wireframe 4. From and To start as the last transfer's until Ledger quits, else From is the account on screen; both can be changed (Chris, 2026-12-05).
/// To starts as the account last used from there (kept in the file). With `payCents` it is Pay Credit Card after a
/// card's reconcile: the card is To, the statement balance the amount, From the account last used to pay it.
struct TransferMoneySheet: View {
    let model: AppModel
    let account: Account
    var payCents: Int64?
    /// After a card's reconcile: Record Payment finishes it first (with an adjustment if true); Cancel leaves it unfinished.
    var finishReconcile: Bool?
    @Environment(\.dismiss) private var dismiss
    /// The reconcile finished but the transfer failed: a second Record Payment doesn't finish it again.
    @State private var reconciled = false
    @State private var from: Int64 = 0
    @State private var to: Int64 = 0
    @State private var amount = ""
    /// Like a new register entry: the date of the last new entry or transfer saved, else today (Chris, 2026-12-05).
    @State private var date = RegisterState.lastNewDate.map(Format.date) ?? Format.today()
    @State private var memo = ""
    @State private var error: String?
    /// The last transfer's From and To, so a batch of them needs no picking (Chris, 2026-12-05). In memory only: a restart forgets it.
    private static var lastPair: (from: Int64, to: Int64)?

    /// Open accounts, and the one on screen even if it is closed, as before.
    private var open: [Account] { model.accounts.filter { !$0.closed || $0.id == account.id } }
    private var payFromKey: String { "transfer.payFrom.\(account.id)" }

    var body: some View {
        FormSheet(title: payCents == nil ? "Transfer Money" : "Pay \(account.name)", error: error, main: payCents == nil ? "Transfer" : "Record Payment",
                  disabled: from == 0 || to == 0 || from == to || (parseMoney(text: amount) ?? 0) <= 0 || Format.iso(date) == nil, action: {
            guard let cents = parseMoney(text: amount), let iso = Format.iso(date) else { return }
            error = model.tried {
                if let adjust = finishReconcile, !reconciled {
                    try $0.finishReconcile(accountId: account.id, createAdjustment: adjust)
                    reconciled = true
                }
                try $0.setSetting(key: payCents == nil ? "transfer.to.\(from)" : payFromKey, value: String(payCents == nil ? to : from))
                _ = try $0.transferMoney(from: from, to: to, amountCents: cents, date: iso, memo: memo)
            }
            guard error == nil else { return }
            RegisterState.lastNewDate = iso == Format.todayIso() ? nil : iso
            if payCents == nil { Self.lastPair = (from, to) }
            dismiss()
        }) {
            Picker("From", selection: $from) { ForEach(open, id: \.id) { Text($0.name).tag($0.id) } }
            Picker("To", selection: $to) { ForEach(open, id: \.id) { Text($0.name).tag($0.id) } }
            TextField("Amount", text: $amount).moneyField($amount)
            TextField("Date", text: $date)
                .onKeyPress(characters: CharacterSet(charactersIn: "+-=tT")) { k in date = shiftedDate(date, k.characters); return .handled }
            TextField("Memo", text: $memo)
        }
        .onAppear {
            if let p = payCents {
                to = account.id
                from = setting(payFromKey) ?? open.first { $0.id != account.id && $0.kind.hasChecks }?.id ?? 0
                amount = Format.money(p)
            } else if let p = Self.lastPair, open.contains(where: { $0.id == p.from }), open.contains(where: { $0.id == p.to }) {
                (from, to) = p
            } else {
                from = account.id
                to = lastTo(from)
            }
        }
        // A new From starts with the account last sent to from there, unless To is already set to another one.
        .onChange(of: from) { if payCents == nil, to == from { to = lastTo(from) } }
    }

    /// A saved account id, if that account is still open.
    private func setting(_ key: String) -> Int64? {
        let id = (try? model.file?.setting(key: key)).flatMap { Int64($0) }
        return open.first { $0.id == id }?.id
    }

    /// The last one may have been closed since; then it's the first in the list.
    private func lastTo(_ from: Int64) -> Int64 {
        setting("transfer.to.\(from)").flatMap { $0 == from ? nil : $0 } ?? open.first { $0.id != from }?.id ?? 0
    }
}
