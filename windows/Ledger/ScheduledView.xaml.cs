using System.Globalization;
using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using uniffi.ledger_core;
using Windows.System;

namespace Ledger;

/// A row of This Month (an entry) or All (a schedule).
public sealed class ScheduleItem
{
    /// All only: the schedule.
    internal long Id { get; init; }
    /// This Month only: the entry.
    internal Txn? Entry { get; init; }
    public string Date { get; init; } = "";
    public string Name { get; init; } = "";
    /// Account on This Month, Type on All.
    public string Detail { get; init; } = "";
    /// Status, Payee, Method and Frequency are for All only.
    public string Status { get; init; } = "";
    public string Payee { get; init; } = "";
    public string Method { get; init; } = "";
    public string Frequency { get; init; } = "";
    public string Payment { get; init; } = "";
    /// Deposit on This Month, Amount on All.
    public string Amount { get; init; } = "";
}

/// Wireframes 7 and 8, like ScheduledView in mac/Ledger/Scheduled.swift, but opening on All (Chris, 2026-12-02).
public sealed partial class ScheduledView : UserControl, IFilePage
{
    readonly Action _changed;
    readonly Action<long, long> _goTo;
    DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    Schedule[] _schedules = [];

    LedgerFile File { get; }
    LedgerFile IFilePage.File => File;

    /// `changed` updates the sidebar and Undo; `goTo` (account, entry) jumps to an entry in its register.
    internal ScheduledView(LedgerFile file, Action changed, Action<long, long> goTo)
    {
        InitializeComponent();
        Rows.Setup(MonthList, AllList);
        File = file;
        _changed = changed;
        _goTo = goTo;
        Loaded += (_, _) => Reload();
    }

