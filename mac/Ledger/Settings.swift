import SwiftUI

/// Ledger > Settings: the groups of Windows Settings, as tabs.
struct SettingsView: View {
    let model: AppModel

    var body: some View {
        TabView {
            Tab("Display", systemImage: "textformat.size") { Form { DisplayControls(model: model) }.formStyle(.grouped) }
            Tab("Lists", systemImage: "list.bullet") { ListsSettings(model: model) }
            Tab("This File", systemImage: "doc") { FileSettings(model: model) }
            Tab("Backup", systemImage: "externaldrive") { BackupSettings(model: model) }
        }
        .frame(width: 480)
    }
}

/// The View menu's display choices; Settings > Display shows the same ones.
struct DisplayControls: View {
    let model: AppModel
    @AppStorage(TextSize.key) private var textSize = 1
    @AppStorage(DateStyle.key) private var dateStyle = 0
    @AppStorage(showReconciledKey) private var showReconciled = true
    @AppStorage(showClosedKey) private var showClosed = false

    var body: some View {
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
}

/// How many payees and categories the open file has; they're edited on their own pages in the sidebar.
private struct ListsSettings: View {
    let model: AppModel
    @State private var payees = 0
    @State private var categories = 0

    var body: some View {
        Form {
            if model.file == nil {
                Text("Open a file to see its lists.").foregroundStyle(.secondary)
            } else {
                LabeledContent("Payees") { Text("^[\(payees) payee](inflect: true) remembered for autofill") }
                LabeledContent("Categories") { Text("^[\(categories) category](inflect: true)") }
            }
        }
        .formStyle(.grouped)
        .task(id: model.revision) {
            guard let file = model.file else { return }
            payees = (try? file.payees(search: "").count) ?? 0
            categories = (try? file.categories(search: "", filter: .all).filter { $0.kind != "transfer" }.count) ?? 0
        }
    }
}

/// Where the open file is.
private struct FileSettings: View {
    let model: AppModel

    var body: some View {
        Form {
            if let file = model.file {
                LabeledContent("Name", value: model.fileName)
                LabeledContent("Folder") {
                    Text(URL(fileURLWithPath: file.path()).deletingLastPathComponent().path).textSelection(.enabled)
                }
                Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: file.path())]) }
            } else {
                Text("No file is open.").foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }
}
