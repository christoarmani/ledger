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
    /// Quitting during the balance check after an import removes the unfinished file, as Cancel does.
    func applicationWillTerminate(_ notification: Notification) { model?.cancelImport() }

    /// Home and End move the cursor to the start and end of a text box, as on Windows and in Quicken; macOS only scrolls
    /// (Chris, 2026-12-05). Shift extends the selection. Lists and tables keep their own Home and End.
    func applicationDidFinishLaunching(_ notification: Notification) {
        NSEvent.addLocalMonitorForEvents(matching: .keyDown) { e in
            guard let key = e.specialKey, key == .home || key == .end,
                  e.modifierFlags.intersection([.command, .control, .option]).isEmpty,
                  let t = e.window?.firstResponder as? NSTextView, t.isFieldEditor else { return e }
            let shift = e.modifierFlags.contains(.shift)
            switch (key == .home, shift) {
            case (true, false): t.moveToBeginningOfDocument(nil)
            case (true, true): t.moveToBeginningOfDocumentAndModifySelection(nil)
            case (false, false): t.moveToEndOfDocument(nil)
            case (false, true): t.moveToEndOfDocumentAndModifySelection(nil)
            }
            return nil
        }
    }
}

@main
struct LedgerApp: App {
    @NSApplicationDelegateAdaptor private var delegate: AppDelegate
    @State private var model = AppModel()
    private let updates: UpdateStatus
    private let updater: SPUStandardUpdaterController
    /// A backup chosen for Restore, waiting for confirmation.
    @State private var restoreAsk: String?
    @AppStorage(TextSize.key) private var textSize = 1
    @AppStorage(DateStyle.key) private var dateStyle = 0
    @AppStorage(AppearancePreference.key) private var appearance = AppearancePreference.system
    @AppStorage(showReconciledKey) private var showReconciled = true
    @AppStorage(showClosedKey) private var showClosed = false
    @AppStorage(greenDepositsKey) private var greenDeposits = true

    init() {
        updates = UpdateStatus()  // Sparkle holds its delegate weakly
        updater = SPUStandardUpdaterController(startingUpdater: true, updaterDelegate: updates, userDriverDelegate: nil)
        updates.watch(updater.updater)
        // SPEC: check on every launch, not only when Sparkle's daily interval has passed. Silent unless there's an update.
        // Settings > General > Check for updates automatically turns this off too.
        if updater.updater.automaticallyChecksForUpdates { updater.updater.checkForUpdatesInBackground() }
    }

