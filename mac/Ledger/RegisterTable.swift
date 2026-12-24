import AppKit
import SwiftUI

// AppKit table wrapped for SwiftUI (approved by Chris 2026-12-01 after the List failed to open at the bottom).
// Only the scrolling container is AppKit; each row is a SwiftUI view in an NSHostingView.

final class RegisterNSTable: NSTableView {
    var onReturn: (() -> Void)?
    /// Esc while the table has the keyboard (no field of the open row is focused), so it still closes that row.
    var onEscape: (() -> Void)?
    override func keyDown(with event: NSEvent) {
        if event.keyCode == 36 || event.keyCode == 76 { onReturn?() } else if event.keyCode == 53, let onEscape { onEscape() } else { super.keyDown(with: event) }
    }
}

/// The table's own header, showing RegisterHeader's labels, so it sits in the scroll view like a stock table header.
final class RegisterHeaderView: NSTableHeaderView {
    private let host: NSHostingView<RegisterHeader>
    init(showsChk: Bool) {
        host = NSHostingView(rootView: RegisterHeader(showsChk: showsChk))
        super.init(frame: .zero)
        host.autoresizingMask = [.width, .height]
        addSubview(host)
        self.frame.size.height = host.fittingSize.height
    }
    required init?(coder: NSCoder) { fatalError() }
    func show(_ names: AmountNames) { host.rootView.names = names }
    override func layout() { super.layout(); host.frame = bounds }
    override func draw(_ dirtyRect: NSRect) {}
}

struct RegisterTable<Edit: View>: NSViewRepresentable {
    let reg: RegisterState
    let version: Int          // changes whenever rows or editing change, so SwiftUI calls updateNSView
    let edit: () -> Edit
    let open: (Int64) -> Void
    let cancel: () -> Void
    let menu: (RegisterLine) -> [(String, () -> Void)]
    let setCleared: (RegisterLine, Cleared) -> Void
    /// A card statement (CSV) dropped on a card's register; nil for other accounts.
    var dropStatement: ((URL) -> Void)?
    static var rowHeight: CGFloat { (40 * TextSize.scale).rounded() }
    static var editHeight: CGFloat { (64 * TextSize.scale).rounded() }

    func makeCoordinator() -> Coordinator { Coordinator(self) }

