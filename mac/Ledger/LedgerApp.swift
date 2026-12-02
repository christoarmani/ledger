import Sparkle
import SwiftUI

@main
struct LedgerApp: App {
    @State private var model = AppModel()
    private let updater = SPUStandardUpdaterController(startingUpdater: true, updaterDelegate: nil, userDriverDelegate: nil)
    /// A backup chosen for Restore, waiting for confirmation.
    @State private var restoreAsk: String?
    @AppStorage(TextSize.key) private var textSize = 1

    init() {
        // SPEC: check on every launch, not only when Sparkle's daily interval has passed. Silent unless there's an update.
        updater.updater.checkForUpdatesInBackground()
    }

    var body: some Scene {
        // One window only, so the same file can't be opened twice from this app.
        Window("Ledger", id: "main") {
            Group {
                if let p = model.pendingImport {
                    ImportCheckView(model: model, report: p.report)
                } else if model.file != nil {
                    MainView(model: model)
                } else {
                    FirstRunView(model: model)
                }
            }
            .font(TextSize.body(textSize))
            .controlSize(TextSize.controlSize(min(max(textSize, 0), 2)))
            .frame(minWidth: 640, minHeight: 420)
            .navigationTitle(model.fileName)
            .restoreConfirmation(model: model, path: $restoreAsk)
            .alert(model.alert ?? "", isPresented: Binding(get: { model.alert != nil }, set: { if !$0 { model.alert = nil } })) {}
        }
        .commands {
            CommandGroup(after: .appInfo) {
                Button("Check for Updates…") { updater.checkForUpdates(nil) }
            }
            CommandGroup(replacing: .newItem) {
                Button("Close File") { model.close() }
                    .keyboardShortcut("w", modifiers: [.command, .shift])
                    .disabled(model.file == nil)
            }
            CommandGroup(after: .newItem) {
                Divider()
                Button("Back Up Now…") { model.backUpNow() }.disabled(model.file == nil)
                Button("Export CSV…") { model.exporting = true }.disabled(model.file == nil)
                Button("Restore from Backup…") { restoreAsk = model.chooseBackupToRestore() }.disabled(model.file == nil)
            }
            CommandGroup(after: .toolbar) {
                Picker("Text Size", selection: $textSize) {
                    Text("Small").tag(0)
                    Text("Medium").tag(1)
                    Text("Large").tag(2)
                }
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

        Settings {
            BackupSettings(model: model)
        }

        WindowGroup("Reconcile", id: "reconcile", for: Int64.self) { $accountId in
            if let accountId { ReconcileWindow(model: model, accountId: accountId) }
        }
    }
}
