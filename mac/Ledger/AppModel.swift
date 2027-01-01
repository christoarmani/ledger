import AppKit
import Foundation
import UniformTypeIdentifiers

/// Owns the open `.ldg` file. The last file's path is per computer (UserDefaults), never in the file.
@Observable @MainActor
final class AppModel {
    private(set) var file: LedgerFile? { didSet { runDueSchedules(); backupIfDue(); reload() } }
    var alert: String? { didSet { if alert != nil { alertWindow = Self.windowKind(NSApplication.shared.keyWindow) } } }
    /// The window the alert shows on: the one in front when it was raised (see windowKind).
    private(set) var alertWindow = "main"
    /// Optional second line under `alert`, for what happened and what to do.
    var alertDetail: String?
    /// File > Export CSV shows its sheet on the main window.
    var exporting = false
    /// File > New Account shows its sheet on the main window.
    var creatingAccount = false
    var movingAccounts = false
    /// Pay Credit Card, asked after a card's reconcile (Chris, 2026-12-05).
    var payingCard: CardPayment?
    /// Sidebar data, reloaded after every change.
    private(set) var accounts: [Account] = []
    private(set) var balances: [Int64: Int64] = [:]
    /// Open accounts only, from the core (N6).
    private(set) var netWorth: Int64 = 0
    /// What Edit > Undo would reverse in the file ("Delete Payee"); nil when nothing, "" for a change with no name.
    private(set) var undoLabel: String?
    /// A text box in the key window has the cursor, so Edit > Undo means its typing and ⌘⌫ deletes text, not an entry.
    private(set) var typing = false
    /// As `typing`, for Edit > Undo alone: false too in the new row under a delete while nothing is typed in it, so ⌘Z
    /// brings the entry back (Chris, 2026-12-24).
    private(set) var undoesTyping = false
    static let deletedEntry = "Delete Entry"
    /// Bumped after every change so open views reload from the core.
    private(set) var revision = 0
    /// Transfer Money's last From and To, so a batch of them needs no picking (Chris, 2026-12-05). In memory only, and
    /// forgotten with the file, as the last new entry's date is: account ids belong to the file.
    @ObservationIgnored var lastTransfer: (from: Int64, to: Int64)?
    /// Set by Search across accounts; the sidebar opens the account and its register scrolls to the entry.
    var jump: Jump?
    struct Jump: Equatable { let accountId: Int64; let txnId: Int64; var edit = false }

    /// Set by the register on screen: closes the row being edited (asking first if it was changed), then runs the rest.
    var closeEntry: ((@escaping () -> Void) -> Void)?
    /// Set with closeEntry: puts the keyboard in the register (Return in the sidebar).
    var focusRegister: (() -> Void)?
    /// Set with closeEntry: closes an open saved entry before Undo changes the file.
    var beforeUndo: ((@escaping () -> Void) -> Void)?
    /// Set with closeEntry: whether the cursor is in the open new row with nothing typed in it.
    var inUntouchedNewRow: (() -> Bool)?
    /// Runs `then` once nothing half-typed would be lost by leaving the page.
    func leaving(_ then: @escaping () -> Void) {
        if let closeEntry { closeEntry(then) } else { then() }
    }

    private static let lastFileKey = "lastFile"
    static let ldgType = UTType(filenameExtension: "ldg") ?? .data