    func makeNSView(context: Context) -> NSScrollView {
        let table = RegisterNSTable()
        table.headerView = RegisterHeaderView(showsChk: reg.showsChk)
        table.cornerView = nil  // the stock header tile over the scroll bar, which our see-through header showed as a box
        table.usesAutomaticRowHeights = false
        table.rowHeight = Self.rowHeight
        table.usesAlternatingRowBackgroundColors = true
        table.style = .plain
        table.intercellSpacing = .zero
        let col = NSTableColumn(identifier: .init("row"))
        col.resizingMask = .autoresizingMask
        table.addTableColumn(col)
        table.columnAutoresizingStyle = .uniformColumnAutoresizingStyle
        table.dataSource = context.coordinator
        table.delegate = context.coordinator
        table.target = context.coordinator
        table.doubleAction = #selector(Coordinator.doubleClicked)
        table.menu = NSMenu()
        table.menu?.delegate = context.coordinator
        table.registerForDraggedTypes([.fileURL])
        table.onEscape = { [weak c = context.coordinator] in if c?.reg.editing != nil { c?.parent.cancel() } }
        table.onReturn = { [weak table, weak c = context.coordinator] in
            guard let table, let c, table.selectedRow >= 0, table.selectedRow < c.reg.shown.count else { return }
            c.parent.open(c.reg.shown[table.selectedRow].id)
        }
        let scroll = NSScrollView()
        scroll.documentView = table
        scroll.hasVerticalScroller = true
        context.coordinator.table = table
        for (name, action) in [(NSWindow.didResignKeyNotification, #selector(Coordinator.windowResignedKey(_:))),
                               (NSWindow.didBecomeKeyNotification, #selector(Coordinator.windowBecameKey(_:)))] {
            NotificationCenter.default.addObserver(context.coordinator, selector: action, name: name, object: nil)
        }
        return scroll
    }

    func updateNSView(_ scroll: NSScrollView, context: Context) {
        let c = context.coordinator
        c.parent = self
        guard let table = c.table, c.shownVersion != version else { return }
        c.shownVersion = version
        (table.headerView as? RegisterHeaderView)?.show(reg.names)
        let before = (index: c.editingIndex, opened: c.shownOpened, rows: table.numberOfRows)
        c.editingIndex = c.findEditingIndex()
        c.shownOpened = reg.opened
        #if DEBUG
        let t = Date()
        defer { print(String(format: "table: %d rows shown in %.0f ms", table.numberOfRows, Date().timeIntervalSince(t) * 1000)) }
        #endif
        // The same open row in the same place: reload the others only. Reloading it too rebuilds it, and the cursor jumps to Date.
        if let i = c.editingIndex, i == before.index, reg.opened == before.opened, c.numberOfRows(in: table) == before.rows {
            table.reloadData(forRowIndexes: IndexSet(integersIn: 0..<before.rows).subtracting([i]), columnIndexes: [0])
        } else {
            table.reloadData()
        }
        // The entry the Account menu acts on stays selected through a change to it, so its keys can follow one another (N18).
        if reg.editing == nil, let id = reg.selected, let i = reg.shown.firstIndex(where: { $0.id == id }), table.selectedRow != i {
            table.selectRowIndexes([i], byExtendingSelection: false)
        }
        c.syncSelection()  // the rows may have moved under the highlighted one
        if let id = reg.jumpTo, let i = reg.shown.firstIndex(where: { $0.id == id }) {
            reg.jumpTo = nil
            table.selectRowIndexes([i], byExtendingSelection: false)
            table.scrollRowToVisible(i)
            c.scrolledToBottom = true
        } else if let i = c.editingIndex {
            table.scrollRowToVisible(i)
        } else if !c.scrolledToBottom, table.numberOfRows > 0 {
            // Open at the newest entry.
            table.scrollRowToVisible(table.numberOfRows - 1)
            c.scrolledToBottom = true
        }
        if reg.wantsKeyboard {
            reg.wantsKeyboard = false
            // After the update: the closed row's field gives up the keyboard first.
            DispatchQueue.main.async { [weak table] in
                guard let table else { return }
                table.window?.makeFirstResponder(table)
                if table.selectedRow >= 0 { table.scrollRowToVisible(table.selectedRow) }
            }
        }
    }

    @MainActor
    final class Coordinator: NSObject, NSTableViewDataSource, NSTableViewDelegate, NSMenuDelegate {
        var parent: RegisterTable
        weak var table: RegisterNSTable?
        var shownVersion = -1
        var scrolledToBottom = false
        init(_ p: RegisterTable) { parent = p }

        var reg: RegisterState { parent.reg }
        var isNew: Bool { reg.editing == RegisterState.newRow }
        /// As of the last reload. Kept, not looked up: the table asks for every row's height.
        var editingIndex: Int?
        /// reg.opened as of the last reload.
        var shownOpened = -1
        func findEditingIndex() -> Int? {
            guard let id = reg.editing else { return nil }
            return isNew ? reg.shown.count : reg.shown.firstIndex { $0.id == id }
        }

        func numberOfRows(in tableView: NSTableView) -> Int { reg.shown.count + (isNew ? 1 : 0) }

        func tableView(_ tableView: NSTableView, heightOfRow row: Int) -> CGFloat {
            row == editingIndex ? RegisterTable.editHeight : RegisterTable.rowHeight
        }

        func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
            if row == editingIndex { return NSHostingView(rootView: parent.edit()) }
            // The rows can change just before the table reloads.
            guard row < reg.shown.count else { return nil }
            let r = reg.shown[row]
            let id = NSUserInterfaceItemIdentifier("read")
            let view = tableView.makeView(withIdentifier: id, owner: nil) as? NSHostingView<AnyView>
                ?? { let v = NSHostingView(rootView: AnyView(EmptyView())); v.identifier = id; return v }()
            view.rootView = AnyView(ReadRow(row: r, showsChk: reg.showsChk, names: reg.names, setCleared: { [weak self] in self?.parent.setCleared(r, $0) }).padding(.horizontal, 8))
            return view
        }

        // A text field getting the cursor in another window (a sheet in Manage) takes it from the open row for good.
        // So the field and caret are kept on leaving the window and put back on return, if nothing else has the cursor.
        private var typing: (field: NSView, range: NSRange)?
        @objc func windowResignedKey(_ n: Notification) {
            guard let table, let w = table.window, n.object as? NSWindow === w else { return }
            typing = (w.firstResponder as? NSTextView).flatMap { editor in
                (editor.delegate as? NSView).flatMap { $0.isDescendant(of: table) ? ($0, editor.selectedRange()) : nil }
            }
        }
        @objc func windowBecameKey(_ n: Notification) {
            guard let w = table?.window, n.object as? NSWindow === w, let (field, range) = typing else { return }
            typing = nil
            guard w.firstResponder === w, field.window === w, w.makeFirstResponder(field),
                  let editor = w.firstResponder as? NSTextView, NSMaxRange(range) <= (editor.string as NSString).length else { return }
            editor.setSelectedRange(range)
        }

        /// reg.selected follows the highlighted row, for the Account menu.
        func syncSelection() {
            guard let t = table else { return }
            let id = t.selectedRow >= 0 && t.selectedRow < reg.shown.count ? reg.shown[t.selectedRow].id : nil
            if reg.selected != id { reg.selected = id }
        }
        func tableViewSelectionDidChange(_ notification: Notification) { syncSelection() }

        @objc func doubleClicked() {
            guard let t = table, t.clickedRow >= 0, t.clickedRow < reg.shown.count else { return }
            parent.open(reg.shown[t.clickedRow].id)
        }

        // Right-click menu, built for the clicked row.
        private var actions: [() -> Void] = []
        func menuNeedsUpdate(_ menu: NSMenu) {
            menu.removeAllItems()
            actions = []
            guard let t = table, t.clickedRow >= 0, t.clickedRow < reg.shown.count else { return }
            for (title, action) in parent.menu(reg.shown[t.clickedRow]) {
                let item = NSMenuItem(title: title, action: #selector(menuItem(_:)), keyEquivalent: "")
                item.target = self
                item.tag = actions.count
                actions.append(action)
                menu.addItem(item)
            }
        }
        @objc func menuItem(_ item: NSMenuItem) { actions[item.tag]() }

        // A statement dropped anywhere on the register: AppKit outlines the whole table while it is over it.
        private func statement(_ info: NSDraggingInfo) -> URL? {
            guard parent.dropStatement != nil,
                  let url = info.draggingPasteboard.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true])?.first as? URL,
                  url.pathExtension.lowercased() == "csv" else { return nil }
            return url
        }
        func tableView(_ t: NSTableView, validateDrop info: NSDraggingInfo, proposedRow row: Int,
                       proposedDropOperation op: NSTableView.DropOperation) -> NSDragOperation {
            guard statement(info) != nil else { return [] }
            t.setDropRow(-1, dropOperation: .on)
            return .copy
        }
        func tableView(_ t: NSTableView, acceptDrop info: NSDraggingInfo, row: Int, dropOperation: NSTableView.DropOperation) -> Bool {
            guard let url = statement(info) else { return false }
            parent.dropStatement?(url)
            return true
        }
    }
}
