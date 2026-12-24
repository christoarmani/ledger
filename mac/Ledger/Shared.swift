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
            .sheetHeader { SheetTitle(title: title) }
            Divider()
            SheetFooter(main: main, role: role, disabled: disabled, action: action) { leading }
        }
        .frame(width: width)
    }
}

/// The form's own top inset under a sheet's title (Lumenor's Spacing.underHeader). Content that isn't a grouped
/// Form puts this gap under `SheetTitle` itself.
let underHeader: CGFloat = 20

/// Every sheet's title row (Lumenor's SheetStepHeader): a Back button where the page has one, the title, and something
/// at the far end ("Step 1 of 2", a total, buttons). The row is only as tall as the capitals, so they sit 20 pt from the
/// sheet's top and the content's top inset below them; taller controls centre on it without making it taller.
struct SheetTitle<Trailing: View>: View {
    let title: String
    var back: (() -> Void)?
    @ViewBuilder let trailing: Trailing

    var body: some View {
        HStack(spacing: 8) {
            if let back {
                Button(action: back) { Image(systemName: "chevron.left") }
                    .buttonBorderShape(.circle)
                    .help("Back")
                    .accessibilityLabel("Back")
            }
            Text(title).font(.title3.weight(.semibold)).lineLimit(1)
                .frame(maxWidth: .infinity, alignment: .leading)
            trailing
        }
        .padding(.horizontal, 20)
        .frame(height: 12)
        .padding(.top, 20)
    }
}

extension SheetTitle where Trailing == EmptyView {
    init(title: String, back: (() -> Void)? = nil) { self.init(title: title, back: back) { EmptyView() } }
}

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

