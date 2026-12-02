import SwiftUI

@main
struct LedgerApp: App {
    var body: some Scene {
        // One window only, so the same file can't be opened twice from this app.
        Window("Ledger", id: "main") {
            Text("Ledger core \(coreVersion())")
                .frame(minWidth: 400, minHeight: 200)
        }
    }
}
