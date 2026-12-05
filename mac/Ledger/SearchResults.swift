import SwiftUI

/// Wireframe 12: Search across all accounts, shown in place of the register. Double-click jumps to the entry.
struct SearchResults: View {
    let model: AppModel
    let query: String
    @State private var hits: [SearchHit] = []
    @State private var searched: String?  // the query hits belong to; "No Results" waits for it

    var body: some View {
        Table(hits) {
            TableColumn("Date") { h in Text(Format.date(h.txn.date)) }.width(Col.date).alignment(.trailing)
            TableColumn("Account") { h in Text(h.accountName) }.width(min: 80, ideal: 120)
            TableColumn("Chk #") { h in Text(h.txn.chkNo) }.width(Col.chk)
            TableColumn("Payee") { h in Text(h.txn.payee) }
            TableColumn("Memo") { h in Text(h.txn.memo) }
            TableColumn("Amount") { h in MoneyCell(h.txn.amountCents) }
                .width(Col.amount)
        }
        .monospacedDigit()
        .contextMenu(forSelectionType: Int64.self) { _ in } primaryAction: { ids in
            if let h = hits.first(where: { ids.contains($0.id) }) {
                model.leaving { model.jump = .init(accountId: h.txn.accountId, txnId: h.txn.id) }
            }
        }
        .overlay {
            if hits.isEmpty && searched == query && !query.trimmingCharacters(in: .whitespaces).isEmpty { ContentUnavailableView.search(text: query) }
        }
        .safeAreaInset(edge: .bottom) {
            if !hits.isEmpty {
                Text(hits.count == 1 ? "1 found" : "\(hits.count) found").foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .trailing).padding(8).background(.bar)
            }
        }
        .task(id: "\(model.revision) \(query)") {
            // Waits for a pause in typing; the next key cancels this one.
            guard (try? await Task.sleep(for: .milliseconds(200))) != nil, let file = model.file else { return }
            do { hits = try file.search(query: query, accountId: nil); searched = query } catch { model.alert = AppModel.message(error) }
        }
    }
}

extension SearchHit: Identifiable { public var id: Int64 { txn.id } }