    init() {
        if let last = UserDefaults.standard.string(forKey: Self.lastFileKey) {
            if FileManager.default.fileExists(atPath: last) {
                // shortcut: open runs on the main actor; it is one SQLite open (milliseconds). Move to a background actor if that changes.
                open(path: last)
            } else {
                // Said once: the welcome screen shows next launch.
                UserDefaults.standard.removeObject(forKey: Self.lastFileKey)
                let url = URL(fileURLWithPath: last)
                alert = "Ledger couldn’t find “\(url.lastPathComponent)”"
                alertDetail = "This is the file you had open last time, in \((url.deletingLastPathComponent().path as NSString).abbreviatingWithTildeInPath). It may have been moved, renamed or deleted. Use Open Existing File… to find it, or Import from Quicken to start again."
            }
        }
        NotificationCenter.default.addObserver(forName: .NSCalendarDayChanged, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.runDueSchedules(); self?.backupIfDue(); self?.changed() }
        }
        // The cursor in a text box, typed in or not: a box only reports editing from its first key, so Undo and ⌘⌫ went to the
        // file from a box not yet typed in (N4).
        NotificationCenter.default.addObserver(forName: NSWindow.didUpdateNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                let now = NSApp.keyWindow?.firstResponder is NSTextView
                if self.typing != now { self.typing = now }
                let text = now && !(self.undoLabel == Self.deletedEntry && self.inUntouchedNewRow?() == true)
                if self.undoesTyping != text { self.undoesTyping = text }
            }
        }
    }

    /// Entries to catch up over more than a year, waiting for an answer: the computer's date may be wrong (Chris, 2026-12-22).
    var longCatchUp: UInt64?

    /// Enters every schedule due up to today (catching up missed days). Runs on open and when the day changes.
    /// Going back more than a year it asks first, unless that many were already `confirmed`.
    func runDueSchedules(confirmed: UInt64 = 0) {
        longCatchUp = nil
        guard let file, case let today = Format.todayIso() else { return }
        do {
            let n = try file.longCatchUp(today: today)
            if n > confirmed { longCatchUp = n } else { _ = try file.runDueSchedules(today: today) }
        } catch { alert = Self.message(error) }
    }

    var fileName: String { file.map { URL(fileURLWithPath: $0.path()).deletingPathExtension().lastPathComponent } ?? "Ledger" }

    func open(path: String) {
        do { use(try LedgerFile.open(path: path), path) } catch { alert = Self.message(error) }
    }

    /// Makes `new` the open file; the one open before is closed.
    private func use(_ new: LedgerFile, _ path: String) {
        closeEntry = nil  // these hold the last register, and it holds the old file
        beforeUndo = nil
        inUntouchedNewRow = nil
        focusRegister = nil
        forgetRemembered()
        file = new
        UserDefaults.standard.set(path, forKey: Self.lastFileKey)
    }

    // MARK: New, Open and Import (the welcome screen and the File menu)

    /// A file in a synced folder, waiting for the OK.
    struct SyncedAsk { let service: String; let goAhead: String; let then: () -> Void }
    var syncedAsk: SyncedAsk?

    /// Runs `then`, asking first when a sync service manages the folder.
    private func checkSynced(_ path: String, _ goAhead: String, then: @escaping () -> Void) {
        if let s = Self.syncService(for: path) { syncedAsk = SyncedAsk(service: s, goAhead: goAhead, then: then) } else { then() }
    }

    /// Picking the file that's already open does nothing, as on Windows.
    private func isOpen(_ path: String) -> Bool {
        file.map { URL(fileURLWithPath: $0.path()).standardizedFileURL == URL(fileURLWithPath: path).standardizedFileURL } ?? false
    }

    func newFile() {
        leaving { [self] in
            guard let path = choosePathForNewFile() else { return }
            checkSynced(path, "Create Here Anyway") { [self] in create(path: path) }
        }
    }

    func openFile() {
        leaving { [self] in
            guard let path = chooseExistingFile(), !isOpen(path) else { return }
            checkSynced(path, "Open Anyway") { [self] in open(path: path) }
        }
    }

    /// The open file stays open until the new one passes the balance check.
    func importFile() {
        leaving { [self] in
            guard let qif = chooseQuickenExport(), let out = choosePathForNewFile(), !isOpen(out) else { return }
            checkSynced(out, "Import Here Anyway") { [self] in importFromQuicken(qif, to: out) }
        }
    }

    /// The daily automatic backup, when a folder is set. A failure is kept in the file and shown in Settings.
    /// A sleeping NAS can take a minute to answer, so it is woken off the main thread first; the file's own lock is free meanwhile.
    func backupIfDue() {
        guard let file, case let today = Format.todayIso(), let folder = try? file.setting(key: "backup.folder") else { return }
        Task { [weak file] in  // or a file closed meanwhile would stay open until the NAS answers
            await Task.detached { _ = FileManager.default.fileExists(atPath: folder) }.value
            guard let file, self.file === file else { return }
            // Nothing to show when it had already run today.
            do { if try file.dailyBackupIfDue(today: today) { changed() } } catch { changed() }
        }
    }

    // MARK: Import

    /// A finished import waiting for the balance check; the file is adopted only on Done.
    struct PendingImport { let file: LedgerFile; let report: ImportReport; let path: String }
    private(set) var pendingImport: PendingImport?

    func chooseQuickenExport() -> String? {
        let qif = NSOpenPanel()
        qif.title = "Choose the Quicken Export (QIF)"
        qif.allowedContentTypes = [UTType(filenameExtension: "qif") ?? .data]
        return qif.runModal() == .OK ? qif.url?.path : nil
    }

    /// True while an import runs; the first-run screen shows a busy sheet meanwhile.
    private(set) var importing = false

    /// A large export takes seconds, so it runs off the main thread and the window stays responsive.
    func importFromQuicken(_ qifPath: String, to out: String) {
        guard !importing, case let today = Format.todayIso() else { return }
        importing = true
        Task {
            defer { importing = false }
            do {
                let r = try await Task.detached { try importQif(qifPath: qifPath, outPath: out, detailsPath: nil, today: today) }.value
                pendingImport = PendingImport(file: r.file, report: r.report, path: out)
            } catch {
                alert = Self.message(error)
            }
        }
    }

    /// Asks about a half-typed entry in the old file first, as New and Open do; `then` runs once the new file is open.
    func finishImport(then: @escaping () -> Void) {
        leaving { [self] in
            guard let p = pendingImport else { return }
            pendingImport = nil
            use(p.file, p.path)
            then()
        }
    }

    /// Closes and deletes the file the import just created (never any other file).
    func cancelImport() {
        guard let path = pendingImport?.path else { return }
        pendingImport = nil  // the last reference: closes the file before it is deleted
        for suffix in ["", "-journal", "-wal", "-shm"] { try? FileManager.default.removeItem(atPath: path + suffix) }
    }

    // MARK: Backup

    func backUpNow() {
        guard let file else { return }
        let panel = NSSavePanel()
        panel.title = "Back Up Now"
        // Not the automatic backup's name: those are cleaned up after 30.
        panel.nameFieldStringValue = "Backup \(Format.todayIso())"
        panel.allowedContentTypes = [Self.ldgType]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do { try file.backupTo(path: url.path) } catch { alert = Self.message(error) }
    }

    func chooseBackupToRestore() -> String? {
        let panel = NSOpenPanel()
        panel.title = "Restore from Backup"
        panel.allowedContentTypes = [Self.ldgType]
        return panel.runModal() == .OK ? panel.url?.path : nil
    }

    /// Asks about a half-typed entry first. Entries due since the backup are then made again, as at launch.
    func restore(from path: String) {
        // After the confirmation has gone: the question is modal.
        DispatchQueue.main.async { [self] in
            leaving { [self] in
                guard let file else { return }
                do { try file.restore(from: path); runDueSchedules(); backupIfDue() } catch { alert = Self.message(error) }
                changed()
            }
        }
    }

    func create(path: String) {
        do { use(try LedgerFile.create(path: path), path) } catch { alert = Self.message(error) }
    }

    func close() {
        closeEntry = nil  // these hold the last register, and it holds the file
        beforeUndo = nil
        inUntouchedNewRow = nil
        forgetRemembered()
        file = nil  // dropping the last reference closes the SQLite file
        UserDefaults.standard.removeObject(forKey: Self.lastFileKey)
    }

    /// What Transfer Money and a new entry start from belongs to the file closed.
    private func forgetRemembered() {
        lastTransfer = nil
        RegisterState.lastNewDate = nil
    }

    // MARK: Changes

    /// Runs one core call, shows its error if any, and refreshes what the window shows.
    func run(_ change: (LedgerFile) throws -> Void) {
        if let e = tried(change) { alert = e }
    }

    /// The same for a sheet, which shows the returned error itself and stays open.
    func tried(_ change: (LedgerFile) throws -> Void) -> String? {
        guard let file else { return "No file is open." }  // Settings' wording for the same state
        defer { changed() }
        do { try change(file); return nil } catch { return Self.message(error) }
    }

    func changed() {
        reload()
        revision += 1
    }

    func reload() {
        guard let file else { accounts = []; balances = [:]; netWorth = 0; undoLabel = nil; return }
        do {
            accounts = try file.accounts()
            balances = try Dictionary(uniqueKeysWithValues: accounts.map { ($0.id, try file.endingBalance(accountId: $0.id)) })
            netWorth = try file.netWorth()
            undoLabel = try file.undoLabel()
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

    /// `name`, or "Sam 2", "Sam 3" when a ledger there has it already: the panel would ask to replace it, and the core never does.
    static func freeName(_ name: String, in folder: URL) -> String {
        var free = name, n = 1
        while FileManager.default.fileExists(atPath: folder.appending(path: "\(free).ldg").path) { n += 1; free = "\(name) \(n)" }
        return free
    }

    /// Non-nil when the path is inside a folder that a sync service manages.
    static func syncService(for path: String) -> String? {
        // Documents and Desktop can be in iCloud too, without it showing in the path. A new file isn't there yet, so ask about its folder.
        let folder = URL(fileURLWithPath: path).deletingLastPathComponent()
        if path.contains("/Library/Mobile Documents/") || FileManager.default.isUbiquitousItem(at: folder) { return "iCloud Drive" }
        if path.contains("/OneDrive") { return "OneDrive" }
        if path.contains("/Dropbox") { return "Dropbox" }
        // Older Google Drive and Box apps keep their folder in the home folder, as on Windows.
        if let old = path.firstMatch(of: /^\/Users\/[^\/]+\/(Google Drive|My Drive|Box)\//) { return old.1 == "Box" ? "Box" : "Google Drive" }
        if path.contains("/Library/CloudStorage/") { return "a cloud storage service" }
        return nil
    }

    func choosePathForNewFile() -> String? {
        let panel = NSSavePanel()
        panel.title = "Create New File"
        panel.directoryURL = Self.defaultFolder
        panel.nameFieldStringValue = Self.freeName(NSFullUserName().split(separator: " ").first.map(String.init) ?? "Ledger", in: Self.defaultFolder)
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

    /// "manage", "reconcile", "statement", "settings" or "main" (also for anything else), from the window's scene id; a sheet
    /// counts as its window.
    static func windowKind(_ window: NSWindow?) -> String {
        let id = (window?.sheetParent ?? window)?.identifier?.rawValue ?? ""
        if id.hasPrefix("manage") { return "manage" }
        if id.hasPrefix("reports") { return "reports" }
        if id.hasPrefix("reconcile") { return "reconcile" }
        if id.hasPrefix("statement") { return "statement" }
        if id.contains("Settings") { return "settings" }
        return "main"
    }

    static func message(_ error: Error) -> String {
        guard let e = error as? LedgerError else { return error.localizedDescription }
        switch e {
        case .AlreadyOpen(let m), .TooNew(let m), .Reconciled(let m), .NotFound(let m), .EntryDeleted(let m), .Invalid(let m),
             .NothingToUndo(let m), .Db(let m), .Io(let m):
            // The core doesn't know Settings > Date format: its one message with a date (a split transfer's) gets it here.
            return m.replacing(/\(entry dated (\d{4}-\d\d-\d\d)\)/) { "(entry dated \(Format.date(String($0.1))))" }
        }
    }
}

/// The card being reconciled, what its statement says is owed, and whether its reconcile adds an adjustment when it finishes.
struct CardPayment: Identifiable { let id: Int64; let cents: Int64; let adjust: Bool }
