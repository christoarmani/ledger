import SwiftUI

/// Wireframe 13: shown when no file is open.
struct FirstRunView: View {
    @Bindable var model: AppModel
    /// A file in a synced folder, waiting for the OK.
    @State private var synced: Synced?
    private struct Synced { let service: String; let goAhead: String; let then: () -> Void }

    /// Runs `then`, asking first when a sync service manages the folder.
    private func check(_ path: String, _ goAhead: String, then: @escaping () -> Void) {
        if let s = AppModel.syncService(for: path) { synced = Synced(service: s, goAhead: goAhead, then: then) } else { then() }
    }

    var body: some View {
        ContentUnavailableView {
            Label("Welcome to Ledger", systemImage: "book.closed")
        } description: {
            Text("Import your Quicken data, start a new file, or open one you already have.")
        } actions: {
            VStack(spacing: 8) {
                Button("Import from Quicken…") {
                    guard let qif = model.chooseQuickenExport(), let out = model.choosePathForNewFile() else { return }
                    check(out, "Import Here Anyway") { model.importFromQuicken(qif, to: out) }
                }
                Button("Create New File…") {
                    guard let path = model.choosePathForNewFile() else { return }
                    check(path, "Create Here Anyway") { model.create(path: path) }
                }
                .keyboardShortcut(.defaultAction)
                Button("Open Existing File…") {
                    guard let path = model.chooseExistingFile() else { return }
                    check(path, "Open Anyway") { model.open(path: path) }
                }
            }
            .frame(width: 220)
            .controlSize(.large)
        }
        .sheet(isPresented: Binding(get: { model.importing }, set: { _ in })) {
            ProgressView("Importing from Quicken…").padding().interactiveDismissDisabled()
        }
        .confirmationDialog(
            "This folder is synced by \(synced?.service ?? "")",
            isPresented: Binding(get: { synced != nil }, set: { if !$0 { synced = nil } }), presenting: synced
        ) { s in
            Button(s.goAhead, action: s.then)
            Button("Cancel", role: .cancel) {}
        } message: { _ in
            Text("Syncing can damage a Ledger file. A folder that isn't synced, like Ledger in your home folder, is safer.")
        }
    }
}
