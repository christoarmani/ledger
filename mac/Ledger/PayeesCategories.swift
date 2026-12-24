import SwiftUI

/// Wireframe 10: the memorized payee list, used only for autofill. Changes here never touch register entries,
/// except Merge/Rename, which renames the payee on every entry.
struct PayeesView: View {
    let model: AppModel
    @State private var payees: [Payee] = []
    @State private var categoryNames: [Int64: String] = [:]
    /// "[Savings]" by account id.
    @State private var transferNames: [Int64: String] = [:]
    @State private var search = ""
    @State private var selection: Int64?
    @State private var editing: Payee?
    @State private var merging: Merging?
    /// `into` is the name Merge/Rename starts with: the other payee of a possible merge, or nil for the payee's own.
    /// One value, or the sheet would open with the `into` from before.
    struct Merging: Identifiable { let payee: Payee; let into: String?; var id: Int64 { payee.id } }
    @State private var deleting: Payee?
    /// Payees that look like the same one written twice, whatever the search.
    @State private var merges: [(from: Payee, into: String)] = []
    /// The names the look-alike scan last ran on, in order, and what it found: a change elsewhere (a tick) doesn't rerun it.
    @State private var scanned: (names: [String], found: [MergeSuggestion]) = ([], [])
    @State private var boxNames = BoxNames()
    /// How many payees the file has, whatever the search; nil until loaded.
    @State private var total: Int?

    var body: some View {
        VStack(spacing: 0) {
            if total == 0 {
                // No action: payees are added from the register.
                ContentUnavailableView("No Payees", systemImage: "person.2",
                                       description: Text("Payees are added as you enter transactions."))
            } else if payees.isEmpty && !search.isEmpty && total != nil {
                ContentUnavailableView.search(text: search)
            } else {
                Table(payees, selection: $selection) {
                    TableColumn("Name", value: \.name)
                    // Text left, numbers right, money at the edge like the register (Chris, 2026-12-04).
                    TableColumn("Category") { p in Text(p.isSplit ? RegisterState.splitText : RegisterState.categoryText(category: p.categoryId, transfer: p.transferAccountId, categoryNames, transferNames)) }
                    TableColumn("Last Used") { p in Text(p.lastUsedOn.map { Format.date($0) } ?? "") }.width(Col.date).alignment(.trailing)
                    TableColumn("Last Amount") { p in
                        MoneyCell(p.amountCents)
                    }
                    .width(Col.amount)
                }
                .monospacedDigit()
                .contextMenu(forSelectionType: Int64.self) { ids in
                    if let p = payees.first(where: { ids.contains($0.id) }) {
                        Button("Edit…") { editing = p }
                        Button("Merge/Rename…") { merging = Merging(payee: p, into: nil) }
                        Button("Delete", role: .destructive) { deleting = p }
                    }
                } primaryAction: { ids in
                    editing = payees.first { ids.contains($0.id) }
                }
                .onDeleteCommand { deleting = payees.first { $0.id == selection } }  // the Delete key asks, as the menu's Delete does (N18)
            }
        }
        .task(id: model.revision) { await reload() }
        .focusedSceneValue(\.manageActions, payees.first { $0.id == selection }.map { p in
            ManageActions(mergePayee: { merging = Merging(payee: p, into: nil) })
        })
        .task(id: "\(model.revision) \(search)") {
            // Waits for a pause in typing; the next key cancels this one.
            if !search.isEmpty { try? await Task.sleep(for: .milliseconds(200)) }
            guard !Task.isCancelled, let file = model.file else { return }
            do { payees = try file.payees(search: search) } catch { model.alert = AppModel.message(error) }
        }
        .sheet(item: $editing) { PayeeEditSheet(model: model, payee: $0, categoryNames: categoryNames, transferNames: transferNames, boxNames: boxNames) }
        .sheet(item: $merging) { PayeeMergeSheet(model: model, payee: $0.payee, suggested: $0.into) }
        .deleteDialog(deleting?.name ?? "", isPresented: Binding(isSet: $deleting), presenting: deleting,
                      message: "It’s removed from the autofill list. Register entries keep this payee.") { d in
            model.run { try $0.deletePayee(id: d.id) }
        }
        .textControlSize()  // the toolbar stays outside it, or its circles turn into ovals
        .toolbar {
            // Nothing to filter in a file with no payees. Possible Merges stays, or the toolbar loses its last
            // item and the title bar gets shorter than on the other pages.
            if total != 0 {
                ToolbarGap()
                ToolbarItem { FilterField(text: $search, prompt: "Filter Payees") }
            }
            ToolbarGap()
            ToolbarItem {
                Menu("Possible Merges", systemImage: "arrow.triangle.merge") {
                    if merges.isEmpty { Text("No payees look alike") }
                    ForEach(merges, id: \.from.id) { m in
                        Button("\(m.from.name)  →  \(m.into)") { merging = Merging(payee: m.from, into: m.into) }
                            .accessibilityLabel("Merge \(m.from.name) into \(m.into)")
                    }
                }
                .help("Possible Merges")
            }
        }
    }

