using System.Collections.ObjectModel;
using System.Diagnostics;
using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using uniffi.ledger_core;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Ledger;

/// One account (wireframe 2): toolbar, the two-line register with one editable row, and the ending balance.
/// Behaves like the Mac register (mac/Ledger/Register.swift): a blank new row at the bottom, Enter saves and opens
/// the next blank row, Esc cancels (asking first if something changed), leaving Payee fills the memorized amount and category.
public sealed partial class AccountView : UserControl
{
    readonly LedgerFile _file;
    internal LedgerFile OpenFile => _file;
    readonly Action _sidebarChanged;
    readonly Action _undo;
    public long AccountId { get; }
    /// Chk # shows for checking and cash; changing the type in Edit Account builds the register again.
    internal AccountKind Kind { get; }
    /// An entry to show and select when the register first loads, instead of the blank new row.
    internal long? JumpTo { get; set; }
    /// With JumpTo: the entry opens to edit (Reconcile's Edit…).
    internal bool JumpToEdit { get; set; }
    readonly Action<long, string> _reconcile;
    /// (card, statement path or null to choose one): its Import Statement window.
    readonly Action<long, string?> _importStatement;
    /// The register page; the reconcile page takes its place while ticking.
    readonly UIElement _register;

    RegisterLine[] _rows = [];
    Names? _names;
    ObservableCollection<object> _items = [];
    EditItem? _edit;
    string? _nextCheck;
    /// The search text the register on screen was filtered by.
    string _filter = "";
    /// The date of the last new entry saved in any register, so a batch of older (or future) entries keeps its date. An entry
    /// dated today leaves null, so new rows follow the calendar past midnight.
    /// Kept in memory only: after a restart new entries start at today. Transfer Money reads and sets it too.
    internal static string? LastNewDate;

