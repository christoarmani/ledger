import Sparkle
import SwiftUI

/// Which pane of Settings is showing.
enum SettingsTab: String, CaseIterable, Identifiable {
    case general, display, lists, file, backup
    var id: String { rawValue }
    static let key = "settingsTab"

    var title: String {
        switch self {
        case .general: "General"
        case .display: "Display"
        case .lists: "Payees"
        case .file: "This File"
        case .backup: "Backup"
        }
    }

    var symbol: String {
        switch self {
        case .general: "gearshape"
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
    let updater: SPUStandardUpdaterController
    let updates: UpdateStatus
    @AppStorage(SettingsTab.key) private var tab = SettingsTab.general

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
                case .general: GeneralSettings(updater: updater, updates: updates)
                case .display: DisplaySettings(model: model)
                case .lists: ListsSettings(model: model)
                case .file: FileSettings(model: model)
                case .backup: BackupSettings(model: model)
                }
            }
            .navigationTitle(tab.title)
            .id(model.file.map(ObjectIdentifier.init))  // a newly opened file's folder and counts, not the last file's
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

/// Settings > Display > Date format.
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

/// System / Light / Dark. Set on NSApp rather than with .preferredColorScheme, which doesn't reliably
/// go back to System once set and doesn't reach the Settings window (as in Relabel).
enum AppearancePreference: String, CaseIterable {
    case system, light, dark
    static let key = "appearance"

    @MainActor func apply() {
        switch self {
        case .system: NSApp.appearance = nil
        case .light: NSApp.appearance = NSAppearance(named: .aqua)
        case .dark: NSApp.appearance = NSAppearance(named: .darkAqua)
        }
    }
}

private struct GeneralSettings: View {
    let updater: SPUStandardUpdaterController
    let updates: UpdateStatus
    @AppStorage(AppearancePreference.key) private var appearance = AppearancePreference.system

    var body: some View {
        Form {
            Section {  // no heading: the picker's own label says Appearance (N16)
                Picker("Appearance", selection: $appearance) {
                    Text("System").tag(AppearancePreference.system)
                    Text("Light").tag(AppearancePreference.light)
                    Text("Dark").tag(AppearancePreference.dark)
                }
                .pickerStyle(.segmented)
            }
            UpdatesSection(updater: updater, updates: updates)
        }
        .formStyle(.grouped)
    }
}

private struct DisplaySettings: View {
    let model: AppModel
    @AppStorage(showReconciledKey) private var showReconciled = true
    @AppStorage(showClosedKey) private var showClosed = false
    @AppStorage(greenDepositsKey) private var greenDeposits = true
    @AppStorage(calendarButtonsKey) private var calendarButtons = false