    /// Everything but the list itself, which also follows the search.
    private func reload() async {
        guard let file = model.file else { return }
        do {
            boxNames = try BoxNames(file)
            let maps = try RegisterState.categoryMaps(file)
            categoryNames = maps.0
            transferNames = maps.1
            // The one used last is kept. Compares every payee with every other, so off the main thread.
            let all = try file.payees(search: "").sorted { ($0.lastUsedOn ?? "") > ($1.lastUsedOn ?? "") }
            total = all.count
            let names = all.map(\.name)
            if names != scanned.names {
                #if DEBUG
                print("payees: look-alike scan of \(names.count) names")
                #endif
                let found = await Task.detached { similarPayees(names: names) }.value
                guard !Task.isCancelled else { return }
                scanned = (names, found)
            }
            merges = scanned.found.compactMap { m in all.first { $0.name == m.from }.map { ($0, m.into) } }
        } catch {
            model.alert = AppModel.message(error)
        }
    }
}

extension Payee: Identifiable {}

/// Edits what autofill fills in for a payee.
struct PayeeEditSheet: View {
    let model: AppModel
    let payee: Payee
    let categoryNames: [Int64: String]
    let transferNames: [Int64: String]
    let boxNames: BoxNames
    @Environment(\.dismiss) private var dismiss
    @State private var amount = ""
    @State private var category = ""
    /// Statement bank names linked to this payee (card statement import); Remove takes one out when Save is pressed.
    @State private var bankNames: [String] = []
    @State private var removed: Set<String> = []
    @State private var error: String?

    var body: some View {
        FormSheet(title: "Edit \(payee.name)", error: error, main: "Save", action: save) {
            TextField("Amount", text: $amount, prompt: Text("None")).moneyField($amount)
            if payee.isSplit {
                LabeledContent("Category", value: RegisterState.splitText)
            } else {
                LabeledContent("Category") {
                    SuggestField(title: "Category", text: $category, names: boxNames.all, pick: boxNames.pick, parts: true, prompt: Text("None")).labelsHidden()
                }
            }
            let shown = bankNames.filter { !removed.contains($0) }
            if !shown.isEmpty {
                Section {
                    ForEach(shown, id: \.self) { n in
                        LabeledContent(n) { Button("Remove") { removed.insert(n) } }
                    }
                } header: {
                    Text("Bank Names")
                } footer: {
                    Text("A statement line with one of these names gets this payee.").foregroundStyle(.secondary)
                }
            }
        }
        .onAppear {
            do { bankNames = try model.file?.payeeBankNames(payeeId: payee.id) ?? [] } catch { self.error = AppModel.message(error) }
            amount = payee.amountCents.map(Format.money) ?? ""
            category = RegisterState.categoryText(category: payee.categoryId, transfer: payee.transferAccountId, categoryNames, transferNames)
        }
    }

    private func save() {
        var cents: Int64?
        if !amount.isEmpty {
            guard let c = parseMoney(text: amount) else { error = "Enter the amount as a number."; return }
            cents = c
        }
        var cat = payee.categoryId
        var xfer = payee.transferAccountId
        if !payee.isSplit {
            func ids(_ names: [Int64: String]) -> [String: Int64] { Dictionary(names.map { ($1.lowercased(), $0) }) { a, _ in a } }
            var box = SplitInput(categoryId: nil, transferAccountId: nil, amountCents: 0, memo: "")
            do { try box.setCategory(category, ids(categoryNames), ids(transferNames)) } catch { self.error = error.message; return }
            (cat, xfer) = (box.categoryId, box.transferAccountId)
        }
        error = model.tried { file in
            try file.editPayee(id: payee.id, amountCents: cents, categoryId: cat, transferAccountId: xfer)
            for n in removed { try file.removeBankName(bankName: n) }
        }
        if error == nil { dismiss() }
    }
}

