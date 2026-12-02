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
    @State private var merging: Payee?
    @State private var confirmDelete = false
    @State private var autoDelete = 0

    private var selected: Payee? { payees.first { $0.id == selection } }

    var body: some View {
        VStack(spacing: 0) {
            Table(payees, selection: $selection) {
                TableColumn("Name", value: \.name)
                TableColumn("Last Amount") { p in
                    Text(p.amountCents.map(Format.money) ?? "").frame(maxWidth: .infinity, alignment: .trailing)
                }
                .width(110)
                TableColumn("Category") { p in Text(p.isSplit ? "--Split--" : p.categoryId.flatMap { categoryNames[$0] } ?? p.transferAccountId.flatMap { transferNames[$0] } ?? "") }
                TableColumn("Last Used") { p in Text(p.lastUsedOn.map(Format.date) ?? "") }.width(90)
            }
            .monospacedDigit()
            .contextMenu(forSelectionType: Int64.self) { _ in } primaryAction: { ids in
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
        .toolbar {
            ToolbarItemGroup {
                Button("Edit…", systemImage: "pencil") { editing = selected }.disabled(selected == nil).help("Edit")
                Button("Merge/Rename…", systemImage: "arrow.triangle.merge") { merging = selected }.disabled(selected == nil).help("Merge/Rename")
                Button("Delete", systemImage: "trash") { confirmDelete = true }.disabled(selected == nil).help("Delete")
            }
        }
        .task(id: "\(model.revision) \(search)") { reload() }
        .sheet(item: $editing) { PayeeEditSheet(model: model, payee: $0, categoryNames: categoryNames, transferNames: transferNames) }
        .sheet(item: $merging) { PayeeMergeSheet(model: model, payee: $0) }
        .confirmationDialog("Delete “\(selected?.name ?? "")”?", isPresented: $confirmDelete) {
            Button("Delete", role: .destructive) {
                if let id = selection { model.run { try $0.deletePayee(id: id) } }
            }
        } message: {
            Text("It's removed from the autofill list. Register entries keep this payee.")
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

    private func reload() {
        guard let file = model.file else { return }
        do {
            payees = try file.payees(search: search)
            let maps = try RegisterState.categoryMaps(file)
            categoryNames = maps.0
            transferNames = maps.1
            autoDelete = Int(try file.setting(key: "payees.auto_delete_months") ?? "") ?? 0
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
                    TextField("Category", text: $category, prompt: Text("None"))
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
        model.run { try $0.editPayee(id: payee.id, amountCents: cents, categoryId: cat, transferAccountId: xfer) }
        dismiss()
    }
}

/// Renames a payee on every entry; naming it after another payee merges the two.
struct PayeeMergeSheet: View {
    let model: AppModel
    let payee: Payee
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""

    var body: some View {
        VStack(spacing: 0) {
            Text("Merge/Rename \(payee.name)").font(.headline)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding([.horizontal, .top], 20)
            Form {
                TextField("New name", text: $name)
            }
            .formStyle(.grouped)
            Divider()
            HStack {
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Rename") {
                    model.run { try $0.mergePayee(id: payee.id, newName: name) }
                    dismiss()
                }
                .keyboardShortcut(.defaultAction)
                .buttonStyle(.borderedProminent)
                .disabled(name.trimmingCharacters(in: .whitespaces).isEmpty)
            }
            .padding(20)
        }
        .frame(width: 380)
        .onAppear { name = payee.name }
    }
}

/// Wireframe 11: categories nested up to 3 levels (shown as an outline). Transfers aren't listed.
struct CategoriesView: View {
    let model: AppModel
    @State private var rows: [CategoryRow] = []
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
    private var selected: CategoryRow? { rows.first { $0.id == selection } }

    var body: some View {
        Table(nodes, children: \.children, selection: $selection) {
            TableColumn("Name") { n in Text(search.isEmpty ? n.row.name : n.row.fullName) }
            TableColumn("Type") { n in Text(n.row.kind.capitalized) }.width(80)
            TableColumn("Description") { n in Text(n.row.description) }
            TableColumn("Hide") { n in
                Toggle("Hide", isOn: Binding(get: { n.row.hidden }, set: { h in
                    model.run { try $0.editCategory(id: n.row.id, name: n.row.name, income: n.row.kind == "income", description: n.row.description, hidden: h) }
                }))
                .labelsHidden()
            }
            .width(40)
        }
        .contextMenu(forSelectionType: Int64.self) { _ in } primaryAction: { ids in
            editing = rows.first { ids.contains($0.id) }
        }
        .searchable(text: $search, prompt: "Search categories")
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
            ToolbarItemGroup {
                Button("Delete", systemImage: "trash") { deleting = selected }.disabled(selected == nil).help("Delete")
                Button("New Category…", systemImage: "plus") { creating = true }.help("New Category")
            }
        }
        .task(id: "\(model.revision) \(search) \(String(describing: filter))") { reload() }
        .sheet(isPresented: $creating) { CategorySheet(model: model, category: nil, parents: rows.filter { $0.depth < 3 }, parentId: selection) }
        .sheet(item: $editing) { CategorySheet(model: model, category: $0, parents: [], parentId: nil) }
        .sheet(item: $deleting) { c in CategoryDeleteSheet(model: model, category: c, others: rows.filter { $0.id != c.id }) }
    }

    private func reload() {
        guard let file = model.file else { return }
        do {
            rows = try file.categories(search: search, filter: filter).filter { $0.kind != "transfer" }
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
