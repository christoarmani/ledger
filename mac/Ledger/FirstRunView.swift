import SwiftUI

/// Wireframe 13: shown when no file is open.
struct FirstRunView: View {
    @Bindable var model: AppModel

    var body: some View {
        ContentUnavailableView {
            Label("Welcome to Ledger", systemImage: "book.closed")
        } description: {
            Text("Import your Quicken data, start a new file, or open one you already have.")
        } actions: {
            VStack(spacing: 8) {
                Button("Import from Quicken…", action: model.importFile)
                Button("Create New File…", action: model.newFile)
                    .keyboardShortcut(.defaultAction)
                Button("Open Existing File…", action: model.openFile)
            }
            .frame(width: 220)
            .controlSize(.large)
        }
    }
}