/// One box for both: another payee's name merges into it, any other name renames. The note and the button say which.
struct PayeeMergeSheet: View {
    let model: AppModel
    let payee: Payee
    let suggested: String?
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    @State private var others: [Payee] = []
    @State private var error: String?

    private var text: String { name.trimmingCharacters(in: .whitespaces) }
    private var ready: Bool { !text.isEmpty && text != payee.name }
    /// Capitals don't matter, except to tell apart two payees that differ only by them.
    private var into: Payee? {
        guard ready else { return nil }
        return others.first { $0.name == text } ?? others.first { $0.name.caseInsensitiveCompare(text) == .orderedSame }
    }
    private var note: String {
        if !ready { return "Type a new name, or search for another payee to merge into." }
        guard let into else { return "Renames \(payee.name) to \(text) on every entry." }
        return "Merges into \(into.name). Every \(payee.name) entry will show \(into.name), which keeps its own autofill amount and category."
    }

    var body: some View {
        FormSheet(title: "Merge/Rename \(payee.name)", error: error, main: into == nil ? "Rename" : "Merge", disabled: !ready, action: {
            error = model.tried { try $0.mergePayee(id: payee.id, newName: into?.name ?? name) }
            if error == nil { dismiss() }
        }) {
            Section {
                LabeledContent("Rename to, or merge into") {
                    SuggestField(title: "Name", text: $name, names: others.map(\.name), complete: false).labelsHidden()
                }
            } footer: {
                Text(note)
            }
        }
        .onAppear {
            name = suggested ?? payee.name
            others = ((try? model.file?.payees(search: "")) ?? []).filter { $0.id != payee.id }
        }
    }
}

/// Wireframe 11: categories nested up to 3 levels (shown as an outline). Transfers aren't listed.
struct CategoriesView: View {
    let model: AppModel
    @State private var rows: [CategoryRow] = []
    /// Every category, whatever the search and filter: what New Category and Delete offer.
    @State private var all: [CategoryRow] = []
    @State private var search = ""
    @State private var filter = CategoryFilter.all
    @State private var selection: Int64?
    @State private var editing: CategoryRow?
    @State private var creating = false
    @State private var deleting: CategoryRow?
    /// A category in use, after the delete question: its replacement is picked in a sheet.
    @State private var replacing: CategoryRow?
    /// False until the first load, so an empty file's zero state doesn't flash on a full one.
    @State private var loaded = false
    /// The Hidden section at the bottom: open until closed, then remembered (Chris, 2026-12-04).
    @AppStorage("categories.hiddenExpanded") private var hiddenExpanded = true
    /// A category, or (row nil) the Hidden section's header row.
    struct Node: Identifiable {
        let row: CategoryRow?
        var children: [Node]?
        var id: Int64 { row?.id ?? -1 }
    }

    private var shown: [CategoryRow] { rows.filter { !$0.hidden } }
    private var hiddenRows: [Node] { rows.filter(\.hidden).map { Node(row: $0) } }

    /// Searching shows a flat list; otherwise the outline. A shown category under a hidden one moves to the top level.
    private var nodes: [Node] {
        if !search.isEmpty { return shown.map { Node(row: $0) } }
        let ids = Set(shown.map(\.id))
        func kids(_ parent: Int64?) -> [Node] {
            shown.filter { parent == nil ? $0.parentId.map { !ids.contains($0) } ?? true : $0.parentId == parent }.map { r in
                let k = kids(r.id)
                return Node(row: r, children: k.isEmpty ? nil : k)
            }
        }
        return kids(nil)
    }

    /// Hidden categories are greyed out.
    private func cell(_ text: String, _ n: Node) -> some View { GreyedText(text, n.row?.hidden == true) }

