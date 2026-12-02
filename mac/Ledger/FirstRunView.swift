import SwiftUI

/// Wireframe 13: shown when no file is open.
struct FirstRunView: View {
    @Bindable var model: AppModel
    @State private var pendingSyncedPath: String?

    var body: some View {
        ContentUnavailableView {
            Label("Welcome to Ledger", systemImage: "book.closed")
        } description: {
            Text("Import your Quicken data, start a new file, or open one you already have.")
        } actions: {
            VStack(spacing: 8) {
                Button("Import from Quicken…") {}
                    .disabled(true)
                    .help("Coming in a later build")
                Button("Create New File…") {
                    guard let path = model.choosePathForNewFile() else { return }
                    if AppModel.syncService(for: path) != nil { pendingSyncedPath = path } else { model.create(path: path) }
                }
                .keyboardShortcut(.defaultAction)
                Button("Open Existing File…") {
                    if let path = model.chooseExistingFile() { model.open(path: path) }
                }
            }
            .frame(width: 220)
            .controlSize(.large)
        }
        .confirmationDialog(
            "This folder is synced by \(pendingSyncedPath.flatMap(AppModel.syncService) ?? "")",
            isPresented: Binding(get: { pendingSyncedPath != nil }, set: { if !$0 { pendingSyncedPath = nil } })
        ) {
            Button("Create Here Anyway") { if let p = pendingSyncedPath { model.create(path: p) } }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("Syncing can damage a Ledger file. A folder that isn't synced, like Ledger in your home folder, is safer.")
        }
    }
}
