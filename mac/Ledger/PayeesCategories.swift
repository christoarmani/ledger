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
    @State private var boxNames = BoxNames()
    @State private var autoDelete = 0

    var body: some View {
        VStack(spacing: 0) {
            Table(payees, selection: $selection) {
                TableColumn("Name", value: \.name)
                TableColumn("Last Amount") { p in
                    Text(p.amountCents.map(Format.money) ?? "").frame(maxWidth: .infinity, alignment: .trailing)
                }
                .width(110)
                TableColumn("Category") { p in Text(p.isSplit ? "--Split--" : p.categoryId.flatMap { categoryNames[$0] } ?? p.transferAccountId.flatMap { transferNames[$0] } ?? "") }
                TableColumn("Last Used") { p in Text(p.lastUsedOn.map { Format.date($0) } ?? "") }.width(90).alignment(.trailing)
            }
            .monospacedDigit()
            .contextMenu(forSelectionType: Int64.self) { ids in
                if let p = payees.first(where: { ids.contains($0.id) }) {
                    Button("Edit") { editing = p }
                    Button("Merge/Rename") { merging = Merging(payee: p, into: nil) }
                    Button("Delete", role: .destructive) { deleting = p }
                }
            } primaryAction: { ids in
                editing = payees.first { ids.contains($0.id) }
            }
            Divider()
            HStack {
                Picker("Delete payees not used for", selection: Binding(get: { autoDelete }, set: setAutoDelete)) {
                    Text("Off").tag(0)
                    Text("12 months").tag(12)
                    Text("18 months").tag(18)
                    Text("24 months").tag(24)
                }
                .fixedSize()
                Spacer()
            }
            .padding(12)
        }
        .searchable(text: $search, prompt: "Search payees")
        .task(id: model.revision) { await reload() }
        .task(id: "\(model.revision) \(search)") {
            // Waits for a pause in typing; the next key cancels this one.
            if !search.isEmpty { try? await Task.sleep(for: .milliseconds(200)) }
            guard !Task.isCancelled, let file = model.file else { return }
            do { payees = try file.payees(search: search) } catch { model.alert = AppModel.message(error) }
        }
        .sheet(item: $editing) { PayeeEditSheet(model: model, payee: $0, categoryNames: categoryNames, transferNames: transferNames, boxNames: boxNames) }
        .sheet(item: $merging) { PayeeMergeSheet(model: model, payee: $0.payee, suggested: $0.into) }
        .confirmationDialog("Delete “\(deleting?.name ?? "")”?", isPresented: Binding(get: { deleting != nil }, set: { if !$0 { deleting = nil } }),
                            presenting: deleting) { d in
            Button("Delete", role: .destructive) { model.run { try $0.deletePayee(id: d.id) } }
        } message: { _ in
            Text("It's removed from the autofill list. Register entries keep this payee.")
        }
        .textControlSize()  // the toolbar stays outside it, or its circles turn into ovals
        .toolbar {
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

    /// Only a user's pick writes the setting (reload sets autoDelete without running this).
    private func setAutoDelete(_ months: Int) {
        autoDelete = months
        model.run {
            try $0.setSetting(key: "payees.auto_delete_months", value: months == 0 ? nil : String(months))
            if months > 0, let today = Format.iso(Format.today()) { _ = try $0.applyPayeeAutoDelete(today: today) }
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
            autoDelete = Int(try file.setting(key: "payees.auto_delete_months") ?? "") ?? 0
            // The one used last is kept. Compares every payee with every other, so off the main thread.
            let all = try file.payees(search: "").sorted { ($0.lastUsedOn ?? "") > ($1.lastUsedOn ?? "") }
            let found = await Task.detached { PayeeMatch.find(all.map(\.name)) }.value
            guard !Task.isCancelled else { return }
            merges = found.compactMap { m in all.first { $0.name == m.from }.map { ($0, m.into) } }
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
    @State private var error: String?

    var body: some View {
        VStack(spacing: 0) {
            Text("Edit \(payee.name)").font(.headline)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding([.horizontal, .top], 20)
            Form {
                TextField("Amount", text: $amount, prompt: Text("None"))
                if payee.isSplit {
                    LabeledContent("Category", value: "--Split--")
                } else {
                    LabeledContent("Category") {
                        SuggestField(title: "Category", text: $category, names: boxNames.all, pick: boxNames.pick, parts: true, prompt: Text("None")).labelsHidden()
                    }
                }
                if let error { Text(error).foregroundStyle(.red) }
            }
            .formStyle(.grouped)
            Divider()
            HStack {
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Save", action: save).keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent)
            }
            .padding(20)
        }
        .frame(width: 480)
        .onAppear {
            amount = payee.amountCents.map(Format.money) ?? ""
            category = payee.categoryId.flatMap { categoryNames[$0] } ?? payee.transferAccountId.flatMap { transferNames[$0] } ?? ""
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
            let name = category.trimmingCharacters(in: .whitespaces).lowercased()
            cat = nil; xfer = nil
            if name.hasPrefix("[") {
                guard let id = transferNames.first(where: { $0.value.lowercased() == name })?.key else {
                    error = "There's no account named \(category)."; return
                }
                xfer = id
            } else if !name.isEmpty {
                guard let id = categoryNames.first(where: { $0.value.lowercased() == name })?.key else {
                    error = "There's no category named \(category)."; return
                }
                cat = id
            }
        }
        error = model.tried { try $0.editPayee(id: payee.id, amountCents: cents, categoryId: cat, transferAccountId: xfer) }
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
        VStack(spacing: 0) {
            Text("Merge/Rename \(payee.name)").font(.headline)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding([.horizontal, .top], 20)
            Form {
                Section {
                    LabeledContent("Rename to, or merge into") {
                        SuggestField(title: "Name", text: $name, names: others.map(\.name), complete: false).labelsHidden()
                    }
                } footer: {
                    Text(note)
                }
                if let error { Text(error).foregroundStyle(.red) }
            }
            .formStyle(.grouped)
            Divider()
            HStack {
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
                Button(into == nil ? "Rename" : "Merge") {
                    error = model.tried { try $0.mergePayee(id: payee.id, newName: into?.name ?? name) }
                    if error == nil { dismiss() }
                }
                .keyboardShortcut(.defaultAction)
                .buttonStyle(.borderedProminent)
                .disabled(!ready)
            }
            .padding(20)
        }
        .frame(width: 480)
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
    struct Node: Identifiable {
        let row: CategoryRow
        var children: [Node]?
        var id: Int64 { row.id }
    }

    /// Searching shows a flat list; otherwise the outline.
    private var nodes: [Node] {
        if !search.isEmpty { return rows.map { Node(row: $0) } }
        func kids(_ parent: Int64?) -> [Node] {
            rows.filter { $0.parentId == parent }.map { r in
                let k = kids(r.id)
                return Node(row: r, children: k.isEmpty ? nil : k)
            }
        }
        return kids(nil)
    }

    /// Hidden categories are greyed out, all but the tick box.
    private func cell(_ text: String, _ n: Node) -> some View {
        Text(text).foregroundStyle(n.row.hidden ? .secondary : .primary)
    }

    var body: some View {
        Table(nodes, children: \.children, selection: $selection) {
            TableColumn("Name") { n in cell(search.isEmpty ? n.row.name : n.row.fullName, n) }
            TableColumn("Type") { n in cell(n.row.kind.capitalized, n) }.width(80)
            TableColumn("Description") { n in cell(n.row.description, n) }
            TableColumn("Hide") { n in
                Toggle("Hide", isOn: Binding(get: { n.row.hidden }, set: { h in
                    model.run { try $0.editCategory(id: n.row.id, name: n.row.name, income: n.row.kind == "income", description: n.row.description, hidden: h) }
                }))
                .labelsHidden()
            }
            .width(40)
        }
        .contextMenu(forSelectionType: Int64.self) { ids in
            if let c = rows.first(where: { ids.contains($0.id) }) {
                Button("Edit") { editing = c }
                Button("Delete", role: .destructive) { deleting = c }
            }
        } primaryAction: { ids in
            editing = rows.first { ids.contains($0.id) }
        }
        .searchable(text: $search, prompt: "Search categories")
        .task(id: "\(model.revision) \(search) \(String(describing: filter))") { reload() }
        .sheet(isPresented: $creating) { CategorySheet(model: model, category: nil, parents: all.filter { $0.depth < 3 }, parentId: selection) }
        .sheet(item: $editing) { CategorySheet(model: model, category: $0, parents: [], parentId: nil) }
        .sheet(item: $deleting) { c in CategoryDeleteSheet(model: model, category: c, others: all.filter { $0.id != c.id }) }
        .textControlSize()  // the toolbar stays outside it, or its circles turn into ovals
        .toolbar {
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
            ToolbarItem(placement: .primaryAction) {
                Button("New Category…", systemImage: "plus") { creating = true }.help("New Category")
            }
        }
    }

    private func reload() {
        guard let file = model.file else { return }
        do {
            rows = try file.categories(search: search, filter: filter).filter { $0.kind != "transfer" }
            all = try file.categories(search: "", filter: .all).filter { $0.kind != "transfer" }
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
    @State private var error: String?

    init(model: AppModel, category: CategoryRow?, parents: [CategoryRow], parentId: Int64?) {
        self.model = model
        self.category = category
        self.parents = parents
        _parentId = State(initialValue: parents.contains { $0.id == parentId } ? parentId : nil)
    }

    var body: some View {
        VStack(spacing: 0) {
            Text(category == nil ? "New Category" : "Edit Category").font(.headline)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding([.horizontal, .top], 20)
            Form {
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
                if let error { Text(error).foregroundStyle(.red) }
            }
            .formStyle(.grouped)
            Divider()
            HStack {
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
                Button(category == nil ? "Create" : "Save", action: save)
                    .keyboardShortcut(.defaultAction)
                    .buttonStyle(.borderedProminent)
                    .disabled(name.trimmingCharacters(in: .whitespaces).isEmpty)
            }
            .padding(20)
        }
        .frame(width: 480)
        .onAppear {
            if let c = category { name = c.name; income = c.kind == "income"; description = c.description }
            else if let p = parents.first(where: { $0.id == parentId }) { income = p.kind == "income" }
        }
    }

    private func save() {
        guard let file = model.file else { return }
        do {
            if let c = category {
                try file.editCategory(id: c.id, name: name, income: income, description: description, hidden: c.hidden)
            } else {
                _ = try file.createCategory(parentId: parentId, name: name, income: income, description: description)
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
        VStack(spacing: 0) {
            Text("Delete \(category.fullName)").font(.headline)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding([.horizontal, .top], 20)
            Form {
                Picker("Replace with", selection: $replacement) {
                    Text("None (only if unused)").tag(Int64?.none)
                    ForEach(others, id: \.id) { Text($0.fullName).tag(Int64?.some($0.id)) }
                }
                if let error { Text(error).foregroundStyle(.red) }
            }
            .formStyle(.grouped)
            Divider()
            HStack {
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Delete", role: .destructive, action: delete).keyboardShortcut(.defaultAction)
            }
            .padding(20)
        }
        .frame(width: 480)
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
