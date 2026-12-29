using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using uniffi.ledger_core;

namespace Ledger;

/// One entry in a ticking column.
public sealed class TickItem
{
    public long Id { get; init; }
    /// Kept up to date on each click: a row scrolled away and back is made again from this.
    public bool Ticked { get; set; }
    public string Date { get; init; } = "";
    public string Chk { get; init; } = "";
    public string Payee { get; init; } = "";
    public string Amount { get; init; } = "";
    public long Cents { get; init; }
    /// Only Spending accounts have Chk #. Kept on each row, since the main window's register may show another account.
    public bool ShowChk { get; init; }
    public GridLength ChkWidth => ShowChk ? Cols.TickChk : new GridLength(0);
    public Visibility ChkVisibility => ShowChk ? Visibility.Visible : Visibility.Collapsed;
    public Thickness PayeeMargin => new(ShowChk ? 0 : -8, 0, 0, 0);
    public override string ToString() => Rows.Spoken(Date, Chk.Length > 0 ? $"check {Chk}" : "", Payee, Amount);
}

/// Wireframe 6, like ReconcileWindow in mac/Ledger/Reconcile.swift: two columns with tick boxes, Mark All, live
/// Cleared / Statement / Difference, Cancel, Finish Later and Done (offering an adjustment when the difference isn't 0.00).
public sealed partial class ReconcileView : UserControl
{
    readonly LedgerFile _file;
    readonly long _accountId;
    string _accountName;
    readonly Action _changed;
    readonly Action _close;
    readonly Action<long, bool> _show;
    ReconcileStatus? _status;
    /// A card's balances are what is owed, shown without a minus, as in Statement Details (W3-5).
    readonly long _sign;
    readonly bool _showChk;
    List<TickItem> _payments = [], _deposits = [];

    /// `changed` runs after each change (sidebar and Undo); `close` puts the register back; `show` puts it back on one
    /// entry, open to edit if asked.
    internal ReconcileView(LedgerFile file, long accountId, string accountName, Action changed, Action close, Action<long, bool> show)
    {
        InitializeComponent();
        Rows.Setup(Payments, Deposits);
        _file = file;
        _accountId = accountId;
        _accountName = accountName;
        _changed = changed;
        _close = close;
        _show = show;
        TitleText.Text = $"Reconcile: {accountName}";
        var kind = file.Accounts().FirstOrDefault(a => a.Id == accountId)?.Kind;
        _sign = kind == AccountKind.Credit ? -1 : 1;
        // A card's lists are named as its register's columns are (W6-42).
        if (kind == AccountKind.Credit) (PaymentsHead.Text, DepositsHead.Text) = ("Charges", "Payments");
        AutomationProperties.SetName(Payments, PaymentsHead.Text);
        AutomationProperties.SetName(Deposits, DepositsHead.Text);
        _showChk = kind is AccountKind.Checking or AccountKind.Cash;
        Loaded += (_, _) => Reload();
    }

    /// `keepPlace` (a change made outside this window, such as an entry added in the register): each list keeps its scroll
    /// place and its selected entries.
    /// The account was renamed: the heading follows the window's title.
    internal void SetName(string name)
    {
        _accountName = name;
        TitleText.Text = $"Reconcile: {name}";
    }