/// Every sheet's footer: something on the left (Delete, a count, totals), then Cancel and the one main button.
struct SheetFooter<Leading: View>: View {
    let main: String
    var role: ButtonRole?
    var disabled = false
    /// Cancel's own action, when it does more than close (Reconcile, Import); nil just closes.
    var cancel: (() -> Void)?
    /// Esc presses Cancel. Off where Cancel throws work away without asking (Reconcile).
    var escCancels = true
    /// A button between Cancel and the main one (Reconcile's Finish Later).
    var other: (title: String, action: () -> Void)?
    /// The least room between the left side and the buttons.
    var gap: CGFloat?
    let action: () -> Void
    @ViewBuilder let leading: Leading
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        HStack {
            leading
            Spacer(minLength: gap)
            HStack {
                Button("Cancel", role: .cancel) { if let cancel { cancel() } else { dismiss() } }
                    .keyboardShortcut(escCancels ? .cancelAction : nil)
                if let other { Button(other.title, action: other.action) }
                Button(main, role: role, action: action)
                    .keyboardShortcut(.defaultAction)
                    .buttonStyle(.borderedProminent)
                    .disabled(disabled)
            }
            .fixedSize()  // never cut to "Finish…" by a long left side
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

/// Relabel's magnifier, for the register, Payees and Categories: tinted while a filter is set, so a hidden filter still shows.
/// ⌘F opens it.
struct FilterButton: View {
    @Binding var isShowing: Bool
    let text: String
    let help: String

    var body: some View {
        Button { isShowing = true } label: {
            // The same glyph either way, tinted while set (the filled circle read as a blue blob in the toolbar).
            Label("Filter", systemImage: "magnifyingglass")
                .foregroundStyle(text.isEmpty ? AnyShapeStyle(.primary) : AnyShapeStyle(.tint))
        }
        .keyboardShortcut("f")
        .help(help)
        .accessibilityValue(text.isEmpty ? "Off" : "On, \(text)")
    }
}

/// A fixed-width filter field for the Manage window's toolbar (Chris, 2026-12-04: the system search field was too wide
/// and always sat last). ⌘F puts the cursor in it, by way of the window: SwiftUI's focus doesn't move into a toolbar.
struct FilterField: View {
    @Binding var text: String
    let prompt: String
    @FocusState private var isFocused: Bool

    var body: some View {
        FilterTextField(text: $text, prompt: prompt, isFocused: $isFocused)
            .background { Button("Filter", action: focus).keyboardShortcut("f").hidden() }
    }

    private func focus() {
        func field(_ v: NSView) -> NSTextField? { (v as? NSTextField).flatMap { $0.isEditable ? $0 : nil } ?? v.subviews.lazy.compactMap(field).first }
        guard let window = NSApp.keyWindow,
              let box = window.toolbar?.items.lazy.compactMap({ $0.view.flatMap(field) }).first, box.window === window else { return }
        window.makeFirstResponder(box)
    }
}

/// The filter box itself, for the Manage window's toolbar and the register's Filter popover.
private struct FilterTextField: View {
    @Binding var text: String
    let prompt: String
    var isFocused: FocusState<Bool>.Binding

    var body: some View {
        TextField("Filter", text: $text, prompt: Text(prompt))
            .textFieldStyle(.roundedBorder)
            .labelsHidden()
            .frame(width: 220)
            .focused(isFocused)
    }
}

/// Where the Filter popover hangs from, as in Relabel: a point at the top right of the page, not the magnifier, which can
/// fold into the toolbar's » menu in a narrow window (a popover with nothing on screen to point at quits AppKit).
/// Goes in `.overlay(alignment: .topTrailing)`; `trailing` puts it under the magnifier (measured per page).
struct FilterAnchor: View {
    @Binding var isShowing: Bool
    @Binding var text: String
    let prompt: String
    let trailing: CGFloat
    @FocusState private var isFocused: Bool

    var body: some View {
        Color.clear
            .frame(width: 1, height: 1)
            .popover(isPresented: $isShowing, arrowEdge: .bottom) {
                FilterTextField(text: $text, prompt: prompt, isFocused: $isFocused)
                    .onAppear { isFocused = true }
                    .onSubmit { isShowing = false }
                    .padding(12)
            }
            // After the popover, so the arrow points at this point and not the middle of the padding.
            .padding(.trailing, trailing)
            .accessibilityHidden(true)
    }
}

extension View {
    /// The app's error alert (AppModel.alert), on the window it was raised in; `window` is that window's AppModel.windowKind.
    func modelAlert(_ model: AppModel, window: String) -> some View {
        alert(model.alert ?? "", isPresented: Binding(get: { model.alert != nil && model.alertWindow == window },
                                                      set: { if !$0 { model.alert = nil; model.alertDetail = nil } })) {
        } message: {
            if let d = model.alertDetail { Text(d) }
        }
    }
}

/// The header row of a collapsible group at the bottom of a table (Categories' Hidden, Scheduled's Paused): symbol, bold title, grey count.
/// Only the words are bold: the symbol stays the size of its rows' symbols. The leading 4 pt makes the gap from the disclosure
/// arrow match the Label's own gap to the words (measured, 2026-12-04).
struct GroupHeaderRow: View {
    let title: String
    let count: Int
    let symbol: String
    /// What one and several rows are called, for VoiceOver: "category", "categories".
    let one: String
    let many: String

    var body: some View {
        Label { Text("\(title) \(Text("\(count)").foregroundStyle(.secondary))").font(.headline) } icon: { Image(systemName: symbol) }
            .padding(.leading, 4)
            .accessibilityElement(children: .ignore)
            .accessibilityLabel("\(title), \(count) \(count == 1 ? one : many)")
    }
}

/// Table text greyed for a row that is set aside (a hidden category, a paused schedule).
struct GreyedText: View {
    let text: String
    let greyed: Bool
    init(_ text: String, _ greyed: Bool) { self.text = text; self.greyed = greyed }
    var body: some View { Text(text).foregroundStyle(greyed ? .secondary : .primary) }
}

extension View {
    /// Every bar along the bottom of a page or the sidebar (Net Worth, the backup warning, Scheduled's totals, Search's
    /// count): one padding (N16). Pages put it on the system's bar material; the sidebar leaves its own showing through.
    @ViewBuilder func bottomBar(material: Bool = true) -> some View {
        let padded = padding(.horizontal, 16).padding(.vertical, 10)
        if material { padded.background(.bar) } else { padded }
    }
}

extension View {
    /// The one delete question (N14): "Delete “Rent”?" (or "Delete this entry?" with no name), Delete, and what happens.
    func deleteDialog<T>(_ name: String, isPresented: Binding<Bool>, presenting: T?, message: String, delete: @escaping (T) -> Void) -> some View {
        confirmationDialog(name.isEmpty ? "Delete this entry?" : "Delete “\(name)”?", isPresented: isPresented, presenting: presenting) { d in
            Button("Delete", role: .destructive) { delete(d) }
        } message: { _ in
            Text(message)
        }
    }
}

extension Binding where Value == Bool {
    /// True while `item` holds something; set to false, it clears it. For a dialog or sheet shown while a value is set.
    init<T: Sendable>(isSet item: Binding<T?>) {
        self.init(get: { item.wrappedValue != nil }, set: { if !$0 { item.wrappedValue = nil } })
    }
}

/// Widths other than the register's, named beside `Col`.
extension Col {
    /// Reconcile's columns: narrower than the register's, so Payee has room at the window's minimum width (Chris, 2026-12-05).
    /// Measured at Medium: 12/31/2026 and 999,999.99 are 73 pt, Chk # 44 as before, so its header shows whole (TXFR, EFT, DEP fit).
    static var reconcileDate: CGFloat { 74 * TextSize.scale }
    static var reconcileChk: CGFloat { 44 * TextSize.scale }
    static var reconcileAmount: CGFloat { 74 * TextSize.scale }
    /// Import Statement's Status: as wide as "Needs category", its longest word (measured at Medium: 96 pt).
    static var statementStatus: CGFloat { 122 * TextSize.scale }
    /// Scheduled's This Month Status: "Received" or "Paid".
    static let enteredStatus: CGFloat = 64
}

/// Settings > Display > Show calendar buttons.
let calendarButtonsKey = "calendarButtons"

/// The calendar button beside a date box, as on Windows (Dad, 2026-12-15): it picks a date into the box, and typing
/// and the date keys still work. Settings > Display > Show calendar buttons hides it.
struct CalendarButton: View {
    @Binding var text: String
    @AppStorage(calendarButtonsKey) private var shown = false
    @State private var open = false
    /// The button's width and its gap to the box: what the register's Date column grows by while it shows.
    nonisolated static let width: CGFloat = 20, gap: CGFloat = 4

    var body: some View {
        if shown {
            Button("Choose a Date", systemImage: "calendar") { open = true }
                .labelStyle(.iconOnly)
                .buttonStyle(.borderless)
                .frame(width: Self.width)
                .help("Choose a date")
                .popover(isPresented: $open, arrowEdge: .bottom) {
                    // Opens on the box's date, or today when it has none; a click fills the box and closes it.
                    DatePicker("Date", selection: Binding(get: { Format.day(text) ?? Date() }, set: { text = Format.date($0); open = false }),
                               displayedComponents: .date)
                        .datePickerStyle(.graphical)
                        .labelsHidden()
                        .padding(12)  // every popover's padding (N16)
                }
        }
    }
}

/// A Form's date box with the calendar button beside it; with the button hidden, the plain field it always was.
struct FormDateField: View {
    let title: String
    @Binding var text: String
    var dateKeys = false
    @AppStorage(calendarButtonsKey) private var shown = false

    var body: some View {
        if shown {
            LabeledContent(title) {
                HStack(spacing: CalendarButton.gap) {
                    field.labelsHidden().multilineTextAlignment(.trailing)
                    CalendarButton(text: $text)
                }
            }
        } else {
            field
        }
    }

    private var field: some View {
        TextField(title, text: $text)
            .onKeyPress(characters: CharacterSet(charactersIn: dateKeys ? "+-=tT" : "")) { k in text = shiftedDate(text, k.characters); return .handled }
    }
}