    @ViewBuilder private func nameCell(_ n: Node) -> some View {
        if let r = n.row, r.hidden {
            // Full path: it's no longer under its parent.
            Label(r.fullName, systemImage: "eye.slash").foregroundStyle(.secondary)
                .accessibilityElement(children: .ignore).accessibilityLabel("\(r.fullName), hidden")
        } else if let r = n.row {
            // Full path when searching, or when its parent is hidden and it sits at the top level.
            let underParent = r.parentId.map { p in shown.contains { $0.id == p } } ?? true
            cell(search.isEmpty && underParent ? r.name : r.fullName, n)
        } else {
            // The same eye.slash as its rows, so the header reads as the hidden group, not a category.
            GroupHeaderRow(title: "Hidden", count: rows.filter(\.hidden).count, symbol: "eye.slash", one: "category", many: "categories")
        }
    }

    var body: some View {
        Group {
            if loaded && all.isEmpty {
                ContentUnavailableView {
                    Label("No Categories", systemImage: "folder")
                } description: {
                    Text("Categories group your entries so reports can total them.")
                } actions: {
                    newButton
                }
            } else if loaded && rows.isEmpty && !search.isEmpty {
                ContentUnavailableView.search(text: search)
            } else if loaded && rows.isEmpty {
                ContentUnavailableView {
                    Label(filter == .income ? "No Income Categories" : "No Expense Categories", systemImage: "folder")
                } description: {
                    Text(filter == .income ? "Income categories you add are listed here." : "Expense categories you add are listed here.")
                } actions: {
                    newButton
                }
            } else {
                table
            }
        }
        .task(id: "\(model.revision) \(search) \(String(describing: filter))") { reload() }
        .focusedSceneValue(\.manageActions, rows.first { $0.id == selection }.map { c in
            ManageActions(categoryHidden: c.hidden, toggleHidden: { toggleHidden(c) })
        })
        .sheet(isPresented: $creating) { CategorySheet(model: model, category: nil, parents: all.filter { $0.depth < 3 }, parentId: selection) }
        .sheet(item: $editing) { CategorySheet(model: model, category: $0, parents: [], parentId: nil) }
        // The same question as every delete; one in use then asks for its replacement in the sheet.
        .deleteDialog(deleting?.fullName ?? "", isPresented: Binding(isSet: $deleting), presenting: deleting,
                      message: "If entries, schedules or payees use it, you choose a category to put in its place.") { c in
            guard let file = model.file else { return }
            do {
                if try file.categoryInUse(id: c.id) { replacing = c } else { model.run { try $0.deleteCategory(id: c.id, replacement: nil) } }
            } catch {
                model.alert = AppModel.message(error)
            }
        }
        .sheet(item: $replacing) { c in CategoryDeleteSheet(model: model, category: c, others: all.filter { $0.id != c.id }) }
        .textControlSize()  // the toolbar stays outside it, or its circles turn into ovals
        .toolbar {
            // Nothing to filter in a file with no categories.
            if !(loaded && all.isEmpty) {
                ToolbarItem(placement: .principal) {
                    Picker("Show", selection: $filter) {
                        Text("All").tag(CategoryFilter.all)
                        Text("Income").tag(CategoryFilter.income)
                        Text("Expense").tag(CategoryFilter.expense)
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                }
                ToolbarGap()
                ToolbarItem { FilterField(text: $search, prompt: "Filter Categories") }
            }
            ToolbarGap()
            ToolbarItem(placement: .primaryAction) {
                Button("New Category…", systemImage: "plus") { creating = true }.help("New Category")
            }
        }
    }

    private func toggleHidden(_ c: CategoryRow) {
        model.run { try $0.editCategory(id: c.id, name: c.name, income: c.kind == "income", description: c.description, hidden: !c.hidden) }
    }

    /// The zero states' button: the same as the toolbar's +.
    private var newButton: some View {
        Button("New Category…") { creating = true }.controlSize(.large)
    }

    /// Shown categories as an outline, then the Hidden section (with the same type and filter) when it has any.
    private var table: some View {
        Table(of: Node.self, selection: $selection) {
            TableColumn("Name") { n in nameCell(n) }
            TableColumn("Type") { n in cell(n.row?.kind.capitalized ?? "", n) }.width(Col.type)
            TableColumn("Description") { n in cell(n.row?.description ?? "", n) }
        } rows: {
            OutlineGroup(nodes, children: \.children) { TableRow($0) }
            if !hiddenRows.isEmpty {
                DisclosureTableRow(Node(row: nil), isExpanded: $hiddenExpanded) {
                    ForEach(hiddenRows) { TableRow($0) }
                }
            }
        }
        .contextMenu(forSelectionType: Int64.self) { ids in
            if let c = rows.first(where: { ids.contains($0.id) }) {
                Button("Edit…") { editing = c }
                Button(c.hidden ? "Unhide" : "Hide") { toggleHidden(c) }
                Divider()
                Button("Delete", role: .destructive) { deleting = c }
            }
        } primaryAction: { ids in
            editing = rows.first { ids.contains($0.id) }
        }
        .onDeleteCommand { deleting = rows.first { $0.id == selection } }  // the Delete key asks, as the menu's Delete does (N18)
    }

    private func reload() {
        guard let file = model.file else { return }
        do {
            rows = try file.categories(search: search, filter: filter).filter { $0.kind != "transfer" }
            all = try file.categories(search: "", filter: .all).filter { $0.kind != "transfer" }
            loaded = true
        } catch {
            model.alert = AppModel.message(error)
        }
    }
}

extension CategoryRow: Identifiable {}

/// New Category (with a parent) or Edit Category.
struct CategorySheet: View {
    let model: AppModel
    let category: CategoryRow?
    /// Possible parents for a new category (fewer than 3 levels deep).
    let parents: [CategoryRow]
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    @State private var parentId: Int64?
    @State private var income = false
    @State private var description = ""
    @State private var hidden = false
    @State private var error: String?