    /// Reads both tabs again; the tab and month on screen stay.
    public void Reload()
    {
        try
        {
            var names = File.Accounts().ToDictionary(a => a.Id, a => a.Name);
            var m = File.SchedulesThisMonth(_month.Year, (uint)_month.Month);
            MonthText.Text = _month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
            MonthList.ItemsSource = m.Transactions.Select(t => new ScheduleItem
            {
                Entry = t,
                Date = Format.Date(t.Date),
                Name = t.Payee,
                Detail = names.GetValueOrDefault(t.AccountId, ""),
                Payment = t.AmountCents < 0 ? Format.Money(-t.AmountCents) : "",
                Amount = t.AmountCents > 0 ? Format.Money(t.AmountCents) : "",
            }).ToList();
            PaymentsText.Text = Format.Money(-m.PaymentsCents);
            DepositsText.Text = Format.Money(m.DepositsCents);

            _schedules = File.Schedules();
            AllList.ItemsSource = _schedules.Select(s => new ScheduleItem
            {
                Id = s.Id,
                Name = s.Input.Name,
                Detail = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.Input.Kind),
                Frequency = ScheduleEditor.FrequencyName(s.Input.Frequency),
                Status = s.Input.Active ? "Active" : "Paused",
                Payee = PayeeOf(s.Input),
                Method = s.Input.Kind switch { "bill" => "Payment", "income" => "Deposit", _ => "Transaction" },
                Date = Format.Date(s.Input.NextDue),
                Amount = Format.Money(s.AmountCents),
            }).ToList();
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, e); }
    }

    /// The payee, or how many when a Group has several.
    static string PayeeOf(ScheduleInput s)
    {
        var payees = s.Lines.Select(l => l.Payee).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return payees.Count > 1 ? $"{payees.Count} payees" : payees.FirstOrDefault() ?? "";
    }

    void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (AllPage is null) return; // still loading
        var all = sender.SelectedItem == AllTab;
        MonthPage.Visibility = all ? Visibility.Collapsed : Visibility.Visible;
        AllPage.Visibility = all ? Visibility.Visible : Visibility.Collapsed;
    }

    void Previous_Click(object sender, RoutedEventArgs e) { _month = _month.AddMonths(-1); Reload(); }
    void Next_Click(object sender, RoutedEventArgs e) { _month = _month.AddMonths(1); Reload(); }

    /// The row an event came from: the row itself when it came from the keyboard, something inside it from the mouse.
    static ScheduleItem? RowOf(object source) =>
        source is ListViewItem { Content: ScheduleItem i } ? i : (source as FrameworkElement)?.DataContext as ScheduleItem;

    void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (RowOf(e.OriginalSource) is { } i) Open(i);
    }

    void List_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && RowOf(e.OriginalSource) is { } i) { e.Handled = true; Open(i); }
    }

    /// Opens the editor; on This Month, for the schedule that made the entry.
    void Open(ScheduleItem item)
    {
        try
        {
            var id = item.Entry is { } t ? File.ScheduleOf(t.Id) : item.Id;
            if (_schedules.FirstOrDefault(s => s.Id == id) is { } s) Edit(s);
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, e); }
    }

    /// Right-click, Shift+F10 or the menu key. On All, Go to Transaction means what the schedule made last; a Group made several.
    void List_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (RowOf(e.OriginalSource) is not { } item) return;
        e.Handled = true;
        var list = (ListView)sender;
        list.SelectedItem = item;
        Txn[] made;
        try { made = item.Entry is { } entry ? [entry] : File.ScheduleLastEntries(item.Id); }
        catch (LedgerException x) { _ = Dialogs.Error(XamlRoot, x); return; }

        var edit = new MenuFlyoutItem { Text = "Edit" };
        edit.Click += (_, _) => Open(item);
        MenuFlyoutItemBase go;
        if (made.Length > 1)
        {
            var sub = new MenuFlyoutSubItem { Text = "Go to Transaction" };
            foreach (var t in made) sub.Items.Add(GoItem($"{t.Payee}  {Format.Money(t.AmountCents)}".Trim(), t));
            go = sub;
        }
        else go = made.Length == 1 ? GoItem("Go to Transaction", made[0]) : new MenuFlyoutItem { Text = "Go to Transaction", IsEnabled = false };
        var menu = new MenuFlyout { Items = { edit, go } };
        // Not on This Month, where a row is an entry and Delete would look like it deletes that.
        if (item.Entry is null)
        {
            var delete = new MenuFlyoutItem { Text = "Delete" };
            delete.Click += (_, _) => Delete(item);
            menu.Items.Add(delete);
        }
        if (e.TryGetPosition(list, out var at)) menu.ShowAt(list, at);
        else menu.ShowAt((FrameworkElement)e.OriginalSource);
    }

    MenuFlyoutItem GoItem(string text, Txn t)
    {
        var i = new MenuFlyoutItem { Text = text };
        i.Click += (_, _) => _goTo(t.AccountId, t.Id);
        return i;
    }

    /// Asks like Delete Schedule… in the editor.
    async void Delete(ScheduleItem item)
    {
        if (!await Dialogs.Confirm(XamlRoot, $"Delete “{item.Name}”?", "Entries it already made stay in the registers.", "Delete")) return;
        var index = AllList.SelectedIndex;
        try { File.DeleteSchedule(item.Id); }
        catch (LedgerException e) { await Dialogs.Error(XamlRoot, e); }
        _changed();
        Reload();
        Rows.Return(AllList, index);
    }

    void New_Click(object sender, RoutedEventArgs e) => Edit(null);

    async void Edit(Schedule? schedule)
    {
        try
        {
            var editor = new ScheduleEditor(XamlRoot, File, schedule);
            await editor.ShowAsync();
            if (!editor.Changed) return;
            // A schedule due today or earlier is entered right away, as it would be at the next launch.
            File.RunDueSchedules(Format.Iso(DateOnly.FromDateTime(DateTime.Today)));
        }
        catch (LedgerException e) { await Dialogs.Error(XamlRoot, e); }
        _changed();
        Reload();
    }
}
