using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using uniffi.ledger_core;
using Windows.System;

namespace Ledger;

/// The register's edit row: fields only. AccountView fills it, reads it back and saves it.
public sealed partial class EditRow : UserControl
{
    internal Action? Save;
    internal Action? Cancel;
    /// Brings back an entry just deleted, for Ctrl+Z in a new row nobody has typed in; does nothing after any other change.
    internal Action? UndoDelete;
    /// Split… opens the split editor.
    internal Action? Split;
    /// The arrow keys are on a payee suggestion, so Enter picks it instead of saving the row.
    internal bool PayeeHighlighted;
    /// The payee as Tab leaves it, until the box shows it.
    internal string? PayeePick;
    /// Completes the category, as leaving its box does.
    internal Action? FinishCategory;
    Cleared _cleared = Cleared.None;
    SplitInput[]? _kept;

    /// Set for a split entry, whose amount and lines only the split editor changes; the row then shows
    /// "--Split--" and its amount and category fields are locked.
    internal SplitInput[]? KeptSplits
    {
        get => _kept;
        set
        {
            _kept = value;
            PaymentBox.IsEnabled = DepositBox.IsEnabled = CategoryBox.IsEnabled = value is null;
            if (value is not null) CategoryBox.Text = "--Split--";
        }
    }

    /// The memo of an unsplit entry's one line. Shown in the split editor alone; kept as it was.
    internal string LineMemo = "";
    /// The same as it is to be saved.
    internal string LineMemoToSave => Entries.LineMemo(MemoBox.Text, LineMemo, _saved?.Texts[6] ?? "", _saved?.LineMemo ?? "");

    void SplitButton_Click(object sender, RoutedEventArgs e) => Split?.Invoke();

