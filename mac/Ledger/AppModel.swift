import AppKit
import Foundation
import UniformTypeIdentifiers

/// Owns the open `.ldg` file. The last file's path is per computer (UserDefaults), never in the file.
@Observable @MainActor
final class AppModel {
    private(set) var file: LedgerFile? { didSet { runDueSchedules(); reload() } }
    var alert: String?
    /// Sidebar data, reloaded after every change.
    private(set) var accounts: [Account] = []
    private(set) var balances: [Int64: Int64] = [:]
    private(set) var canUndo = false
    /// Bumped after every change so open views reload from the core.
    private(set) var revision = 0
    /// Set by Search across accounts; the sidebar opens the account and its register scrolls to the entry.
    var jump: Jump?
    struct Jump: Equatable { let accountId: Int64; let txnId: Int64 }

    private static let lastFileKey = "lastFile"
    static let ldgType = UTType(filenameExtension: "ldg") ?? .data

    init() {
        if let last = UserDefaults.standard.string(forKey: Self.lastFileKey) {
            // shortcut: open runs on the main actor; it is one SQLite open (milliseconds). Move to a background actor if that changes.
            open(path: last)
        }
        NotificationCenter.default.addObserver(forName: .NSCalendarDayChanged, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.runDueSchedules(); self?.changed() }
        }
    }

    /// Enters every schedule due up to today (catching up missed days). Runs on open and when the day changes.
    func runDueSchedules() {
        guard let file, let today = Format.iso(Format.today()) else { return }
        do { _ = try file.runDueSchedules(today: today) } catch { alert = Self.message(error) }
    }

    var fileName: String { file.map { URL(fileURLWithPath: $0.path()).deletingPathExtension().lastPathComponent } ?? "Ledger" }

    func open(path: String) {
        do {
            file = try LedgerFile.open(path: path)
            UserDefaults.standard.set(path, forKey: Self.lastFileKey)
        } catch {
            alert = Self.message(error)
        }
    }

    func create(path: String) {
        do {
            file = try LedgerFile.create(path: path)
            UserDefaults.standard.set(path, forKey: Self.lastFileKey)
        } catch {
            alert = Self.message(error)
        }
    }

    func close() {
        file = nil  // dropping the last reference closes the SQLite file
        UserDefaults.standard.removeObject(forKey: Self.lastFileKey)
    }

    // MARK: Changes

    /// Runs one core call, shows its error if any, and refreshes what the window shows.
    func run(_ change: (LedgerFile) throws -> Void) {
        guard let file else { return }
        do { try change(file) } catch { alert = Self.message(error) }
        changed()
    }

    func changed() {
        reload()
        revision += 1
    }

    func reload() {
        guard let file else { accounts = []; balances = [:]; canUndo = false; return }
        do {
            accounts = try file.accounts()
            balances = try Dictionary(uniqueKeysWithValues: accounts.map { ($0.id, try file.endingBalance(accountId: $0.id)) })
            canUndo = try file.canUndo()
        } catch {
            alert = Self.message(error)
        }
    }

    /// Moves within one sidebar group; the core keeps one order across all accounts.
    func move(in group: [Account], from: IndexSet, to: Int) {
        var moved = group
        moved.move(fromOffsets: from, toOffset: to)
        // The group's accounts keep their slots in the full order, refilled in the new order.
        let ids = Set(group.map(\.id))
        var next = moved.makeIterator()
        let order = accounts.map { ids.contains($0.id) ? next.next()!.id : $0.id }
        run { try $0.reorderAccounts(ids: order) }
    }

    // MARK: Panels

    /// The default folder: ~/Ledger (not Documents, which is often synced).
    static var defaultFolder: URL {
        let url = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Ledger", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }

    /// Non-nil when the path is inside a folder that a sync service manages.
    static func syncService(for path: String) -> String? {
        if path.contains("/Library/Mobile Documents/") { return "iCloud Drive" }
        if path.contains("/OneDrive") { return "OneDrive" }
        if path.contains("/Dropbox") { return "Dropbox" }
        if path.contains("/Library/CloudStorage/") { return "a cloud storage service" }
        return nil
    }

    func choosePathForNewFile() -> String? {
        let panel = NSSavePanel()
        panel.title = "Create New File"
        panel.directoryURL = Self.defaultFolder
        panel.nameFieldStringValue = NSFullUserName().split(separator: " ").first.map(String.init) ?? "Ledger"
        panel.allowedContentTypes = [Self.ldgType]
        return panel.runModal() == .OK ? panel.url?.path : nil
    }

    func chooseExistingFile() -> String? {
        let panel = NSOpenPanel()
        panel.title = "Open Existing File"
        panel.directoryURL = Self.defaultFolder
        panel.allowedContentTypes = [Self.ldgType]
        return panel.runModal() == .OK ? panel.url?.path : nil
    }

    static func message(_ error: Error) -> String {
        guard let e = error as? LedgerError else { return error.localizedDescription }
        switch e {
        case .AlreadyOpen(let m), .TooNew(let m), .Reconciled(let m), .NotFound(let m), .Invalid(let m),
             .NothingToUndo(let m), .Db(let m), .Io(let m):
            return m
        }
    }
}
