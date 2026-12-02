using System.Collections.ObjectModel;
using System.Diagnostics;
using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using uniffi.ledger_core;
using Windows.System;

namespace Ledger;

/// One account (wireframe 2): toolbar, the two-line register with one editable row, and the ending balance.
/// Behaves like the Mac register (mac/Ledger/Register.swift): a blank new row at the bottom, Enter saves and opens
/// the next blank row, Esc cancels, leaving Payee fills the memorized amount and category.
public sealed partial class AccountView : UserControl
{
    readonly LedgerFile _file;
    readonly Action _sidebarChanged;
    readonly Action _undo;
    public long AccountId { get; }

    RegisterRow[] _rows = [];
    readonly Dictionary<long, string> _categoryNames = [], _transferNames = [];
    readonly Dictionary<string, long> _categoryIds = [], _transferIds = [];
    ObservableCollection<object> _items = [];
    EditItem? _edit;
    string? _nextCheck;
    static readonly Brush Negative = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"];

    internal AccountView(LedgerFile file, Account account, Action sidebarChanged, Action undo)
    {
        InitializeComponent();
        _file = file;
        _sidebarChanged = sidebarChanged;
        _undo = undo;
        AccountId = account.Id;
        NameText.Text = account.Name;
        Header.Loaded += (_, _) => { foreach (var t in Header.Children.OfType<TextBlock>()) t.FontSize = Cols.FontSize; };
        Loaded += (_, _) => Reload();
    }

    // ---- Loading ----