    /// `goTo` (account, entry) jumps to an entry in its register; `reconcile` (account, name) opens its Reconcile window;
    /// `importStatement` (card, path) its Import Statement window.
    internal AccountView(LedgerFile file, Account account, Action sidebarChanged, Action undo, Action<long, long> goTo, Action<long, string> reconcile, Action<long, string?> importStatement)
    {
        _reconcile = reconcile;
        _importStatement = importStatement;
        Kind = account.Kind;
        Cols.ShowChk = Kind is AccountKind.Checking or AccountKind.Cash;
        InitializeComponent();
        (PaymentHead.Text, DepositHead.Text) = (Amounts.Out, Amounts.In);
        Rows.Setup(List);
        List.ContainerContentChanging += HostEditRow;
        _file = file;
        _sidebarChanged = sidebarChanged;
        _undo = undo;
        AccountId = account.Id;
        NameText.Text = account.Name;
        BalanceBar.Visibility = App.Current!.Prefs.ShowEndingBalance ? Visibility.Visible : Visibility.Collapsed;
        Found.GoTo = async (accountId, id) => { if (await MayClose()) goTo(accountId, id); };
        _register = (UIElement)Content;
        // Esc with the cursor outside the edit row, as after a click on another entry. In a text box Esc is that box's own.
        _register.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape || e.OriginalSource is TextBox || Found.Visibility == Visibility.Visible || _edit is null or { IsNew: true, Row.IsBlank: true }) return;
            e.Handled = true;
            CancelEdit();
        };
        // The account page's keys (N18).
        Keys.Add(_register, VirtualKey.N, NewEntry);
        Keys.Add(_register, VirtualKey.F, () => FilterBox.Focus(FocusState.Keyboard));
        Keys.Add(_register, VirtualKey.T, () => { if (TransferButton.IsEnabled) Transfer_Click(TransferButton, new RoutedEventArgs()); });
        Keys.Add(_register, VirtualKey.R, () => Reconcile_Click(this, new RoutedEventArgs()));
        Keys.Add(_register, VirtualKey.V, () => { if (Target() is { } t) ToggleVoid(t); }, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        Rows.Headings(Header);
        if (Kind == AccountKind.Credit) AcceptStatements();
        else ImportButton.Visibility = Visibility.Collapsed;
        Loaded += (_, _) =>
        {
            var id = JumpTo;
            var edit = JumpToEdit;
            var keyboard = _wantsKeyboard;
            (JumpTo, JumpToEdit, _wantsKeyboard) = (null, false, false);
            Reload(id, focus: !keyboard);
            if (id is not null) List.SelectedItem = _items.OfType<ReadItem>().FirstOrDefault(i => i.Id == id);
            if (id is { } open && edit) BeginEdit(open);
            // Once the rows are made, or there is none to take the keyboard.
            if (keyboard) DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => TakeKeyboard());
        };
    }

    /// A card's statement (CSV) dropped anywhere on its register opens its Import Statement window (S-2).
    void AcceptStatements()
    {
        RegisterPage.AllowDrop = true;
        RegisterPage.DragOver += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            try
            {
                if (ImportButton.IsEnabled && await DroppedCsv(e.DataView) is not null)
                {
                    e.AcceptedOperation = DataPackageOperation.Copy;
                    e.DragUIOverride.Caption = "Import Statement";
                }
            }
            finally { deferral.Complete(); }
        };
        RegisterPage.Drop += async (_, e) =>
        {
            if (ImportButton.IsEnabled && await DroppedCsv(e.DataView) is { } path) _importStatement(AccountId, path);
        };
    }

    static async Task<string?> DroppedCsv(DataPackageView data)
    {
        if (!data.Contains(StandardDataFormats.StorageItems)) return null;
        var items = await data.GetStorageItemsAsync();
        return items.Count == 1 && items[0] is Windows.Storage.StorageFile f && f.FileType.Equals(".csv", StringComparison.OrdinalIgnoreCase) ? f.Path : null;
    }

    void Import_Click(object sender, RoutedEventArgs e) => _importStatement(AccountId, null);

    /// Runs something that changes the register's height, and keeps the new row in view if it was.
    internal void KeepEnd(Action resize)
    {
        var atEnd = _edit is { IsNew: true } && List.ItemsPanelRoot is ItemsStackPanel p && p.LastVisibleIndex == _items.Count - 1;
        resize();
        if (!atEnd) return;
        List.UpdateLayout();
        List.ScrollIntoView(_edit);
    }

    /// The edit row is one control, and it can only be in one place. Scrolling far with a saved entry selected can give its item a
    /// new container while the old one still has it, and a binding then crashes the app. So it is taken out of the old one first.
    static void HostEditRow(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (e.Item is not EditItem item || e.ItemContainer.ContentTemplateRoot is not Panel { Children: [ContentPresenter host] }) return;
        if (e.InRecycleQueue)
        {
            if (item.Host == host) item.Host = null;
            host.Content = null;
            return;
        }
        if (item.Host is { } old && old != host) old.Content = null;
        item.Host = host;
        host.Content = item.Row;
    }

    // ---- Loading ----

    /// Reads the file again after a change made outside the register, such as Undo, and keeps the place: the search, the
    /// scroll position and the selected entry stay.
    /// `focus` false (a change made in the Manage window): nothing here takes the cursor, or this window would come in front
    /// of Manage (Chris, 2026-12-04).
    internal void Refresh(string name, bool focus = true)
    {
        NameText.Text = name;
        // At the bottom it stays at the bottom, on the new row, as after a save.
        if (Scroller(List) is not { } view || view.VerticalOffset >= view.ScrollableHeight - 1) { Reload(focus: focus); return; }
        Reload(keep: (view.VerticalOffset, (List.SelectedItem as ReadItem)?.Id), focus: focus);
    }

    /// Show deposits in green changed: the rows made so far take their colours again. The others get theirs when they are shown.
    internal void Recolour()
    {
        if (List.ItemsPanelRoot is not { } panel) return;
        foreach (var row in panel.Children.OfType<ListViewItem>())
        {
            if (row is not { Content: ReadItem item, ContentTemplateRoot: Panel { Children: [Panel cells] } }) continue;
            foreach (var cell in cells.Children.OfType<TextBlock>())
                if (cell.Tag is "Clr") cell.Style = item.ClrStyle;
                else if (cell.Tag is "Deposit") cell.Style = item.DepositStyle;
        }
    }

    /// After any change to the file: the open entry's Clr follows it at once, before the register is read again, which waits
    /// while something is typed.
    internal void FollowClr()
    {
        if (_edit is not { IsNew: false } edit) return;
        Cleared now;
        try { now = _file.Transaction(edit.Id).Cleared; }
        catch (LedgerException) { return; } // deleted meanwhile
        edit.Row.FollowClr(now);
        // Esc puts this line back.
        if (Array.FindIndex(_rows, r => r.Id == edit.Id) is var i and >= 0) _rows[i] = _rows[i] with { Cleared = now };
    }

    /// Reads the register again. Scrolls to `showId` if given, otherwise to the blank new row at the bottom; `keep` instead
    /// goes back to a scroll position, with an entry selected.
    public void Reload(long? showId = null, (double Offset, long? Selected)? keep = null, bool focus = true)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            _rows = _file.RegisterLines(AccountId);
            _names = new Names(_file);
            // Transfers go from this account, so it must be open, with another open one to send to.
            var open = _file.Accounts().Where(a => !a.Closed).ToArray();
            TransferButton.IsEnabled = open.Length >= 2 && open.Any(a => a.Id == AccountId);
            ImportButton.IsEnabled = open.Any(a => a.Id == AccountId);
            _nextCheck = _file.NextCheckNumber(AccountId);
            var balance = _rows.Length == 0 ? 0 : _rows[^1].BalanceCents;
            BalanceText.Text = Format.Money(balance);
            BalanceText.Style = balance < 0 ? TextStyles.Negative : null;
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, "Couldn't show this account", e); return; }
        Show(showId, focusNewRow: focus, keep: keep);
        ShowFound();
        Log($"register: {_rows.Length} rows shown in {sw.ElapsedMilliseconds} ms");
    }

    /// Fills the list from the loaded rows and the filter, with a blank new row at the end. The new row takes the
    /// cursor unless an entry is being shown or the user is typing in the filter; with `keep`, the kept entry takes it.
    /// `focusNewRow` false: nothing takes it.
    void Show(long? showId = null, bool focusNewRow = true, (double Offset, long? Selected)? keep = null)
    {
        var f = _filter = FilterBox.Text.Trim();
        var shown = f.Length == 0 ? _rows : _rows.Where(r => Matches(r, f));
        _items = new ObservableCollection<object>(shown.Select(Read));
        List.ItemsSource = _items;
        // A search that matches nothing says so, as the Manage pages do (and the Mac).
        if (f.Length > 0 && _items.Count == 0) NoMatch.NoResults(f);
        else NoMatch.Hide();
        _edit?.Drop();
        _edit = null;
        AddNewRow(focus: showId is null && focusNewRow && keep is null);
        if (keep is { } k)
        {
            var selected = _items.OfType<ReadItem>().FirstOrDefault(i => i.Id == k.Selected);
            List.SelectedItem = selected;
            List.UpdateLayout();
            Scroller(List)?.ChangeView(null, k.Offset, null, disableAnimation: true);
            // On the list, so Ctrl+Z undoes the next change and not typing in the search box.
            if (focusNewRow && selected is not null && List.ContainerFromItem(selected) is ListViewItem row) row.Focus(FocusState.Programmatic);
            return;
        }
        object target = showId is { } id && _items.OfType<ReadItem>().FirstOrDefault(i => i.Id == id) is { } item ? item : _items[^1];
        List.ScrollIntoView(target, showId is null ? ScrollIntoViewAlignment.Default : ScrollIntoViewAlignment.Leading);
    }

    static bool Matches(RegisterLine t, string f) =>
        new[] { t.Payee, t.Memo, t.ChkNo, t.Category, Format.Money(Math.Abs(t.AmountCents)) }
            .Any(s => s.Contains(f, StringComparison.OrdinalIgnoreCase));

    ReadItem Read(RegisterLine t) => new(t, Amounts);
    AmountNames Amounts => AmountNames.Of(Kind);

    /// Typing searches once it pauses; clearing the box or putting text back shows the register at once.
    void FilterBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput && sender.Text.Trim().Length > 0) (_searchSoon ??= Typeahead.AfterPause(DispatcherQueue, Search))();
        else Search();
    }

    Action? _searchSoon;

    void Scope_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (IsLoaded) Search();
    }

    /// This Account filters the register; All Accounts shows the results in its place and leaves the register as it was.
    /// Filtering closes the edit row, so it asks first if something was typed there; Cancel puts the old search text back.
    async void Search()
    {
        if (ShowFound()) return;
        if (_edit is { Row.Changed: true } open)
        {
            if (FilterBox.Text.Trim() == _filter) return; // nothing to filter again
            if (!await MayClose())
            {
                FilterBox.Text = _filter;
                if (_edit == open) open.Row.FocusRow();
                return;
            }
            Show(focusNewRow: false);
            // Back to typing, after what's there.
            FilterBox.Focus(FocusState.Programmatic);
            Typeahead.InnerBox(FilterBox)?.Select(FilterBox.Text.Length, 0);
            return;
        }
        Show(focusNewRow: false);
    }

    /// Shows the results or the register, whichever the search box and the scope ask for. True for the results.
    bool ShowFound()
    {
        var query = FilterBox.Text.Trim();
        var all = query.Length > 0 && Scope.SelectedItem == AllTab;
        Scope.Visibility = query.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // As on the Mac: it filters this register, or searches every account.
        var name = Scope.SelectedItem == AllTab ? "Search all accounts" : "Filter register";
        FilterBox.PlaceholderText = name;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(FilterBox, name);
        // The text box inside, which takes the cursor, copied the name when it was made.
        if (Typeahead.InnerBox(FilterBox) is { } inner) Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(inner, name);
        Found.Visibility = all ? Visibility.Visible : Visibility.Collapsed;
        RegisterPage.Visibility = all ? Visibility.Collapsed : Visibility.Visible;
        if (!all) return false;
        var sw = Stopwatch.StartNew();
        Found.Search(_file, query);
        Log($"search: {sw.ElapsedMilliseconds} ms");
        return true;
    }

    // ---- The edit row ----

    void AddNewRow(bool focus)
    {
        var row = MakeEditRow();
        row.DateBox.Text = Format.Date(LastNewDate ?? Format.Iso(Format.Today));
        row.Opened();
        row.ChkBox.PlaceholderText = _nextCheck ?? "Chk #";
        _edit = new EditItem(row, EditItem.NewRow);
        _items.Add(_edit);
        if (focus) FocusWhenLoaded(row);
    }

    /// Asks what to do with a changed edit row before it closes. True when it was saved, may be thrown away, or has no
    /// changes; false to keep editing. A save reloads the register at `showId`; `focus` false: its new row doesn't take the cursor.
    internal async Task<bool> MayClose(long? showId = null, bool focus = true)
    {
        if (_edit is not { } edit || !IsChanged) return true;
        var ask = new Dialog(XamlRoot, edit.IsNew ? "Save this new entry?" : "Save changes to this entry?", "Save") { SecondaryButtonText = "Don't Save" };
        return await ask.ShowAsync() switch
        {
            ContentDialogResult.Primary => await Save(showId, focus),
            ContentDialogResult.Secondary => true,
            _ => false,
        };
    }

    /// Something is typed that hasn't been saved. The split editor counts: its lines aren't in the row yet. While it is open
    /// nothing else can ask, so MayClose then says no.
    internal bool IsChanged => _splitting || _edit is { Row.Changed: true };
    bool _splitting;

    /// For an action in the register that loads it again. The cursor goes back to the entry if the answer is no.
    async Task<bool> MayReload(long? showId = null)
    {
        if (await MayClose(showId)) return true;
        if (!Dialog.IsOpen) FocusEdit();
        return false;
    }

    internal void FocusEdit() => _edit?.Row.FocusRow();

    /// Set when the keyboard is asked for before the page has loaded.
    bool _wantsKeyboard;

    /// Puts the keyboard in the register (Enter in the accounts list, Esc from an open row): on `entry`, else the selected
    /// entry, else the newest. An open row gets it instead, at its date (W6-27; the Mac's `RegisterState.takeKeyboard`).
    internal void TakeKeyboard(long? entry = null)
    {
        if (!IsLoaded) { _wantsKeyboard = true; return; }
        if (Found.Visibility == Visibility.Visible) return;
        var entries = _items.OfType<ReadItem>();
        // A blank new row is always there, so it isn't an open one. With no entries it is all there is.
        if (_edit is { } open && !(open.IsNew && open.Row.IsBlank) || (entries.FirstOrDefault(i => i.Id == entry) ?? List.SelectedItem as ReadItem ?? entries.LastOrDefault()) is not { } target)
        {
            FocusEdit();
            return;
        }
        List.SelectedItem = target;
        List.ScrollIntoView(target);
        List.UpdateLayout();
        if (List.ContainerFromItem(target) is ListViewItem row) row.Focus(FocusState.Keyboard);
        else List.Focus(FocusState.Keyboard);
    }

    /// Opens a saved entry for editing in place. The row being edited closes first; a blank new row is dropped.
    async void BeginEdit(long id)
    {
        if (_edit is { } open && !await MayClose(id))
        {
            if (_edit == open) open.Row.FocusRow();
            return;
        }
        var index = _items.IndexOf(_items.OfType<ReadItem>().FirstOrDefault(i => i.Id == id)!);
        if (index < 0 || _rows.FirstOrDefault(r => r.Id == id) is not { } line) return;
        // Rows carry no split lines; the full entry is fetched for the one row being edited.
        Txn t;
        try { t = _file.Transaction(id); }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, "Couldn't open this entry", e); return; }
        if (_edit is { IsNew: false }) _items[_items.IndexOf(_edit)] = Read(_rows.First(r => r.Id == _edit.Id));
        else if (_edit is not null) { _items.Remove(_edit); index = _items.IndexOf(_items.OfType<ReadItem>().First(i => i.Id == id)); }
        _edit?.Drop();
        var row = MakeEditRow();
        row.DateBox.Text = Format.Date(t.Date);
        row.ChkBox.Text = t.ChkNo;
        row.PayeeBox.Text = t.Payee;
        // A zero entry shows 0.00, since saving needs an amount.
        (row.PaymentBox.Text, row.DepositBox.Text) = Format.Columns(t.AmountCents, zeroIsPayment: true);
        row.Cleared = t.Cleared;
        row.CategoryBox.Text = line.Category;
        row.MemoBox.Text = t.Memo;
        if (t.Splits.Length > 1) row.KeptSplits = t.Splits.Select(s => new SplitInput(s.CategoryId, s.TransferAccountId, s.AmountCents, s.Memo)).ToArray();
        else row.LineMemo = t.Splits.FirstOrDefault()?.Memo ?? "";
        row.Filled();
        _edit = new EditItem(row, id);
        _items[index] = _edit;
        List.ScrollIntoView(_edit); // after a save the list was loaded again
        FocusWhenLoaded(row);
    }

    /// Esc: an entry goes back to plain text; the new row is emptied. Asks first if that would lose something. The keyboard
    /// goes to the entry in the register; from a new one, to it if it was saved, else to the newest (W6-27).
    async void CancelEdit()
    {
        if (_edit is not { } open) return;
        long? entry = open.IsNew ? null : open.Id;
        var before = _rows;
        if (!await MayClose(entry, focus: false)) return;
        if (_edit != open) entry ??= _rows.ExceptBy(before.Select(r => r.Id), r => r.Id).FirstOrDefault()?.Id; // another row now: it was saved
        else if (open.IsNew) Show(focusNewRow: false);
        else
        {
            _items[_items.IndexOf(open)] = Read(_rows.First(r => r.Id == open.Id));
            open.Drop();
            _edit = null;
            AddNewRow(focus: false);
        }
        TakeKeyboard(entry);
    }

    /// Only when a deleted entry is what Undo would bring back.
    void UndoDelete()
    {
        try { if (_file.UndoLabel() != Entries.DeletedEntry) return; }
        catch (LedgerException) { return; }
        _undo();
    }

    EditRow MakeEditRow()
    {
        var row = new EditRow { Save = async () => await Save(), Cancel = CancelEdit, UndoDelete = UndoDelete };
        row.NameAmounts(Amounts);
        row.Split = () => OpenSplit(row);
        row.PayeeBox.TextChanged += (_, e) => { if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput) row.PayeeHighlighted = false; };
        Typeahead.Add(row.PayeeBox, q => q.Trim().Length == 0 ? null : Typeahead.Suggest(_file.Payees(q).Select(p => p.Name), q), leaving: name => row.PayeePick = name);
        // Raised for every arrow key press in the list, so it isn't a pick yet. Enter or a click is, through QuerySubmitted.
        row.PayeeBox.SuggestionChosen += (_, _) => row.PayeeHighlighted = true;
        row.PayeeBox.QuerySubmitted += (box, e) =>
        {
            if (e.ChosenSuggestion is not string name) return;
            row.PayeeHighlighted = false;
            box.Text = name;
            var filled = PayeeDone(row);
            (filled ?? row.PaymentBox).Focus(FocusState.Keyboard);
            filled?.SelectAll();
        };
        row.PayeeBox.LostFocus += (_, _) =>
        {
            var filled = PayeeDone(row);
            row.PayeePick = null;
            // Tab out of Payee: the cursor goes to the amount it filled (Payment or Deposit), all of it selected, so typing
            // replaces it, as in the date box (W3-3, Chris 2026-12-05). A click anywhere else keeps the cursor there.
            if (filled is not null) DispatcherQueue.TryEnqueue(() =>
            {
                if (FocusManager.GetFocusedElement(XamlRoot) is TextBox now && (now == row.PaymentBox || now == row.DepositBox))
                {
                    filled.Focus(FocusState.Keyboard);
                    filled.SelectAll();
                }
            });
        };
        row.FinishCategory = Typeahead.Add(row.CategoryBox, q => _names?.Suggest(q, AccountId), parts: true);
        CategoryArrow.Add(row.CategoryBox, () => _names?.All(AccountId) ?? []);
        return row;
    }

    /// Only once: the list loads the row again whenever it re-creates it (scrolled away and back, or the list rebuilt), and
    /// that mustn't pull the cursor back into Date.
    static void FocusWhenLoaded(EditRow row)
    {
        if (row.IsLoaded) { row.FocusRow(); return; }
        void Once(object sender, RoutedEventArgs e)
        {
            row.Loaded -= Once;
            row.FocusRow();
        }
        row.Loaded += Once;
    }

    /// Leaving Payee with the whole name of a memorized payee, typed or filled in by the box: its name, and what the core's
    /// rule fills (N5): the amount and category only on an entry with no amount yet, so an old entry is never overwritten,
    /// and never over a category already typed. A saved payee that wasn't retyped stays as it is.
    /// Returns the amount box it filled, if it filled one.
    TextBox? PayeeDone(EditRow row)
    {
        if (row.PayeePick is null && row.PayeeUntouched) return null;
        var typed = row.PayeePick ?? row.PayeeBox.Text.Trim();
        if (typed.Length == 0) return null;
        Payee? match;
        try { match = _file.PayeeDefaults(typed); }
        catch (LedgerException) { return null; }
        if (match is null) return null;
        row.PayeeBox.Text = match.Name;
        var hasAmount = row.PaymentBox.Text.Length > 0 || row.DepositBox.Text.Length > 0 || !row.PaymentBox.IsEnabled; // disabled: a split
        var fill = LedgerCoreMethods.PayeeFill(match, AccountId, hasAmount, row.CategoryBox.Text.Trim().Length > 0);
        if (fill.CategoryId is not null || fill.TransferAccountId is not null) row.CategoryBox.Text = _names?.Of(fill.CategoryId, fill.TransferAccountId) ?? "";
        if (fill.AmountCents is not { } a) return null;
        (row.PaymentBox.Text, row.DepositBox.Text) = Format.Columns(a);
        return row.DepositBox.Text.Length > 0 ? row.DepositBox : row.PaymentBox;
    }

    // ---- Saving ----

    /// True when the entry was saved. The register is then loaded again, at `showId` or the blank new row.
    async Task<bool> Save(long? showId = null, bool focus = true)
    {
        if (_edit is not { } edit) return false;
        var row = edit.Row;
        // Enter on an untouched new row saves nothing. A date or Clr alone isn't an entry; a split has "--Split--" as its category.
        if (edit.IsNew && row.IsBlank) return false;
        row.ClearProblem();
        void Problem(string text, Control? box)
        {
            row.ShowProblem(text, box);
            List.UpdateLayout();
            List.ScrollIntoView(edit);
        }
        (string Text, Control? Box) wrong = ("", null);
        if (Input(row, (text, box) => wrong = (text, box)) is not { } input)
        {
            if (wrong.Box == row.CategoryBox && Entries.UnknownCategory(row.CategoryBox.Text, row.KeptSplits, _names!) is { } name &&
                await CreateCategory(row, name)) return await Save(showId, focus);
            Problem(wrong.Text, wrong.Box);
            return false;
        }
        var saved = await Attempt("Couldn't save this entry", allow =>
        {
            if (edit.IsNew) _file.AddTransaction(input);
            else _file.EditTransaction(edit.Id, input, allow);
        }, refused => Problem(refused, null));
        if (!saved) return false;
        // Only a back-dated or future date sticks: after an entry dated today new rows follow the calendar, so past
        // midnight they start on the new day (Chris, 2026-12-04).
        if (edit.IsNew) LastNewDate = input.Date == Format.Iso(Format.Today) ? null : input.Date;
        _sidebarChanged();
        Reload(showId, focus: focus); // and a new blank row, cursor in Date
        return true;
    }

    /// Asks whether to create the category typed on an entry that no category has. True when it was created.
    async Task<bool> CreateCategory(EditRow row, string name)
    {
        var ask = new Dialog(XamlRoot, $"There's no category named “{name}”. Create it?", "Create Category");
        if (await ask.ShowAsync() != ContentDialogResult.Primary) return false;
        // Money in makes it an income category; Manage can change that.
        var income = row.PaymentBox.Text.Trim().Length == 0 && row.DepositBox.Text.Trim().Length > 0;
        if (!await Attempt($"Couldn't create “{name}”", _ => _file.CreateCategory(null, name, income, ""))) return false;
        _names = new Names(_file);
        _sidebarChanged();
        return true;
    }

    /// The core input for the edit row, or null after showing what's wrong and in which field.
    TxnInput? Input(EditRow row, Action<string, Control?> show)
    {
        var typed = new Entries.Typed(row.DateBox.Text, row.ChkBox.Text, row.PayeeBox.Text, row.PaymentBox.Text, row.DepositBox.Text,
            row.CategoryBox.Text, row.MemoBox.Text, row.Cleared, row.LineMemoToSave);
        if (Entries.Input(AccountId, typed, row.KeptSplits, _names!, Amounts, Format.Today, out var problem) is { } input) return input;
        var (text, where) = problem!.Value;
        show(text, where switch
        {
            Entries.Field.Date => row.DateBox,
            Entries.Field.Payment => row.PaymentBox,
            Entries.Field.Deposit => row.DepositBox,
            _ => row.CategoryBox,
        });
        return null;
    }

    /// Runs a change. If the core refuses because the entry is reconciled, asks, then retries with permission. `refused` shows
    /// what the core found wrong with the entry; without it, and for anything else that fails, there's a dialog.
    async Task<bool> Attempt(string failed, Action<bool> change, Action<string>? refused = null)
    {
        for (var allow = false; ; allow = true)
        {
            try { change(allow); return true; }
            catch (LedgerException.Reconciled) when (!allow)
            {
                if (!await Dialogs.Reconciled(XamlRoot)) return false;
            }
            catch (LedgerException.Invalid e) when (refused is not null) { refused(Format.Message(e)); return false; }
            catch (LedgerException e) { await Dialogs.Error(XamlRoot, failed, e); return false; }
        }
    }

    // ---- Split… and Transfer Money ----

    /// One line back from the split editor makes a normal entry again; several make a split entry.
    async void OpenSplit(EditRow row)
    {
        if (_names is null) return;
        var editor = new SplitEditor(XamlRoot, _names, AccountId, row);
        _splitting = true;
        try { if (await editor.ShowAsync() != ContentDialogResult.Primary) return; }
        finally { _splitting = false; }
        if (editor.Lines is not { } lines) return;
        var total = lines.Sum(l => l.AmountCents);
        (row.PaymentBox.Text, row.DepositBox.Text) = Format.Columns(total, zeroIsPayment: true);
        if (lines.Length == 1)
        {
            row.KeptSplits = null;
            row.LineMemo = lines[0].Memo;
            row.CategoryBox.Text = _names.Of(lines[0].CategoryId, lines[0].TransferAccountId);
        }
        else row.KeptSplits = lines;
        row.MemoBox.Focus(FocusState.Keyboard);
    }

    // ---- Reconcile ----

    /// An unfinished reconcile (Finish Later) opens its window again; otherwise the statement details come first. Reconcile is
    /// a window of its own, so the register stays here to look things up (Chris, 2026-12-06).
    async void Reconcile_Click(object sender, RoutedEventArgs e)
    {
        if (!await MayReload()) return;
        try
        {
            if (_file.ReconcileSession(AccountId) is null)
            {
                if (_names is null) return;
                var prior = _rows.Where(r => r.Cleared == Cleared.Reconciled).Sum(r => r.AmountCents);
                var start = new ReconcileStartDialog(XamlRoot, _file, _names, AccountId, NameText.Text, prior);
                if (await start.ShowAsync() != ContentDialogResult.Primary) return;
                _sidebarChanged();
                // Update Balance's entry, or the interest, service charge or opening adjustment the start added. Once a reconcile
                // started, the new row doesn't take the cursor: it is focused when it loads, after the Reconcile window opened,
                // and that put this window back over it (0.5.4, Chris 2026-12-15).
                Reload(focus: !start.Started);
                if (!start.Started) return;
            }
        }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, "Couldn't start the reconcile", ex); return; }
        _reconcile(AccountId, NameText.Text);
    }

    async void Transfer_Click(object sender, RoutedEventArgs e)
    {
        if (!await MayReload()) return;
        TransferMoneyDialog dialog;
        try
        {
            dialog = new TransferMoneyDialog(XamlRoot, _file, AccountId);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || dialog.Made is null) return;
        }
        catch (Exception ex) { Log($"transfer: {ex}"); await Dialogs.Error(XamlRoot, "Couldn't transfer the money", ex); return; }
        _sidebarChanged();
        Reload();
    }

    // ---- Row actions ----

    // Enter on a selected entry opens it. Preview, because ListViewItem handles Enter itself; only keys from a
    // row container count, so Enter inside the edit row still reaches the edit row.
    void List_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && e.OriginalSource is ListViewItem { Content: ReadItem r }) { e.Handled = true; BeginEdit(r.Id); }
        // The arrow keys can stop on the row being edited, the blank new one too: Enter goes in at its date.
        else if (e.Key == VirtualKey.Enter && e.OriginalSource is ListViewItem { Content: EditItem open }) { e.Handled = true; open.Row.FocusRow(); }
        // On a selected row only: in a field, Delete deletes text (N18).
        else if (e.Key == VirtualKey.Delete && e.OriginalSource is ListViewItem { Content: ReadItem d } && Line(d.Id) is { } line) { e.Handled = true; DeleteEntry(line); }
        // On a selected row the list pages by itself and takes the selection along.
        else if (e.OriginalSource is not ListViewItem && Page(e.Key)) e.Handled = true;
    }

    /// Page Up, Page Down, Ctrl+Home and Ctrl+End from the edit row: scrolls and leaves the cursor and the typing alone.
    bool Page(VirtualKey key)
    {
        static bool Down(VirtualKey k) => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (key is not (VirtualKey.PageUp or VirtualKey.PageDown or VirtualKey.Home or VirtualKey.End) || Down(VirtualKey.Shift)) return false;
        // An open list of payees or categories has these keys.
        if (_edit is { } edit && (edit.Row.PayeeBox.IsSuggestionListOpen || edit.Row.CategoryBox.IsSuggestionListOpen)) return false;
        if (key is (VirtualKey.Home or VirtualKey.End) && !Down(VirtualKey.Control)) return false;
        if (Scroller(List) is not { } view) return false;
        if (key == VirtualKey.End) ToEnd(view);
        else view.ChangeView(null, key switch
        {
            VirtualKey.Home => 0,
            VirtualKey.PageUp => view.VerticalOffset - view.ViewportHeight,
            _ => view.VerticalOffset + view.ViewportHeight,
        }, null, disableAnimation: true);
        return true;
    }

    /// The list only estimates its height until the last rows are made, so one jump can stop short.
    async void ToEnd(ScrollViewer view)
    {
        for (var i = 0; i < 10; i++)
        {
            view.ChangeView(null, view.ScrollableHeight, null, disableAnimation: true);
            await Task.Delay(20);
            if (List.ItemsPanelRoot is ItemsStackPanel p && p.LastVisibleIndex == _items.Count - 1 && view.VerticalOffset >= view.ScrollableHeight - 1) return;
        }
    }

    /// A list's own scroll viewer (Reconcile's lists use it too).
    internal static ScrollViewer? Scroller(DependencyObject o)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if ((c as ScrollViewer ?? Scroller(c)) is { } view) return view;
        }
        return null;
    }

    void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is ReadItem r) BeginEdit(r.Id);
    }

    /// Right-click, or the menu key or Shift+F10 on the selected row (review step 40). Selects the row, as the other lists do.
    void List_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var r = RowMenus.RowOf<ReadItem>(e.OriginalSource);
        if (r is null || _rows.FirstOrDefault(x => x.Id == r.Id) is not { } t) return;
        e.Handled = true;
        List.SelectedItem = r;
        var menu = new MenuFlyout();
        void Add(string text, Action click, string keys = "") { var i = new MenuFlyoutItem { Text = text, KeyboardAcceleratorTextOverride = keys }; i.Click += (_, _) => click(); menu.Items.Add(i); }
        Add("Edit", () => BeginEdit(t.Id), "Enter");
        Add(t.IsVoid ? "Unvoid" : "Void", () => ToggleVoid(t), "Ctrl+Shift+V");
        Add("Delete", () => DeleteEntry(t), "Delete");
        menu.ShowFor(List, e);
    }

    /// The entry shown after `id` is deleted: the one before it, or the one after.
    RegisterLine? Line(long id) => _rows.FirstOrDefault(r => r.Id == id);

    /// What Ctrl+Shift+V acts on: the selected row, or the saved entry that is open.
    RegisterLine? Target() => List.SelectedItem is ReadItem r ? Line(r.Id) : _edit is { IsNew: false } e ? Line(e.Id) : null;

    async void ToggleVoid(RegisterLine t) =>
        await Change(t.IsVoid ? "Couldn't unvoid this entry" : "Couldn't void this entry", allow => _file.SetVoid(t.Id, !t.IsVoid, allow), t.Id);

    /// The row menu's Delete and the Delete key: no question, the bar offers Undo (a reconciled entry asks first).
    async void DeleteEntry(RegisterLine t)
    {
        if (await Change("Couldn't delete this entry", allow => _file.DeleteTransaction(t.Id, allow), Neighbour(t.Id)))
            Notice.Deleted(t.Payee.Length > 0 ? $"“{t.Payee}”" : $"the {Format.Date(t.Date)} entry");
    }

    /// Ctrl+N: the blank new row at the bottom, asking first about an entry being changed.
    async void NewEntry()
    {
        if (_edit is { IsNew: true } open) { List.ScrollIntoView(open); open.Row.FocusRow(); return; }
        if (await MayReload()) Show();
    }

    long? Neighbour(long id)
    {
        var ids = _items.OfType<ReadItem>().Select(i => i.Id).ToList();
        var i = ids.IndexOf(id);
        return i > 0 ? ids[i - 1] : i + 1 < ids.Count ? ids[i + 1] : null;
    }

    async Task<bool> Change(string failed, Action<bool> change, long? showId)
    {
        if (!await MayReload(showId) || !await Attempt(failed, change)) return false;
        _sidebarChanged();
        Reload(showId);
        return true;
    }

    /// The Clr column opens Uncleared / Cleared / Reconciled with a check on the current one, like Quicken's Clr menu without
    /// its Reconcile item (Chris, decision B). Picking Reconciled asks nothing; taking an R off asks first. Doesn't move the
    /// balance, so the row is updated in place.
    void Clr_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ReadItem item } cell) return;
        var i = Array.FindIndex(_rows, r => r.Id == item.Id);
        if (i < 0) return;
        Rows.ClrMenu(_rows[i].Cleared, state => SetClr(item.Id, state)).ShowAt(cell);
        e.Handled = true;
    }

    async void SetClr(long id, Cleared next)
    {
        var i = Array.FindIndex(_rows, r => r.Id == id);
        if (i < 0 || _rows[i].Cleared == next) return;
        var t = _rows[i];
        if (t.Cleared == Cleared.Reconciled && !await Dialogs.Reconciled(XamlRoot)) return;
        try { _file.SetCleared(t.Id, next); }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, "Couldn't change Clr", ex); return; }
        i = Array.FindIndex(_rows, r => r.Id == id); // the register may have been loaded again while asking
        if (i < 0) return;
        _rows[i] = _rows[i] with { Cleared = next };
        var at = _items.IndexOf(_items.OfType<ReadItem>().FirstOrDefault(r => r.Id == id)!);
        if (at >= 0) _items[at] = Read(_rows[i]);
        _sidebarChanged(); // Undo becomes available
    }

    [Conditional("DEBUG")]
    static void Log(string line) => File.AppendAllText(Path.Combine(Path.GetTempPath(), "ledger-debug.log"), $"{DateTime.Now:HH:mm:ss.fff} {line}\n");
}