    internal void Reload(bool keepPlace = false)
    {
        var places = keepPlace ? new[] { Payments, Deposits }.Select(Place).ToArray() : null;
        try
        {
            if (_file.ReconcileSession(_accountId) is not { } session) { _close(); return; }
            StatementText.Text = $"Statement ending {Format.Date(session.StatementDate)}";
            var items = _file.ReconcileItems(_accountId);
            Payments.ItemsSource = _payments = items.Where(t => t.AmountCents < 0).Select(Item).ToList();
            Deposits.ItemsSource = _deposits = items.Where(t => t.AmountCents >= 0).Select(Item).ToList();
            ShowStatus();
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, "Couldn't show this reconcile", e); return; }
        if (places is null) return;
        Restore(Payments, places[0]);
        Restore(Deposits, places[1]);
    }

    static (double Offset, HashSet<long> Selected) Place(ListView list) =>
        (AccountView.Scroller(list)?.VerticalOffset ?? 0, [.. list.SelectedItems.OfType<TickItem>().Select(i => i.Id)]);

    static void Restore(ListView list, (double Offset, HashSet<long> Selected) place)
    {
        foreach (var item in list.Items.OfType<TickItem>().Where(i => place.Selected.Contains(i.Id))) list.SelectedItems.Add(item);
        list.UpdateLayout();
        AccountView.Scroller(list)?.ChangeView(null, place.Offset, null, disableAnimation: true);
    }

    TickItem Item(Txn t) => new()
    {
        ShowChk = _showChk,
        Id = t.Id,
        Ticked = t.Cleared != Cleared.None,
        Date = Format.Date(t.Date),
        Chk = t.ChkNo,
        Payee = t.Payee,
        Amount = Format.Money(Math.Abs(t.AmountCents)),
        Cents = Math.Abs(t.AmountCents),
    };

    void ShowStatus()
    {
        _status = _file.ReconcileStatus(_accountId);
        ClearedText.Text = Format.Money(_status.ClearedBalanceCents * _sign);
        EndingText.Text = Format.Money(_status.EndingBalanceCents * _sign);
        DifferenceText.Text = Format.Money(_status.DifferenceCents * _sign);
        foreach (var (rows, count, total) in new[] { (_payments, PaymentsCount, PaymentsTotal), (_deposits, DepositsCount, DepositsTotal) })
        {
            var ticked = rows.Where(r => r.Ticked).ToList();
            count.Text = $"{ticked.Count} of {rows.Count} cleared";
            total.Text = Format.Money(ticked.Sum(r => r.Cents));
        }
        DifferenceText.Style = _status.DifferenceCents == 0 ? null : TextStyles.Negative;
        DoneButton.Style = _status.DifferenceCents == 0 ? TextStyles.Get("AccentButtonStyle") : TextStyles.Get("DefaultButtonStyle");
        MarkAllButton.Content = AllTicked ? "Unmark All" : "Mark All";
    }

    /// Space ticks or unticks the selected entries, as clicking their boxes does. Tab and Shift+Tab go to the other list,
    /// its first entry selected if none is, so Space can tick it (W3-12, Chris 2026-12-05).
    async void List_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var list = (ListView)sender;
        if (e.Key == Windows.System.VirtualKey.Tab)
        {
            var other = list == Payments ? Deposits : Payments;
            if (other.Items.Count == 0) return;
            e.Handled = true;
            if (other.SelectedItems.Count == 0) other.SelectedIndex = 0;
            var at = other.SelectedItems[0];
            other.ScrollIntoView(at);
            other.UpdateLayout();
            if (other.ContainerFromItem(at) is ListViewItem row) row.Focus(FocusState.Keyboard);
            else other.Focus(FocusState.Keyboard);
            return;
        }
        if (e.Key != Windows.System.VirtualKey.Space || e.OriginalSource is not ListViewItem || list.SelectedItems.Count == 0) return;
        e.Handled = true;
        // An entry deleted in the register meanwhile is skipped without a word; one that can't be ticked for another reason
        // is said after the rest (W6-33, Chris 2026-12-24).
        var gone = false;
        LedgerException? failed = null;
        foreach (var item in list.SelectedItems.OfType<TickItem>().ToList())
        {
            try { _file.ToggleCleared(item.Id); }
            catch (LedgerException.EntryDeleted) { gone = true; continue; }
            catch (LedgerException ex) { failed ??= ex; continue; }
            item.Ticked = !item.Ticked;
            if (list.ContainerFromItem(item) is ListViewItem { ContentTemplateRoot: Grid { Children: [CheckBox box, ..] } }) box.IsChecked = item.Ticked;
        }
        try { ShowStatus(); }
        catch (LedgerException ex) { failed ??= ex; }
        _changed();
        if (failed is not null) await Dialogs.Error(XamlRoot, "Couldn't tick this entry", failed);
        if (gone || failed is not null) Reload(keepPlace: true);
    }

    /// Mark All turns into Unmark All once every entry is ticked, to start the reconcile over (Dad, 2026-12-15).
    internal bool AllTicked => _payments.Concat(_deposits).ToList() is { Count: > 0 } all && all.All(i => i.Ticked);

    // A tick only changes the totals, so the lists stay where they are.
    async void Tick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: TickItem item } box) return;
        try
        {
            _file.ToggleCleared(item.Id);
            item.Ticked = box.IsChecked == true;
            ShowStatus();
            _changed();
        }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, "Couldn't tick this entry", ex); Reload(); }
    }

    /// Right-click, or the menu key: Show in Register, Edit… and Delete, as on the Mac (Chris, 2026-12-04). The statement's
    /// interest and service charge are changed in Statement Details, so they get Show in Register only.
    async void List_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var item = RowMenus.RowOf<TickItem>(e.OriginalSource);
        if (item is null) return;
        e.Handled = true;
        ReconcileSession? session;
        try { session = _file.ReconcileSession(_accountId); }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, "Couldn't show this reconcile", ex); return; }
        var menu = new MenuFlyout();
        void Add(string text, Action click) { var m = new MenuFlyoutItem { Text = text }; m.Click += (_, _) => click(); menu.Items.Add(m); }
        Add("Show in Register", () => _show(item.Id, false));
        if (item.Id != session?.InterestTxnId && item.Id != session?.ServiceChargeTxnId)
        {
            Add("Edit…", () => _show(item.Id, true));
            Add("Delete", async () =>
            {
                try { _file.DeleteTransaction(item.Id, false); }
                catch (LedgerException ex) { await Dialogs.Error(XamlRoot, "Couldn't delete this entry", ex); return; }
                _changed();
                Reload();
                Notice.Deleted(item.Payee.Length > 0 ? $"“{item.Payee}”" : $"the {item.Date} entry");
            });
        }
        var list = (ListView)sender;
        menu.ShowFor(list, e);
    }

    /// Back to the statement details, to fix a wrong date, balance, service charge or interest. Ticks are kept.
    async void Details_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_file.ReconcileSession(_accountId) is not { } session) { _close(); return; }
            var dialog = new ReconcileStartDialog(XamlRoot, _file, new Names(_file), _accountId, _accountName, session.PriorBalanceCents, session);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, "Couldn't change the statement details", ex); return; }
        _changed();
        Reload();
    }

    /// The main window's Account menu.
    internal void Press(string button)
    {
        var e = new RoutedEventArgs();
        switch (button)
        {
            case "mark": MarkAll_Click(this, e); break;
            case "details": Details_Click(this, e); break;
            case "later": FinishLater_Click(this, e); break;
            case "cancel": Cancel_Click(this, e); break;
        }
    }

    void MarkAll_Click(object sender, RoutedEventArgs e)
    {
        if (AllTicked) Run("Couldn't unmark all", () => _file.UnmarkAll(_accountId), close: false);
        else Run("Couldn't mark all", () => _file.MarkAll(_accountId), close: false);
    }

    void Cancel_Click(object sender, RoutedEventArgs e) => Run("Couldn't cancel the reconcile", () => _file.CancelReconcile(_accountId), close: true);

    /// Finish Later just leaves; pressing Reconcile again resumes here.
    void FinishLater_Click(object sender, RoutedEventArgs e) => _close();

    async void Done_Click(object sender, RoutedEventArgs e)
    {
        // A question open in another window: the payment couldn't be asked, so nothing happens until it is answered.
        if (_status is not { } s || Dialog.IsOpen) return;
        var adjust = false;
        if (s.DifferenceCents != 0)
        {
            if (!await Dialogs.Confirm(XamlRoot, "The difference isn't 0.00",
                    $"Ledger can add a Balance Adjustment entry of {Format.Money(s.DifferenceCents * _sign)} so the account matches the statement.",
                    "Add Adjustment and Finish", "Keep Reconciling")) return;
            adjust = true;
        }
        // A card whose statement shows money owed: ask which account paid it, and when. The reconcile finishes only when the
        // payment is recorded; Cancel leaves it as Finish Later does, the entries cleared, not reconciled (W3-7, Chris 2026-12-06).
        if (s.EndingBalanceCents * _sign > 0 && _sign < 0)
        {
            TransferMoneyDialog pay;
            try
            {
                pay = new TransferMoneyDialog(XamlRoot, _file, _accountId, s.EndingBalanceCents * _sign, adjust);
                await pay.ShowAsync();
            }
            catch (LedgerException ex) { await Dialogs.Error(XamlRoot, "Couldn't record the payment", ex); return; }
            _changed();
            _close();
            return;
        }
        Run("Couldn't finish the reconcile", () => _file.FinishReconcile(_accountId, adjust), close: true);
    }

    async void Run(string failed, Action change, bool close)
    {
        try { change(); }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, failed, ex); return; }
        _changed();
        if (close) _close();
        else Reload();
    }
}