    /// Reads the register again. Scrolls to `showId` if given, otherwise to the blank new row at the bottom.
    public void Reload(long? showId = null)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            _rows = _file.Register(AccountId);
            _categoryNames.Clear(); _transferNames.Clear(); _categoryIds.Clear(); _transferIds.Clear();
            foreach (var c in _file.Categories("", CategoryFilter.All))
            {
                if (c.Kind == "transfer") { _transferNames[c.Id] = c.FullName; _transferIds[c.FullName.ToLowerInvariant()] = c.Id; }
                else { _categoryNames[c.Id] = c.FullName; _categoryIds[c.FullName.ToLowerInvariant()] = c.Id; }
            }
            _nextCheck = _file.NextCheckNumber(AccountId);
            BalanceText.Text = Format.Money(_file.EndingBalance(AccountId));
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, e); return; }
        Show(showId);
        Log($"register: {_rows.Length} rows shown in {sw.ElapsedMilliseconds} ms");
    }

    /// Fills the list from the loaded rows and the filter, with a blank new row at the end. The new row takes the
    /// cursor unless an entry is being shown or the user is typing in the filter.
    void Show(long? showId = null, bool focusNewRow = true)
    {
        var f = FilterBox.Text.Trim();
        var shown = f.Length == 0 ? _rows : _rows.Where(r => Matches(r.Txn, f));
        _items = new ObservableCollection<object>(shown.Select(Read));
        _edit = null;
        List.ItemsSource = _items;
        AddNewRow(focus: showId is null && focusNewRow);
        object target = showId is { } id && _items.OfType<ReadItem>().FirstOrDefault(i => i.Id == id) is { } item ? item : _items[^1];
        List.ScrollIntoView(target, showId is null ? ScrollIntoViewAlignment.Default : ScrollIntoViewAlignment.Leading);
    }

    bool Matches(Txn t, string f) =>
        new[] { t.Payee, t.Memo, t.ChkNo, CategoryText(t), Format.Money(Math.Abs(t.AmountCents)) }
            .Any(s => s.Contains(f, StringComparison.OrdinalIgnoreCase));

    ReadItem Read(RegisterRow r)
    {
        var t = r.Txn;
        return new ReadItem
        {
            Id = t.Id,
            Date = Format.Date(t.Date),
            Chk = t.ChkNo,
            Payee = t.IsVoid ? $"VOID  {t.Payee}" : t.Payee,
            Payment = t.AmountCents < 0 ? Format.Money(-t.AmountCents) : "",
            Clr = ClrLetter(t.Cleared),
            Deposit = t.AmountCents > 0 ? Format.Money(t.AmountCents) : "",
            Balance = Format.Money(r.BalanceCents),
            BalanceBrush = r.BalanceCents < 0 ? Negative : null,
            Category = CategoryText(t),
            Memo = t.Memo,
        };
    }

    static string ClrLetter(Cleared c) => c switch { Cleared.Cleared => "c", Cleared.Reconciled => "R", _ => "" };

    /// Line 2's first column: the category, "[Account]" for a transfer, or "--Split--".
    string CategoryText(Txn t)
    {
        if (t.Splits.Length > 1) return "--Split--";
        if (t.Splits.FirstOrDefault() is not { } s) return "";
        if (s.TransferAccountId is { } a) return _transferNames.GetValueOrDefault(a, "[?]");
        return s.CategoryId is { } c ? _categoryNames.GetValueOrDefault(c, "") : "";
    }

    void FilterBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => Show(focusNewRow: false);

    // ---- The edit row ----

    void AddNewRow(bool focus)
    {
        var row = MakeEditRow();
        row.DateBox.Text = _rows.Length > 0 ? Format.Date(_rows[^1].Txn.Date) : Format.Date(DateOnly.FromDateTime(DateTime.Today));
        row.ChkBox.PlaceholderText = _nextCheck ?? "Chk #";
        _edit = new EditItem(row, EditItem.NewRow);
        _items.Add(_edit);
        if (focus) FocusWhenLoaded(row);
    }

    /// Opens a saved entry for editing in place. A blank new row is dropped; a half-typed one keeps the edit.
    void BeginEdit(long id)
    {
        if (_edit is { IsNew: false } || _edit is { IsNew: true, Row.IsBlank: false }) return;
        var index = _items.IndexOf(_items.OfType<ReadItem>().FirstOrDefault(i => i.Id == id)!);
        if (index < 0 || _rows.FirstOrDefault(r => r.Txn.Id == id) is not { } r) return;
        if (_edit is not null) _items.Remove(_edit);
        var t = r.Txn;
        var row = MakeEditRow();
        row.DateBox.Text = Format.Date(t.Date);
        row.ChkBox.Text = t.ChkNo;
        row.PayeeBox.Text = t.Payee;
        row.PaymentBox.Text = t.AmountCents < 0 ? Format.Money(-t.AmountCents) : "";
        row.DepositBox.Text = t.AmountCents > 0 ? Format.Money(t.AmountCents) : "";
        row.Cleared = t.Cleared;
        row.CategoryBox.Text = CategoryText(t);
        row.MemoBox.Text = t.Memo;
        // A split entry's amount and lines change in the split editor (step 3), not here.
        row.PaymentBox.IsEnabled = row.DepositBox.IsEnabled = row.CategoryBox.IsEnabled = t.Splits.Length <= 1;
        _edit = new EditItem(row, id);
        _items[index] = _edit;
        FocusWhenLoaded(row);
    }

    /// Esc: an entry goes back to plain text; the new row is emptied.
    void CancelEdit()
    {
        if (_edit is null) return;
        if (_edit.IsNew) { Show(); return; }
        var index = _items.IndexOf(_edit);
        _items[index] = Read(_rows.First(r => r.Txn.Id == _edit.Id));
        _edit = null;
        AddNewRow(focus: false);
        List.SelectedIndex = index;
    }

    EditRow MakeEditRow()
    {
        var row = new EditRow { Save = Save, Cancel = CancelEdit, Undo = _undo };
        row.PayeeBox.TextChanged += (box, e) =>
        {
            if (e.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
            box.ItemsSource = box.Text.Trim().Length == 0 ? null : _file.Payees(box.Text.Trim()).Select(p => p.Name).Take(12).ToList();
        };
        row.PayeeBox.SuggestionChosen += (_, _) => { PayeeDone(row); row.PaymentBox.Focus(FocusState.Keyboard); };
        row.PayeeBox.LostFocus += (_, _) => PayeeDone(row);
        row.CategoryBox.TextChanged += (box, e) =>
        {
            if (e.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
            var q = box.Text.Trim();
            box.ItemsSource = q.Length == 0 ? null : _categoryNames.Values.Concat(_transferNames.Where(t => t.Key != AccountId).Select(t => t.Value))
                .Where(n => n.Contains(q, StringComparison.OrdinalIgnoreCase)).Order().Take(12).ToList();
        };
        return row;
    }

    static void FocusWhenLoaded(EditRow row)
    {
        if (row.IsLoaded) row.FocusDate();
        else row.Loaded += (_, _) => row.FocusDate();
    }

    /// Leaving Payee: complete to the first memorized payee starting with what was typed, then fill its amount
    /// and category, but only on an entry with no amount yet so an old entry is never overwritten.
    void PayeeDone(EditRow row)
    {
        var typed = row.PayeeBox.Text.Trim();
        if (typed.Length == 0) return;
        Payee? match;
        try { match = _file.Payees(typed).FirstOrDefault(p => p.Name.StartsWith(typed, StringComparison.OrdinalIgnoreCase)); }
        catch (LedgerException) { return; }
        if (match is null) return;
        row.PayeeBox.Text = match.Name;
        if (row.PaymentBox.Text.Length > 0 || row.DepositBox.Text.Length > 0 || !row.PaymentBox.IsEnabled) return;
        if (match.AmountCents is { } a)
        {
            if (a < 0) row.PaymentBox.Text = Format.Money(-a);
            else row.DepositBox.Text = Format.Money(a);
        }
        if (!match.IsSplit && match.CategoryId is { } c && row.CategoryBox.Text.Length == 0)
            row.CategoryBox.Text = _categoryNames.GetValueOrDefault(c, "");
    }

    // ---- Saving ----

    async void Save()
    {
        if (_edit is not { } edit) return;
        var row = edit.Row;
        string? problem = null;
        var input = Input(row, edit.Id, ref problem);
        if (input is null) { await Dialogs.Message(XamlRoot, "Can't save this entry", problem!); return; }
        var saved = await Attempt(allow =>
        {
            if (edit.IsNew) _file.AddTransaction(input);
            else _file.EditTransaction(edit.Id, input, allow);
        });
        if (!saved) return;
        _sidebarChanged();
        Reload(); // and a new blank row, cursor in Date
    }

    /// The core input for the edit row, or null with `problem` saying what's wrong.
    TxnInput? Input(EditRow row, long id, ref string? problem)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (Format.ParseDate(row.DateBox.Text, today) is not { } date) { problem = "Enter the date as M/D/YYYY."; return null; }
        long? Amount(string s) => s.Trim().Length == 0 ? 0 : LedgerCoreMethods.ParseMoney(s);
        if (Amount(row.PaymentBox.Text) is not { } pay || Amount(row.DepositBox.Text) is not { } dep)
        {
            problem = "Enter the amount as a number, like 12.50.";
            return null;
        }
        SplitInput[] splits;
        if (id != EditItem.NewRow && _rows.First(r => r.Txn.Id == id).Txn is { Splits.Length: > 1 } split)
            splits = split.Splits.Select(s => new SplitInput(s.CategoryId, s.TransferAccountId, s.AmountCents, s.Memo)).ToArray();
        else
        {
            var name = row.CategoryBox.Text.Trim();
            long? cat = null, transfer = null;
            if (name.StartsWith('['))
            {
                if (!_transferIds.TryGetValue(name.ToLowerInvariant(), out var a)) { problem = $"There's no account named {name}."; return null; }
                transfer = a;
            }
            else if (name.Length > 0)
            {
                if (!_categoryIds.TryGetValue(name.ToLowerInvariant(), out var c)) { problem = $"There's no category named {name}."; return null; }
                cat = c;
            }
            splits = [new SplitInput(cat, transfer, dep - pay, "")];
        }
        return new TxnInput(AccountId, Format.Iso(date), row.ChkBox.Text.Trim(), row.PayeeBox.Text.Trim(), row.MemoBox.Text, row.Cleared, splits);
    }

    /// Runs a change. If the core refuses because the entry is reconciled, asks, then retries with permission.
    async Task<bool> Attempt(Action<bool> change)
    {
        try { change(false); return true; }
        catch (LedgerException.Reconciled)
        {
            if (!await Dialogs.Confirm(XamlRoot, "This entry is reconciled.", "Changing it will change your reconciled balance.", "Change It Anyway")) return false;
            try { change(true); return true; }
            catch (LedgerException e) { await Dialogs.Error(XamlRoot, e); return false; }
        }
        catch (LedgerException e) { await Dialogs.Error(XamlRoot, e); return false; }
    }

    // ListViewItem sets its own font size, so View → Text Size is applied to each row container.
    void List_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args) =>
        args.ItemContainer.FontSize = Cols.FontSize;

    // ---- Row actions ----

    // Enter on a selected entry opens it. Preview, because ListViewItem handles Enter itself; only keys from a
    // row container count, so Enter inside the edit row still reaches the edit row.
    void List_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && e.OriginalSource is ListViewItem { Content: ReadItem r }) { e.Handled = true; BeginEdit(r.Id); }
    }

    void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is ReadItem r) BeginEdit(r.Id);
    }

    void List_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement { DataContext: ReadItem r } el || _rows.FirstOrDefault(x => x.Txn.Id == r.Id) is not { } row) return;
        var t = row.Txn;
        var menu = new MenuFlyout();
        void Add(string text, Action click) { var i = new MenuFlyoutItem { Text = text }; i.Click += (_, _) => click(); menu.Items.Add(i); }
        Add("Edit", () => BeginEdit(t.Id));
        Add(t.IsVoid ? "Unvoid" : "Void", () => Change(allow => _file.SetVoid(t.Id, !t.IsVoid, allow), t.Id));
        Add("Delete", () => Change(allow => _file.DeleteTransaction(t.Id, allow), Neighbour(t.Id)));
        menu.ShowAt(el, e.GetPosition(el));
        e.Handled = true;
    }

    /// The entry shown after `id` is deleted: the one before it, or the one after.
    long? Neighbour(long id)
    {
        var ids = _items.OfType<ReadItem>().Select(i => i.Id).ToList();
        var i = ids.IndexOf(id);
        return i > 0 ? ids[i - 1] : i + 1 < ids.Count ? ids[i + 1] : null;
    }

    async void Change(Action<bool> change, long? showId)
    {
        if (!await Attempt(change)) return;
        _sidebarChanged();
        Reload(showId);
    }

    /// The Clr column: blank → c → R → blank. Taking an R off asks first. Doesn't move the balance, so the row is updated in place.
    async void Clr_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ReadItem item) return;
        var i = Array.FindIndex(_rows, r => r.Txn.Id == item.Id);
        if (i < 0) return;
        var t = _rows[i].Txn;
        var next = t.Cleared switch { Cleared.None => Cleared.Cleared, Cleared.Cleared => Cleared.Reconciled, _ => Cleared.None };
        if (t.Cleared == Cleared.Reconciled &&
            !await Dialogs.Confirm(XamlRoot, "This entry is reconciled.", "Changing it will change your reconciled balance.", "Change It Anyway")) return;
        try { _file.SetCleared(t.Id, next); }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, ex); return; }
        _rows[i] = _rows[i] with { Txn = t with { Cleared = next } };
        var at = _items.IndexOf(item);
        if (at >= 0) _items[at] = Read(_rows[i]);
        _sidebarChanged(); // Undo becomes available
        e.Handled = true;
    }

    [Conditional("DEBUG")]
    static void Log(string line) => File.AppendAllText(Path.Combine(Path.GetTempPath(), "ledger-debug.log"), $"{DateTime.Now:HH:mm:ss.fff} {line}\n");
}
