import Sparkle
import SwiftUI

/// Quitting closes the entry being edited, asking first if it was changed.
final class AppDelegate: NSObject, NSApplicationDelegate {
    weak var model: AppModel?
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        var ok = false
        model?.leaving { ok = true }
        // A save that asks about a reconciled entry finishes later; quitting then takes a second Quit.
        return ok || model == nil ? .terminateNow : .terminateCancel
    }
}

@main
struct LedgerApp: App {
    @NSApplicationDelegateAdaptor private var delegate: AppDelegate
    @State private var model = AppModel()
    private let updater = SPUStandardUpdaterController(startingUpdater: true, updaterDelegate: nil, userDriverDelegate: nil)
    /// A backup chosen for Restore, waiting for confirmation.
    @State private var restoreAsk: String?
    @AppStorage(TextSize.key) private var textSize = 1
    @AppStorage(DateStyle.key) private var dateStyle = 0
    @AppStorage(showReconciledKey) private var showReconciled = true
    @AppStorage(showClosedKey) private var showClosed = false

    init() {
        // SPEC: check on every launch, not only when Sparkle's daily interval has passed. Silent unless there's an update.
        updater.updater.checkForUpdatesInBackground()
    }

    var body: some Scene {
        // One window only, so the same file can't be opened twice from this app.
        Window("Ledger", id: "main") {
            Group {
                if let p = model.pendingImport {
                    ImportCheckView(model: model, report: p.report).textControlSize()
                } else if model.file != nil {
                    MainView(model: model)
                } else {
                    FirstRunView(model: model).textControlSize()
                }
            }
            .font(TextSize.body(textSize))
            .frame(minWidth: 640, minHeight: 420)
            .navigationTitle(model.fileName)
            .onAppear { delegate.model = model }
            .restoreConfirmation(model: model, path: $restoreAsk)
            .alert(model.alert ?? "", isPresented: Binding(get: { model.alert != nil }, set: { if !$0 { model.alert = nil } })) {}
        }
        .commands {
            CommandGroup(after: .appInfo) {
                Button("Check for Updates…") { updater.checkForUpdates(nil) }
            }
            CommandGroup(replacing: .newItem) {
                Button("New Account…") { model.creatingAccount = true }.disabled(model.file == nil)
                Button("Close File") { model.leaving { model.close() } }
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
                // The pages are rebuilt, so a half-typed entry is asked about and an open sheet comes first.
                Picker("Date Format", selection: Binding(get: { dateStyle }, set: { new in
                    guard new != dateStyle else { return }
                    guard !NSApp.windows.contains(where: { $0.attachedSheet != nil }) else { NSSound.beep(); return }
                    model.leaving { dateStyle = new }
                })) {
                    ForEach(DateStyle.allCases, id: \.rawValue) { Text($0.hint).tag($0.rawValue) }
                }
                Toggle("Show Reconciled Dates", isOn: $showReconciled)
                Toggle("Show Closed Accounts", isOn: $showClosed)
            }
            CommandGroup(replacing: .undoRedo) {
                Button("Undo") {
                    // Typing in a field undoes there first; otherwise undo the last saved change in the file.
                    if let um = NSApp.keyWindow?.firstResponder?.undoManager, um.canUndo, NSApp.keyWindow?.firstResponder is NSTextView {
                        um.undo()
                    } else {
                        let undo = {
                            model.run { file in
                                do { try file.undo() } catch LedgerError.NothingToUndo { NSSound.beep() }
                            }
                        }
                        if let before = model.beforeUndo { before(undo) } else { undo() }
                    }
                }
                .keyboardShortcut("z")
            }
        }

        Settings {
            BackupSettings(model: model)
        }

        WindowGroup("Reconcile", id: "reconcile", for: Int64.self) { $accountId in
            if let accountId { ReconcileWindow(model: model, accountId: accountId).id(dateStyle) }
        }
    }
}
