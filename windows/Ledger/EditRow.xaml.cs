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
    /// Edit → Undo for the file, used by Ctrl+Z while nothing has been typed in the row.
    internal Action? Undo;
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

    void SplitButton_Click(object sender, RoutedEventArgs e) => Split?.Invoke();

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
        SaveButton.Click += (_, _) => Save?.Invoke();
        foreach (var box in new[] { DateBox, PaymentBox, DepositBox }) box.TextChanged += (_, _) => ClearProblem();
        PaymentBox.Tidy();
        DepositBox.Tidy();
        CategoryBox.TextChanged += (_, e) => { if (e.Reason != AutoSuggestionBoxTextChangeReason.ProgrammaticChange) ClearProblem(); };
        // Only while the cursor is in this row (N18): Ctrl+S opens Split…, Ctrl+K steps Clr.
        Keys.Add(this, VirtualKey.S, () => { if (SplitButton.IsEnabled) Split?.Invoke(); }, scope: this);
        Keys.Add(this, VirtualKey.K, StepClr, scope: this);
        ToolTipService.SetToolTip(SplitButton, "Split this entry across categories or accounts (Ctrl+S)");
        ToolTipService.SetToolTip(ClrButton, "Cleared: blank, c (cleared) or R (reconciled). Ctrl+K marks it cleared or not");
    }

    /// Uncleared → Cleared → Uncleared. Taking the R off an entry saved as reconciled asks first, as the Clr menu does.
    async void StepClr()
    {
        if (Cleared == Cleared.Reconciled && _saved is { Cleared: Cleared.Reconciled } && !await Dialogs.Reconciled(XamlRoot)) return;
        Cleared = Cleared == Cleared.None ? Cleared.Cleared : Cleared.None;
    }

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
    (string[] Texts, Cleared Cleared, SplitInput[]? Splits)? _saved;

    /// Call after filling the row from a saved entry.
    internal void Filled() => _saved = (Texts, Cleared, KeptSplits);

    /// Closing the row would lose something: a saved entry that differs, or a new row with anything typed.
    internal bool Changed => _saved is not { } s
        ? !IsBlank
        : !s.Texts.SequenceEqual(Texts) || s.Cleared != Cleared || !(s.Splits ?? []).SequenceEqual(KeptSplits ?? []);

    /// The payee of a saved entry, not retyped.
    internal bool PayeeUntouched => _saved is { } s && s.Texts[2] == PayeeBox.Text;

    /// The field with a problem, otherwise Date.
    internal void FocusRow()
    {
        if (_problemBox is { } box) { box.Focus(FocusState.Keyboard); return; }
        DateBox.Focus(FocusState.Keyboard);
        DateBox.SelectAll();
    }

    /// The same menu as a saved row's Clr. Leaving Reconciled on an entry saved as reconciled asks first.
    void ClrButton_Click(object sender, RoutedEventArgs e) => Rows.ClrMenu(Cleared, async state =>
    {
        if (state == Cleared) return;
        if (Cleared == Cleared.Reconciled && _saved is { Cleared: Cleared.Reconciled } && !await Dialogs.Reconciled(XamlRoot)) return;
        Cleared = state;
    }).ShowAt(ClrButton);

    // Enter saves, Esc cancels; in the date field + / − move a day and T is today.
    void Row_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && PayeeHighlighted && PayeeBox.IsSuggestionListOpen) return; // the payee list takes it
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            FinishCategory?.Invoke();
            Save?.Invoke();
        }
        else if (e.Key == VirtualKey.Escape && !PayeeBox.IsSuggestionListOpen && !CategoryBox.IsSuggestionListOpen)
        {
            e.Handled = true;
            Cancel?.Invoke();
        }
        else if (e.Key == VirtualKey.Z && IsBlank && Undo is not null &&
                 Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
        {
            e.Handled = true;
            Undo();
        }
        else if (ReferenceEquals(e.OriginalSource, DateBox) && DateKey(e.Key) is { } shift)
        {
            e.Handled = true;
            var today = Format.Today;
            var date = shift == 0 ? today : (Format.ParseDate(DateBox.Text, today) ?? today).AddDays(shift);
            DateBox.Text = Format.Date(date);
            DateBox.SelectionStart = DateBox.Text.Length;
        }
    }

    /// +1 / −1 day, or 0 for today.
    static int? DateKey(VirtualKey k) => k switch
    {
        VirtualKey.Add or (VirtualKey)187 => 1,         // numpad + or the =/+ key
        VirtualKey.Subtract or (VirtualKey)189 => -1,   // numpad − or the −/_ key
        VirtualKey.T => 0,
        _ => null,
    };

    // The keys above never end up as text in the date.
    void DateBox_BeforeTextChanging(TextBox sender, TextBoxBeforeTextChangingEventArgs args) =>
        args.Cancel = args.NewText.IndexOfAny(['+', '-', '=', '_', 't', 'T']) >= 0;
}
