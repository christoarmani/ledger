import AppKit
import SwiftUI

// AppKit table wrapped for SwiftUI (approved by Chris 2026-12-01 after the List failed to open at the bottom).
// Only the scrolling container is AppKit; each row is the same SwiftUI ReadRow / EditRow in an NSHostingView.

final class RegisterNSTable: NSTableView {
    var onReturn: (() -> Void)?
    override func keyDown(with event: NSEvent) {
        if event.keyCode == 36 || event.keyCode == 76 { onReturn?() } else { super.keyDown(with: event) }
    }
}

/// Edit row with its own focus scope (it lives in its own hosting view).
struct EditHost: View {
    @Bindable var reg: Register
    @FocusState private var focus: Field?
    var body: some View {
        EditRow(reg: reg, focus: $focus)
            .padding(.horizontal, 8)
            .onAppear { DispatchQueue.main.async { focus = .date } }
            .onChange(of: reg.editing) { DispatchQueue.main.async { focus = .date } }
    }
}

struct RegisterTable: NSViewRepresentable {
    let reg: Register
    let version: Int          // changes whenever rows or editing change, so SwiftUI calls updateNSView
    static let rowHeight: CGFloat = 40, editHeight: CGFloat = 64

    func makeCoordinator() -> Coordinator { Coordinator(reg: reg) }

    func makeNSView(context: Context) -> NSScrollView {
        let table = RegisterNSTable()
        table.headerView = nil
        table.usesAutomaticRowHeights = false
        table.rowHeight = Self.rowHeight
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
        table.onReturn = { [weak table] in
            guard let table, table.selectedRow >= 0, reg.editing == nil else { return }
            reg.beginEdit(reg.entries[table.selectedRow].id)
        }
        let scroll = NSScrollView()
        scroll.documentView = table
        scroll.hasVerticalScroller = true
        context.coordinator.table = table
        let t = Date()
        table.reloadData()
        table.scrollRowToVisible(reg.entries.count - 1)
        print(String(format: "table: loaded and scrolled to bottom in %.0f ms", Date().timeIntervalSince(t) * 1000))
        return scroll
    }

    func updateNSView(_ scroll: NSScrollView, context: Context) {
        let c = context.coordinator
        guard let table = c.table, c.shownVersion != version else { return }
        c.shownVersion = version
        table.reloadData()
        if let id = reg.editing, let i = reg.entries.firstIndex(where: { $0.id == id }) {
            table.scrollRowToVisible(i)
        }
    }

    final class Coordinator: NSObject, NSTableViewDataSource, NSTableViewDelegate {
        let reg: Register
        weak var table: RegisterNSTable?
        var shownVersion = -1
        init(reg: Register) { self.reg = reg }

        func numberOfRows(in tableView: NSTableView) -> Int { reg.entries.count }

        func tableView(_ tableView: NSTableView, heightOfRow row: Int) -> CGFloat {
            reg.entries[row].id == reg.editing ? RegisterTable.editHeight : RegisterTable.rowHeight
        }

        func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
            let e = reg.entries[row]
            if e.id == reg.editing {
                return NSHostingView(rootView: EditHost(reg: reg))
            }
            let id = NSUserInterfaceItemIdentifier("read")
            let view = tableView.makeView(withIdentifier: id, owner: nil) as? NSHostingView<AnyView>
                ?? { let v = NSHostingView(rootView: AnyView(EmptyView())); v.identifier = id; return v }()
            view.rootView = AnyView(ReadRow(e: e, balance: reg.balances[row]).padding(.horizontal, 8))
            return view
        }

        @objc func doubleClicked() {
            guard let t = table, t.clickedRow >= 0 else { return }
            reg.beginEdit(reg.entries[t.clickedRow].id)
        }
    }
}
