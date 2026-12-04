import SwiftUI

/// Which pane of Settings is showing.
enum SettingsTab: String, CaseIterable, Identifiable {
    case display, lists, file, backup
    var id: String { rawValue }
    static let key = "settingsTab"

    var title: String {
        switch self {
        case .display: "Display"
        case .lists: "Lists"
        case .file: "This File"
        case .backup: "Backup"
        }
    }

    var symbol: String {
        switch self {
        case .display: "textformat.size"
        case .lists: "list.bullet"
        case .file: "doc"
        case .backup: "externaldrive"
        }
    }
}

/// Content for the `Settings {}` scene, laid out like Relabel's and Lumenor's: a stock sidebar of
/// sections, the selected section's grouped Form on the right.
struct SettingsView: View {
    let model: AppModel
    @AppStorage(SettingsTab.key) private var tab = SettingsTab.display

    var body: some View {
        NavigationSplitView {
            // Optional for List; a deselect (nil) is ignored.
            List(selection: Binding($tab)) {
                ForEach(SettingsTab.allCases) { Label($0.title, systemImage: $0.symbol).tag($0) }
            }
            .listStyle(.sidebar)
            .navigationSplitViewColumnWidth(200)
            .toolbar(removing: .sidebarToggle)
        } detail: {
            Group {
                switch tab {
                case .display: DisplaySettings(model: model)
                case .lists: ListsSettings(model: model)
                case .file: FileSettings(model: model)
                case .backup: BackupSettings(model: model)
                }
            }
            .navigationTitle(tab.title)
        }
        .frame(width: 720, height: 520)  // the same as Relabel and Lumenor
    }
}

/// View > Text Size; Settings > Display shows the same choice.
struct TextSizePicker: View {
    let title: String
    @AppStorage(TextSize.key) private var textSize = 1

    var body: some View {
        Picker(title, selection: $textSize) {
            Text("Small").tag(0)
            Text("Medium").tag(1)
            Text("Large").tag(2)
        }
    }
}

/// View > Date Format; Settings > Display shows the same choice.
struct DateFormatPicker: View {
    let title: String
    let model: AppModel
    @AppStorage(DateStyle.key) private var dateStyle = 0

    var body: some View {
        // The pages are rebuilt, so a half-typed entry is asked about and an open sheet comes first.
        Picker(title, selection: Binding(get: { dateStyle }, set: { new in
            guard new != dateStyle else { return }
            guard !NSApp.windows.contains(where: { $0.attachedSheet != nil }) else { NSSound.beep(); return }
            model.leaving { dateStyle = new }
        })) {
            ForEach(DateStyle.allCases, id: \.rawValue) { Text($0.hint).tag($0.rawValue) }
        }
    }
}

private struct DisplaySettings: View {
    let model: AppModel
    @AppStorage(showReconciledKey) private var showReconciled = true
    @AppStorage(showClosedKey) private var showClosed = false

    var body: some View {
        Form {
            Section("Register") {
                TextSizePicker(title: "Text size")
                DateFormatPicker(title: "Date format", model: model)
            }
            Section("Sidebar") {
                Toggle(isOn: $showReconciled) {
                    Text("Show reconciled dates")
                    Text("Under each account, the date it was last reconciled")
                }
                Toggle("Show closed accounts", isOn: $showClosed)
            }
        }
        .formStyle(.grouped)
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
                Section {
                    LabeledContent("Payees") { Text("^[\(payees) payee](inflect: true) remembered for autofill") }
                    LabeledContent("Categories") { Text("^[\(categories) category](inflect: true)") }
                } footer: {
                    Text("Payees and Categories in the main window’s sidebar edit them.")
                }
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
                LabeledContent {
                    Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: file.path())]) }
                } label: {
                    Text(model.fileName)
                    Text(URL(fileURLWithPath: file.path()).deletingLastPathComponent().path).textSelection(.enabled)
                }
            } else {
                Text("No file is open.").foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }
}