    /// What the account calls its two amounts: a card's are Charge and Payment.
    internal void NameAmounts(AmountNames names)
    {
        foreach (var (box, name) in new[] { (PaymentBox, names.Out), (DepositBox, names.In) })
        {
            box.PlaceholderText = name;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, name);
        }
    }

    public EditRow()
    {
        InitializeComponent();
        if (!Cols.ShowChk)
        {
            // Date's column gave up a gap for the missing Chk #, so its box reaches into that gap to stay as wide.
            ChkBox.Visibility = Visibility.Collapsed;
            DateBox.Margin = new Thickness(-11, 0, 11 - 8, 0);
        }
        if (DateButton.On)
        {
            // The button sits at the left of Date's cell, where the box began, so the box keeps its right edge beside Chk #;
            // the box gives up the button's width and the gap. Only here: dialogs keep the button on the right (Chris, 2026-12-16).
            var left = DateBox.Margin.Left;
            DateBox.Margin = new Thickness(left + DateButton.Width + DateButton.Gap, 0, DateBox.Margin.Right, 0);
            var button = DateButton.For(DateBox);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.VerticalAlignment = VerticalAlignment.Stretch;
            button.Margin = new Thickness(left, 0, 0, 0);
            ((Grid)Content).Children.Add(button);
        }
        SaveButton.Click += (_, _) => { Settle(); Save?.Invoke(); };
        foreach (var box in new[] { DateBox, PaymentBox, DepositBox }) box.TextChanged += (_, _) => ClearProblem();
        foreach (var box in new[] { DateBox, ChkBox, PaymentBox, DepositBox, MemoBox }) box.TextChanged += (_, _) => NoteTyping();
        foreach (var box in new[] { PayeeBox, CategoryBox }) box.TextChanged += (_, _) => NoteTyping();
        PaymentBox.Tidy();
        DepositBox.Tidy();
        // An entry has one amount: typing in Payment empties Deposit and the other way round (W3-9, Chris 2026-12-05).
        // Only typing counts, so loading an entry or a payee's fill changes nothing; a split's boxes are disabled.
        PaymentBox.TextChanged += (_, _) => OneAmount(PaymentBox, DepositBox);
        DepositBox.TextChanged += (_, _) => OneAmount(DepositBox, PaymentBox);
        CategoryBox.TextChanged += (_, e) => { if (e.Reason != AutoSuggestionBoxTextChangeReason.ProgrammaticChange) ClearProblem(); };
        // Only while the cursor is in this row (N18): Ctrl+S opens Split…, Ctrl+K steps Clr.
        Keys.Add(this, VirtualKey.S, () => { if (SplitButton.IsEnabled) Split?.Invoke(); }, scope: this);
        Keys.Add(this, VirtualKey.K, StepClr, scope: this);
        // An arrow key, Home or End that a field has no use for stops here (End with the cursor already at the end, Down in
        // Memo). Left to go on, the list takes it and moves the keyboard to another entry, and the typing that follows goes
        // nowhere (PC check, real keyboard). Ctrl+Home, Ctrl+End, Page Up and Page Down are taken before this: AccountView.Page.
        KeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right or VirtualKey.Home or VirtualKey.End) e.Handled = true;
        };
        ToolTipService.SetToolTip(SplitButton, "Split this entry across categories or accounts (Ctrl+S)");
        ToolTipService.SetToolTip(ClrButton, "Cleared: blank, c (cleared) or R (reconciled). Ctrl+K marks it cleared or not");
    }

    static void OneAmount(TextBox typed, TextBox other)
    {
        if (typed.FocusState != FocusState.Unfocused && typed.IsEnabled && typed.Text.Length > 0 && other.Text.Length > 0) other.Text = "";
    }

    /// Uncleared → Cleared → Uncleared. Taking the R off an entry saved as reconciled is asked about once, when it is saved (W6-17).
    void StepClr() => Cleared = Cleared == Cleared.None ? Cleared.Cleared : Cleared.None;

    Control? _problemBox;

    /// Shows why the row can't be saved until it is typed in again. `box` is the field it's about, if there is one.
    internal void ShowProblem(string text, Control? box)
    {
        _problemBox = box;
        var column = box is null ? 0 : box == CategoryBox ? 2 : Grid.GetColumn(box);
        Grid.SetColumn(Problem, column);
        Grid.SetColumnSpan(Problem, 7 - column);
        Problem.Text = text;
        Problem.Visibility = Visibility.Visible;
        FrameworkElementAutomationPeer.CreatePeerForElement(Problem).RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        if (box is not null) FocusRow();
    }

    internal void ClearProblem()
    {
        _problemBox = null;
        Problem.Visibility = Visibility.Collapsed;
    }

    internal Cleared Cleared
    {
        get => _cleared;
        set
        {
            _cleared = value;
            var (text, style) = Rows.ClrMark(value);
            ClrButton.Content = new TextBlock { Text = text, Style = style };
        }
    }

    /// Nothing typed yet (a blank new row may be dropped for another row).
    internal bool IsBlank =>
        new[] { ChkBox.Text, PayeeBox.Text, PaymentBox.Text, DepositBox.Text, CategoryBox.Text, MemoBox.Text }.All(string.IsNullOrWhiteSpace);

    string[] Texts => [DateBox.Text, ChkBox.Text, PayeeBox.Text, PaymentBox.Text, DepositBox.Text, CategoryBox.Text, MemoBox.Text];
    /// The saved entry as it was filled in; null on the new row.
    (string[] Texts, Cleared Cleared, SplitInput[]? Splits, string LineMemo)? _saved;

    /// Call after filling the row from a saved entry.
    internal void Filled()
    {
        _saved = (Texts, Cleared, KeptSplits, LineMemo);
        Opened();
    }

    /// The fields as the row was opened. Call once a new row has its date.
    string[]? _opened;
    internal void Opened() => _opened = Texts;

    /// Something was typed in the row, even if it was undone or cleared since.
    bool _typedIn;
    void NoteTyping() => _typedIn |= _opened is { } o && !o.SequenceEqual(Texts);

    /// Nobody has typed in the row, not even a date.
    bool Untouched => !_typedIn && Cleared == (_saved?.Cleared ?? Cleared.None) && _opened is { } o && o.SequenceEqual(Texts);

    /// The saved entry's Clr was changed elsewhere (a tick, or Reconcile's Done) while the row is open. The row follows it, or
    /// saving would undo it, unless Clr itself was changed here (the Mac's `RegisterState.load`).
    internal void FollowClr(Cleared now)
    {
        if (_saved is not { } s || s.Cleared != Cleared) return;
        _saved = s with { Cleared = now };
        Cleared = now;
    }

    /// Closing the row would lose something: a saved entry that differs, or a new row with anything typed.
    internal bool Changed => _saved is not { } s
        ? !IsBlank
        : !s.Texts.SequenceEqual(Texts) || s.Cleared != Cleared || s.LineMemo != LineMemo || !(s.Splits ?? []).SequenceEqual(KeptSplits ?? []);

    /// The payee of a saved entry, not retyped.
    internal bool PayeeUntouched => _saved is { } s && s.Texts[2] == PayeeBox.Text;

    /// The field with a problem, otherwise Date.
    internal void FocusRow()
    {
        if (_problemBox is { } box) { box.Focus(FocusState.Keyboard); return; }
        DateBox.Focus(FocusState.Keyboard);
        DateBox.SelectAll();
    }

    /// The same menu as a saved row's Clr. Leaving Reconciled is asked about when the row is saved.
    void ClrButton_Click(object sender, RoutedEventArgs e) => Rows.ClrMenu(Cleared, state => Cleared = state).ShowAt(ClrButton);

    /// Payee and Category hold what their boxes show before a Save reads them. A suggestion box's own Text follows the text
    /// box inside it a moment later, so a Save in the same instant read the old text and the entry lost its category with no
    /// warning (PC check, combined test).
    void Settle()
    {
        foreach (var box in new[] { PayeeBox, CategoryBox })
            if (Typeahead.InnerBox(box)?.Text is { } shown && shown != box.Text) box.Text = shown;
    }

    // Enter saves, Esc cancels; in the date field + / − move a day and T is today.
    void Row_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && PayeeHighlighted && PayeeBox.IsSuggestionListOpen) return; // the payee list takes it
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            Settle();
            FinishCategory?.Invoke();
            Save?.Invoke();
        }
        else if (e.Key == VirtualKey.Escape && !PayeeBox.IsSuggestionListOpen && !CategoryBox.IsSuggestionListOpen)
        {
            e.Handled = true;
            Cancel?.Invoke();
        }
        else if (e.Key == VirtualKey.Z && e.OriginalSource is TextBox box &&
                 Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
        {
            // Ctrl+Z in a field undoes its typing and stops there. Only in a new row nobody has typed in it brings back an entry
            // just deleted (W6-34; the Mac's `AppModel.undoesTyping`). Edit > Undo undoes any change.
            e.Handled = Untouched || !box.CanUndo;
            if (Untouched && _saved is null) UndoDelete?.Invoke();
        }
        else if (ReferenceEquals(e.OriginalSource, DateBox) && DateKeys.Apply(DateBox, e.Key)) e.Handled = true;
    }

    void DateBox_BeforeTextChanging(TextBox sender, TextBoxBeforeTextChangingEventArgs args) => DateKeys.Refuse(args);
}