    var body: some View {
        Form {
            Section("Register") {
                TextSizePicker(title: "Text size")
                DateFormatPicker(title: "Date format", model: model)
                Toggle("Show deposits in green", isOn: $greenDeposits)
                // As on Windows (Dad, 2026-12-15).
                Toggle(isOn: $calendarButtons) {
                    Text("Show calendar buttons")
                    Text("Beside each date box, to pick a date instead of typing it")
                }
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

/// How many payees the open file has, a way to Manage > Payees, and their cleanup. Was "Lists" with a categories count (Chris, 2026-12-04).
private struct ListsSettings: View {
    let model: AppModel
    @State private var payees = 0
    @State private var confirmUnused = false
    @Environment(\.openWindow) private var openWindow
    @AppStorage(ManagePage.key) private var managePage = ManagePage.scheduled

    var body: some View {
        Form {
            if model.file == nil {
                Text("Open a file to see its payees.").foregroundStyle(.secondary)
            } else {
                // Opens Manage > Payees, laid out like the Delete Unused Payees row (Chris, 2026-12-04).
                Section {
                    LabeledContent {
                        Button("Open Payees") { managePage = .payees; openWindow(id: "manage") }
                    } label: {
                        Text("Payees")
                        Text("^[\(payees) payee](inflect: true) remembered for autofill")
                    }
                }
                // Moved here from under the Payees list (Chris, 2026-12-04); a row like Settings > Backup's Back up now.
                // Runs once, when picked; nothing deletes payees in the background.
                Section {
                    LabeledContent {
                        Button("Delete Unused Payees…") { confirmUnused = true }
                    } label: {
                        Text("Delete unused payees")
                        Text("Remove payees you haven’t used in a while from autofill")
                    }
                }
            }
        }
        .formStyle(.grouped)
        .confirmationDialog("Delete payees you haven’t used in…", isPresented: $confirmUnused) {
            ForEach([12, 18, 24], id: \.self) { months in
                Button("\(months) Months") { deleteUnused(months) }
            }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("Payees with no entries in that time are removed from the autofill list. Register entries keep their payee. Edit > Undo brings them back.")
        }
        .task(id: model.revision) {
            guard let file = model.file else { return }
            payees = (try? file.payees(search: "").count) ?? 0
        }
    }
}

extension ListsSettings {
    private func deleteUnused(_ months: Int) {
        model.run {
            _ = try $0.deleteUnusedPayees(months: UInt32(months), today: Format.todayIso())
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

/// What Sparkle last found, for the Updates row. Launch checks and the menu's check report here too.
@Observable @MainActor
final class UpdateStatus: NSObject, SPUUpdaterDelegate {
    enum State: Equatable { case idle, checking, upToDate, available, failed(String) }
    var state = State.idle
    /// False while Sparkle is busy (a launch check, its own window): a quiet check then never answers, so the row would spin.
    private(set) var canCheck = true
    @ObservationIgnored private var watching: NSKeyValueObservation?

    func watch(_ updater: SPUUpdater) {
        canCheck = updater.canCheckForUpdates
        watching = updater.observe(\.canCheckForUpdates, options: [.new]) { [weak self] _, change in
            guard let can = change.newValue else { return }
            Task { @MainActor in self?.canCheck = can }
        }
    }

    func updater(_ updater: SPUUpdater, didFindValidUpdate item: SUAppcastItem) { state = .available }
    func updaterDidNotFindUpdate(_ updater: SPUUpdater) { state = .upToDate }
    func updater(_ updater: SPUUpdater, didAbortWithError error: any Error) {
        let code = (error as NSError).code
        // No update is reported here as well as above; a canceled install changes nothing.
        guard code != SUError.noUpdateError.rawValue else { return }
        state = code == SUError.installationCanceledError.rawValue ? .idle : .failed(error.localizedDescription)
    }
}

/// Settings > General > Updates, as Relabel and Lumenor draw it: one row for this build with the
/// state on the right, and the automatic-check switch.
private struct UpdatesSection: View {
    let updater: SPUStandardUpdaterController
    let updates: UpdateStatus
    @State private var automatic = true
    private let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? ""

    var body: some View {
        Section {
            LabeledContent("Ledger \(version)") {
                HStack(spacing: 8) {
                    switch updates.state {
                    case .idle, .failed:
                        EmptyView()
                    case .checking:
                        ProgressView().controlSize(.small)
                        Text("Checking…")
                    case .upToDate:
                        Image(systemName: "checkmark.circle.fill").foregroundStyle(Color(nsColor: .systemGreen)).accessibilityHidden(true)
                        Text("Up to date")
                    case .available:
                        Text("Update available")
                    }
                    if updates.state == .available {
                        Button("Update") { updater.checkForUpdates(nil) }
                    } else {
                        // Asks quietly; the answer shows on this row instead of in Sparkle's window.
                        Button("Check for Updates") { updates.state = .checking; updater.updater.checkForUpdateInformation() }
                            .disabled(updates.state == .checking || !updates.canCheck)
                    }
                }
            }
            Toggle("Check for updates automatically", isOn: Binding(get: { automatic }, set: {
                automatic = $0
                updater.updater.automaticallyChecksForUpdates = $0
            }))
        } header: {
            Text("Updates")
        } footer: {
            if case .failed(let message) = updates.state {
                Label(message, systemImage: "exclamationmark.octagon.fill").foregroundStyle(Color(nsColor: .systemRed))
            }
        }
        .onAppear { automatic = updater.updater.automaticallyChecksForUpdates }
    }
}
