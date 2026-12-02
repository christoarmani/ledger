import AppKit
import Foundation
import UniformTypeIdentifiers

/// Owns the open `.ldg` file. The last file's path is per computer (UserDefaults), never in the file.
@Observable @MainActor
final class AppModel {
    private(set) var file: LedgerFile?
    var alert: String?

    private static let lastFileKey = "lastFile"
    static let ldgType = UTType(filenameExtension: "ldg") ?? .data

    init() {
        if let last = UserDefaults.standard.string(forKey: Self.lastFileKey) {
            // shortcut: open runs on the main actor; it is one SQLite open (milliseconds). Move to a background actor if that changes.
            open(path: last)
        }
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
