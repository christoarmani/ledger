import SwiftUI

/// The names a category box offers.
struct BoxNames {
    /// What typing finds: everything, hidden categories too.
    var all: [String] = []
    /// What the arrow lists: no hidden categories or closed accounts; categories first, then transfers.
    var pick: [String] = []

    init() {}
    /// Without `account`'s own transfer. `transfers: false` for lines that can't be one (Reconcile details).
    init(_ file: LedgerFile, account: Int64? = nil, transfers: Bool = true) throws {
        let rows = try file.categories(search: "", filter: .all).filter { $0.kind != "transfer" || (transfers && $0.id != account) }
        all = rows.map(\.fullName)
        let shown = rows.filter { !$0.hidden }
        pick = shown.filter { $0.kind != "transfer" }.map(\.fullName) + shown.filter { $0.kind == "transfer" }.map(\.fullName)
    }
}

/// A stock text field that suggests names and completes while typing, like Quicken (SPEC, "Category and payee boxes complete"):
/// the first name that starts with the text is filled in with the added part selected, and leaving the box takes it.
/// Backspace, Delete and Esc go back to what was typed. With `pick`, an arrow lists everything. Windows: Typeahead.cs.
struct SuggestField: View {
    let title: String
    @Binding var text: String
    let names: [String]
    var pick: [String]?
    /// False only lists, so a rename can't turn into a merge.
    var complete = true
    /// For categories: leaving also takes a subcategory or account that starts with the text.
    var parts = false
    var prompt: Text?
    /// A name picked from the list with the mouse; the register moves on to Payment, which fills the memorized amount and category.
    var onPick: (() -> Void)?

    @State private var selection: TextSelection?
    @FocusState private var focused: Bool
    /// What the user typed; `filled` is what the box was given instead.
    @State private var typed = ""
    @State private var filled: String?
    @State private var entered = ""
    @State private var escaped = false
    /// Watches for clicks in the suggestion list while the box has focus.
    @State private var clickMonitor: Any?

    var body: some View {
        HStack(spacing: 2) {
            TextField(title, text: $text, selection: $selection, prompt: prompt)
                .focused($focused)
                .textInputSuggestions {
                    if focused, typed != entered {
                        ForEach(suggestions(names: names, typed: typed), id: \.self) { Text($0).textInputCompletion($0) }
                    }
                }
                .onChange(of: text) { _, new in changed(new) }
                .onChange(of: focused) { _, now in
                    if now { entered = text; typed = text; filled = nil; escaped = false } else { finish() }
                    watchClicks(now)
                }
                .onDisappear { watchClicks(false) }
                .onKeyPress(.tab) {
                    // Tab takes the name highlighted with the arrow keys, as Return does (Chris, 2026-12-05).
                    if let n = highlighted() { typed = n; filled = nil; text = n }
                    return .ignored
                }
                .onKeyPress(.return) { finish(); return .ignored }  // before a row or a sheet's main button reads it
                .onKeyPress(.escape) {
                    escaped = true
                    guard let f = filled, text == f else { return .ignored }
                    filled = nil
                    text = typed
                    return .handled
                }
            if let pick {
                Menu("Choose \(title)", systemImage: "chevron.down") {
                    ForEach(pick, id: \.self) { n in Button(n) { typed = n; filled = nil; entered = n; text = n } }
                }
                .labelStyle(.iconOnly)
                .menuStyle(.borderlessButton)
                .menuIndicator(.hidden)
                .fixedSize()
                .help("Choose \(title)")
            }
        }
    }

    private func changed(_ new: String) {
        guard new != filled else { return }
        // A click in the list: take the name and close the list (Chris, 2026-12-05).
        if focused, names.contains(new), let e = NSApp.currentEvent, e.type == .leftMouseDown || e.type == .leftMouseUp {
            typed = new; filled = nil; entered = new
            onPick?()
            return
        }
        let was = filled
        filled = nil
        // The capitals the user typed come back when the name they were changed for no longer fits.
        var now = new
        if let was, new.count >= typed.count, new.hasPrefix(was.prefix(typed.count)) { now = typed + new.dropFirst(typed.count) }
        // One more character is typing. Anything else (deleting, pasting, a picked name) is taken as it is.
        guard focused, complete, now.count == typed.count + 1 else {
            typed = now
            if now != text { text = now }
            return
        }
        let atEnd = now.hasPrefix(typed)
        typed = now
        guard atEnd, let full = suggestions(names: names, typed: now).first(where: { $0.range(of: now, options: [.caseInsensitive, .anchored]) != nil }) else {
            if now != text { text = now }
            return
        }
        filled = full
        text = full
        selection = TextSelection(range: full.index(full.startIndex, offsetBy: now.count)..<full.endIndex)
    }

    private func finish() {
        guard complete, !escaped, text != entered, let name = completeName(names: names, typed: text, parts: parts), name != text else { return }
        filled = name
        text = name
    }
}

extension SuggestField {
    /// The suggestion list's highlighted row, read from its table: SwiftUI doesn't expose it.
    /// shortcut: relies on SwiftUI's suggestions window holding an NSTableView in list order; if an OS update changes that, Tab
    /// just falls back to completing what was typed.
    private func highlighted() -> String? {
        guard let w = NSApp.windows.first(where: { $0.isVisible && Self.isSuggestions($0) }),
              let table = w.contentView.flatMap(Self.table(in:)), table.selectedRow >= 0 else { return nil }
        let list = suggestions(names: names, typed: typed)
        return table.selectedRow < list.count ? list[table.selectedRow] : nil
    }

    private static func isSuggestions(_ w: NSWindow) -> Bool { String(describing: type(of: w)).contains("Suggestions") }

    /// A click on the name already in the box changes no text, so `changed` never closes the list; this does (Chris, 2026-12-05).
    /// shortcut: knows the list by its window's class name, as `highlighted` does.
    private func watchClicks(_ on: Bool) {
        if let m = clickMonitor { NSEvent.removeMonitor(m); clickMonitor = nil }
        guard on else { return }
        clickMonitor = NSEvent.addLocalMonitorForEvents(matching: .leftMouseUp) { e in
            if let w = e.window, Self.isSuggestions(w) {
                // After the click is handled: a click that changed the text has already been taken by `changed`.
                DispatchQueue.main.async {
                    guard focused, text != entered, names.contains(text) else { return }
                    typed = text; filled = nil; entered = text
                    onPick?()
                }
            }
            return e
        }
    }

    private static func table(in v: NSView) -> NSTableView? {
        if let t = v as? NSTableView { return t }
        for s in v.subviews { if let t = table(in: s) { return t } }
        return nil
    }
}
