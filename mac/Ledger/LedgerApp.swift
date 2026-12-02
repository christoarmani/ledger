import SwiftUI

@main
struct LedgerApp: App {
    @State private var model = AppModel()

    var body: some Scene {
        // One window only, so the same file can't be opened twice from this app.
        Window("Ledger", id: "main") {
            Group {
                if model.file != nil {
                    MainView(model: model)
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
            CommandGroup(replacing: .undoRedo) {
                Button("Undo") {
                    // Typing in a field undoes there first; otherwise undo the last saved change in the file.
                    if let um = NSApp.keyWindow?.firstResponder?.undoManager, um.canUndo, NSApp.keyWindow?.firstResponder is NSTextView {
                        um.undo()
                    } else {
                        model.run { file in
                            do { try file.undo() } catch LedgerError.NothingToUndo { NSSound.beep() }
                        }
                    }
                }
                .keyboardShortcut("z")
            }
        }

        WindowGroup("Reconcile", id: "reconcile", for: Int64.self) { $accountId in
            if let accountId { ReconcileWindow(model: model, accountId: accountId) }
        }
    }
}