/// + / − move a date box a day, T makes it today: the register's Date and Transfer Money's (Chris, 2026-12-05).
static class DateKeys
{
    /// +1 / −1 day, or 0 for today.
    static int? Shift(VirtualKey k) => k switch
    {
        VirtualKey.Add or (VirtualKey)187 => 1,         // numpad + or the =/+ key
        VirtualKey.Subtract or (VirtualKey)189 => -1,   // numpad − or the −/_ key
        VirtualKey.T => 0,
        _ => null,
    };

    static bool Down(VirtualKey k) => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// Moves the date for one of the keys; false for any other key, and with Ctrl or Alt held: Ctrl+T is Transfer Money.
    internal static bool Apply(TextBox box, VirtualKey key)
    {
        if (Shift(key) is not { } shift || Down(VirtualKey.Control) || Down(VirtualKey.Menu)) return false;
        var today = Format.Today;
        var date = shift == 0 ? today : (Format.ParseDate(box.Text, today) ?? today).AddDays(shift);
        box.Text = Format.Date(date);
        box.SelectionStart = box.Text.Length;
        return true;
    }

    // The keys above never end up as text in the date.
    internal static void Refuse(TextBoxBeforeTextChangingEventArgs args) =>
        args.Cancel = args.NewText.IndexOfAny(['+', '-', '=', '_', 't', 'T']) >= 0;

    /// For a date box outside the register's edit row.
    internal static void Attach(TextBox box)
    {
        box.PreviewKeyDown += (_, e) => { if (Apply(box, e.Key)) e.Handled = true; };
        box.BeforeTextChanging += (_, args) => Refuse(args);
    }
}
