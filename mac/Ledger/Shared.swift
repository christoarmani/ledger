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
            // The title sits over the form, as in Lumenor's sheets, so the form's background runs behind it;
            // stacked above the form, the form's edge cut in right under the title.
            .sheetHeader {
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

/// The form's own top inset under a sheet's title (Lumenor's Spacing.underHeader).
private let underHeader: CGFloat = 20

extension View {
    /// Lumenor's `sheetHeader`: the header over the top of the form. On macOS 26 a sheet that scrolls gets it in a
    /// `safeAreaBar`, so rows go under the soft scroll edge instead of showing through the title; one that fits keeps
    /// a plain inset (in the bar, hovering lit a line along the first card's top).
    @ViewBuilder
    func sheetHeader<Header: View>(@ViewBuilder _ header: () -> Header) -> some View {
        if #available(macOS 26.0, *) {
            modifier(SheetHeaderBar(header: header()))
        } else {
            safeAreaInset(edge: .top, spacing: 0, content: header)
        }
    }
}

@available(macOS 26.0, *)
private struct SheetHeaderBar<Header: View>: ViewModifier {
    let header: Header
    @State private var fits = true

    func body(content: Content) -> some View {
        content.contentMargins(.top, underHeader, for: .scrollIndicators)
            .scrollEdgeEffectStyle(.soft, for: .top)
            .onScrollGeometryChange(for: Bool.self) { g in
                g.contentSize.height + g.contentInsets.top + g.contentInsets.bottom <= g.containerSize.height + 1
            } action: { _, now in fits = now }
            .safeAreaInset(edge: .top, spacing: 0) {
                if fits { header }
            }
            .safeAreaBar(edge: .top, spacing: fits ? 0 : -underHeader) {
                if !fits { header.padding(.bottom, underHeader) }
            }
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

extension View {
    /// An amount field: leaving it shows what was typed as money, "0" as 0.00 and "1234.5" as 1,234.50, as the import
    /// check does (Chris, 2026-12-04). Text that isn't an amount is left for the sheet's own error.
    func moneyField(_ text: Binding<String>) -> some View { modifier(MoneyField(text: text)) }
}

private struct MoneyField: ViewModifier {
    @Binding var text: String
    @FocusState private var focused: Bool
    func body(content: Content) -> some View {
        content.focused($focused).onChange(of: focused) { _, now in if !now { text = Format.tidyMoney(text) } }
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
