import SwiftUI

/// Every form sheet: title, grouped form with the error under it, Cancel and the main button.
/// `leading` is for a button at the far left (Delete, Update Balance).
struct FormSheet<Content: View, Leading: View>: View {
    let title: String
    var width: CGFloat = 480
    var error: String?
    let main: String
    var role: ButtonRole?
    var disabled = false
    let action: () -> Void
    @ViewBuilder let content: Content
    @ViewBuilder let leading: Leading

    var body: some View {
        VStack(spacing: 0) {
            Form {
                content
                ErrorLine(error)
            }
            .formStyle(.grouped)
            // The title sits in the form's top inset, as in Lumenor's sheets, so the form's background runs
            // behind it; stacked above the form, the form's edge cut in right under the title.
            .safeAreaInset(edge: .top, spacing: 0) {
                // Lumenor's SheetStepHeader: the row is only as tall as the capitals, so they sit 20 pt from the
                // sheet's top and the form's own top inset below them.
                Text(title).font(.title3.weight(.semibold)).lineLimit(1)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.horizontal, 20)
                    .frame(height: 12)
                    .padding(.top, 20)
            }
            Divider()
            SheetFooter(main: main, role: role, disabled: disabled, action: action) { leading }
        }
        .frame(width: width)
    }
}

extension FormSheet where Leading == EmptyView {
    init(title: String, error: String? = nil, main: String, role: ButtonRole? = nil, disabled: Bool = false,
         action: @escaping () -> Void, @ViewBuilder content: () -> Content) {
        self.init(title: title, error: error, main: main, role: role, disabled: disabled, action: action, content: content) { EmptyView() }
    }
}

struct SheetFooter<Leading: View>: View {
    let main: String
    var role: ButtonRole?
    var disabled = false
    let action: () -> Void
    @ViewBuilder let leading: Leading
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        HStack {
            leading
            Spacer()
            Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
            Button(main, role: role, action: action)
                .keyboardShortcut(.defaultAction)
                .buttonStyle(.borderedProminent)
                .disabled(disabled)
        }
        .padding(20)
    }
}

struct ErrorLine: View {
    let text: String?
    init(_ text: String?) { self.text = text }
    var body: some View { if let text { Text(text).foregroundStyle(.red) } }
}

/// A table's amount, right-aligned; nothing when there is none.
struct MoneyCell: View {
    let cents: Int64?
    init(_ cents: Int64?) { self.cents = cents }
    var body: some View { Text(cents.map(Format.money) ?? "").frame(maxWidth: .infinity, alignment: .trailing) }
}