    init(model: AppModel, category: CategoryRow?, parents: [CategoryRow], parentId: Int64?) {
        self.model = model
        self.category = category
        self.parents = parents
        _parentId = State(initialValue: parents.contains { $0.id == parentId } ? parentId : nil)
    }

    var body: some View {
        FormSheet(title: category == nil ? "New Category" : "Edit Category", error: error, main: category == nil ? "Create" : "Save", disabled: name.trimmingCharacters(in: .whitespaces).isEmpty, action: save) {
            Section {
                TextField("Name", text: $name)
                if category == nil {
                    Picker("Subcategory of", selection: $parentId) {
                        Text("None").tag(Int64?.none)
                        ForEach(parents, id: \.id) { Text($0.fullName).tag(Int64?.some($0.id)) }
                    }
                }
                Picker("Type", selection: $income) {
                    Text("Expense").tag(false)
                    Text("Income").tag(true)
                }
                .pickerStyle(.segmented)
                TextField("Description", text: $description)
            }
            Section {
                Toggle("Hidden", isOn: $hidden).toggleStyle(.switch)
            } footer: {
                Text("Left out of category boxes. Entries that use it keep it.")
            }
        }
        .onAppear {
            if let c = category { name = c.name; income = c.kind == "income"; description = c.description; hidden = c.hidden }
            else if let p = parents.first(where: { $0.id == parentId }) { income = p.kind == "income" }
        }
    }

    private func save() {
        guard let file = model.file else { return }
        do {
            if let c = category {
                try file.editCategory(id: c.id, name: name, income: income, description: description, hidden: hidden)
            } else {
                let id = try file.createCategory(parentId: parentId, name: name, income: income, description: description)
                if hidden { try file.editCategory(id: id, name: name, income: income, description: description, hidden: true) }
            }
            model.changed()
            dismiss()
        } catch {
            self.error = AppModel.message(error)
        }
    }
}

/// Deletes a category; when it's in use, the core asks for a replacement and this sheet offers one.
struct CategoryDeleteSheet: View {
    let model: AppModel
    let category: CategoryRow
    let others: [CategoryRow]
    @Environment(\.dismiss) private var dismiss
    @State private var replacement: Int64?
    @State private var error: String?

    var body: some View {
        FormSheet(title: "Delete \(category.fullName)", error: error, main: "Delete", role: .destructive, action: delete) {
            Picker("Replace with", selection: $replacement) {
                Text("None (only if unused)").tag(Int64?.none)
                ForEach(others, id: \.id) { Text($0.fullName).tag(Int64?.some($0.id)) }
            }
        }
    }

    private func delete() {
        guard let file = model.file else { return }
        do {
            try file.deleteCategory(id: category.id, replacement: replacement)
            model.changed()
            dismiss()
        } catch {
            self.error = AppModel.message(error)
        }
    }
}