    var body: some Scene {
        // One window only, so the same file can't be opened twice from this app.
        Window("Ledger", id: "main") {
            Group {
                if let file = model.file {
                    MainView(model: model).id(ObjectIdentifier(file))  // nothing picked in one file carries over to the next
                } else {
                    // The same minimum size as with a file open (N16).
                    FirstRunView(model: model).textControlSize()
                }
            }
            .font(TextSize.body(textSize))
            .frame(minWidth: 640, minHeight: 420)
            .navigationTitle(model.fileName)
            .opensImportWindow(model: model)
            #if DEBUG
            .modifier(DebugOpensReports())
            #endif
            .onAppear { delegate.model = model }
            .onChange(of: appearance, initial: true) { appearance.apply() }
            .restoreConfirmation(model: model, path: $restoreAsk)
            .sheet(isPresented: Binding(get: { model.importing }, set: { _ in })) {
                ProgressView("Importing from Quicken…").padding().interactiveDismissDisabled()
            }
            // Not Binding(isSet:): SyncedAsk holds a closure, so it isn't Sendable.
            .confirmationDialog(
                "This folder is synced by \(model.syncedAsk?.service ?? "")",
                isPresented: Binding(get: { model.syncedAsk != nil }, set: { if !$0 { model.syncedAsk = nil } }), presenting: model.syncedAsk
            ) { s in
                Button(s.goAhead, action: s.then)
                Button("Cancel", role: .cancel) {}
            } message: { _ in
                Text("Syncing can damage a Ledger file. A folder that isn’t synced, like Ledger in your home folder, is safer.")
            }
            .confirmationDialog("Enter \((model.longCatchUp ?? 0).formatted()) scheduled \(model.longCatchUp == 1 ? "entry" : "entries")?",
                                isPresented: Binding(isSet: Bindable(model).longCatchUp), presenting: model.longCatchUp) { n in
                Button("Not Now", role: .cancel) {}.keyboardShortcut(.defaultAction)
                Button("Enter Them") { model.runDueSchedules(confirmed: n); model.changed() }
            } message: { _ in
                Text("Your computer’s date is \(Format.longDate(Date())). If that’s wrong, correct it first and open Ledger again.")
            }
            .modelAlert(model, window: "main")
        }
        .commands {
            CommandGroup(replacing: .appInfo) {
                // The standard panel, with the core's version where the build number would be.
                Button("About Ledger") { NSApp.orderFrontStandardAboutPanel(options: [.version: "core \(coreVersion())"]) }
            }
            CommandGroup(after: .appInfo) {
                Button("Check for Updates…") { updater.checkForUpdates(nil) }
            }
            CommandGroup(replacing: .newItem) {
                // Not while an import is running or waiting for its balance check.
                Group {
                    Button("New File…", action: model.newFile)
                    Button("Open File…", action: model.openFile).keyboardShortcut("o")
                    Button("Import from Quicken…", action: model.importFile)
                }
                .disabled(model.importing || model.pendingImport != nil)
                ImportStatementButton()
                Divider()
                Button("New Account…") { model.creatingAccount = true }.disabled(model.file == nil)
                Button("Move Accounts…") { model.leaving { model.movingAccounts = true } }.disabled(model.file == nil)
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
                TextSizePicker(title: "Text Size")
                Toggle("Show Deposits in Green", isOn: $greenDeposits)
                Toggle("Show Reconciled Dates", isOn: $showReconciled)
                Toggle("Show Closed Accounts", isOn: $showClosed)
            }
            CommandMenu("Account") { AccountMenu(typing: model.typing) }
            CommandMenu("Manage") { ManageMenu(model: model) }
            CommandMenu("Reports") { ReportsMenu(model: model) }
            CommandGroup(replacing: .undoRedo) {
                // Named after the change in the file, greyed when there is none. While typing it may undo the typing, so it is plain "Undo".
                Button(model.undoesTyping || model.undoLabel?.isEmpty != false ? "Undo" : "Undo \(model.undoLabel ?? "")") {
                    // While a field is being typed in, Undo stays in the field and stops there (N4); otherwise it undoes
                    // the last saved change in the file.
                    if model.undoesTyping {
                        if let um = NSApp.keyWindow?.firstResponder?.undoManager, um.canUndo, NSApp.keyWindow?.firstResponder is NSTextView {
                            um.undo()
                        } else {
                            NSSound.beep()
                        }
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
                .disabled(!model.undoesTyping && model.undoLabel == nil)
            }
        }

        Settings {
            SettingsView(model: model, updater: updater, updates: updates)
                .modelAlert(model, window: "settings")
        }

        // Scheduled, Payees and Categories: one window with its own sidebar, opened from the Manage menu.
        Window("Manage", id: "manage") {
            Group {
                if let file = model.file {
                    ManageView(model: model).id(ObjectIdentifier(file))
                } else {
                    ContentUnavailableView("No File Open", systemImage: "doc", description: Text("Open a file in the main window."))
                }
            }
            .id(dateStyle)  // rebuilt so every date follows Settings > Date format
            .font(TextSize.body(textSize))
            .frame(minWidth: 640, minHeight: 420)
            .modelAlert(model, window: "manage")
        }
        .windowToolbarStyle(.unifiedCompact)  // short title bar with a small title, like Settings (Chris, 2026-12-04)
        .defaultSize(width: 1170, height: 600)  // Chris's pick (2026-12-04); also wide enough for Scheduled's columns
        .restorationBehavior(.disabled)  // launch opens only the main window (Chris, 2026-12-04)
        .commandsRemoved()  // opens from the Manage menu, not the Window menu

        // Itemized Categories and Account Balances: one window like Manage, opened from the Reports menu.
        Window("Reports", id: "reports") {
            Group {
                if let file = model.file {
                    ReportsView(model: model).id(ObjectIdentifier(file))
                } else {
                    ContentUnavailableView("No File Open", systemImage: "doc", description: Text("Open a file in the main window."))
                }
            }
            .id(dateStyle)
            .font(TextSize.body(textSize))
            .frame(minWidth: 760, minHeight: 420)
            .modelAlert(model, window: "reports")
        }
        .windowToolbarStyle(.unifiedCompact)
        .defaultSize(width: 1100, height: 700)
        .restorationBehavior(.disabled)
        .commandsRemoved()

        WindowGroup("Reconcile", id: "reconcile", for: Int64.self) { $accountId in
            if let accountId { ReconcileWindow(model: model, accountId: accountId).id(dateStyle).font(TextSize.body(textSize)).modelAlert(model, window: "reconcile") }
        }
        .restorationBehavior(.disabled)

        // A card statement's lines, from File > Import Statement, the card's toolbar or sidebar menu, or a CSV dropped on its register.
        WindowGroup("Import Statement", id: "statement", for: StatementFile.self) { $request in
            if let request { StatementImportWindow(model: model, request: request).font(TextSize.body(textSize)).modelAlert(model, window: "statement") }
        }
        .defaultSize(width: 1100, height: 700)  // room for a month of charges and their whole bank names
        .restorationBehavior(.disabled)
        .commandsRemoved()

        // The balance check after an import, beside the main window so it can sit next to Quicken.
        Window("Import from Quicken", id: "import") {
            ImportWindow(model: model).font(TextSize.body(textSize))
        }
        .defaultSize(width: 560, height: 580)
        .windowResizability(.contentSize)
        .restorationBehavior(.disabled)
        .commandsRemoved()  // opens only from an import, not from the Window menu
    }
}
