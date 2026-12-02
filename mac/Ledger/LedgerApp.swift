import SwiftUI

@main
struct LedgerApp: App {
    @State private var model = AppModel()

    var body: some Scene {
        // One window only, so the same file can't be opened twice from this app.
        Window("Ledger", id: "main") {
            Group {
                if model.file != nil {
                    Text("\(model.fileName) is open")  // the main window arrives in M3.2
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    FirstRunView(model: model)
                }
            }
            .frame(minWidth: 640, minHeight: 420)
            .navigationTitle(model.fileName)
            .alert(model.alert ?? "", isPresented: Binding(get: { model.alert != nil }, set: { if !$0 { model.alert = nil } })) {}
        }
        .commands {
            CommandGroup(replacing: .newItem) {
                Button("Close File") { model.close() }
                    .keyboardShortcut("w", modifiers: [.command, .shift])
                    .disabled(model.file == nil)
            }
        }
    }
}
