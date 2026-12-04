using System.Globalization;
using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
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
    /// Paid or Received on This Month, Active or Paused on All.
    public string Status { get; init; } = "";
    /// Paused schedules are faded.
    public double Opacity { get; init; } = 1;
    public string Payee { get; init; } = "";
    public string Type { get; init; } = "";
    public string Method { get; init; } = "";
    /// All only.
    public string Name { get; init; } = "";
    public string Frequency { get; init; } = "";
    /// This Month only.
    public string Account { get; init; } = "";
    /// One of these is filled in, by the sign; on All a Group goes by its total.
    internal long Cents { get; init; }
    public string Payment => Cents < 0 ? Format.Money(-Cents) : "";
    public string Deposit => Cents > 0 ? Format.Money(Cents) : "";
    public override string ToString() => Rows.Spoken(Status, Name, Payee, Account, Type, Method, Frequency, Date,
        Payment.Length > 0 ? $"payment {Payment}" : Deposit.Length > 0 ? $"deposit {Deposit}" : "");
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
        Rows.Headings(MonthHeader, AllHeader);
        Loaded += (_, _) => Reload();
    }

    /// Reads both tabs again; the tab and month on screen stay.
    public void Reload()
    {
        try
        {
            var names = File.Accounts().ToDictionary(a => a.Id, a => a.Name);
            var m = File.SchedulesThisMonth(_month.Year, (uint)_month.Month);
            MonthButton.Content = Format.Month(_month);
            _schedules = File.Schedules();
            var kinds = _schedules.ToDictionary(s => s.Id, s => s.Input.Kind);
            MonthList.ItemsSource = m.Transactions.Select(t =>
            {
                var kind = File.ScheduleOf(t.Id) is { } id ? kinds.GetValueOrDefault(id, "") : "";
                return new ScheduleItem
                {
                    Entry = t,
                    Status = t.AmountCents > 0 ? "Received" : "Paid",
                    Date = Format.Date(t.Date),
                    Payee = t.Payee,
                    Type = TypeOf(kind),
                    Method = MethodOf(kind),
                    Account = names.GetValueOrDefault(t.AccountId, ""),
                    Cents = t.AmountCents,
                };
            }).ToList();
            PaymentsText.Text = Format.Money(-m.PaymentsCents);
            DepositsText.Text = Format.Money(m.DepositsCents);

            AllList.ItemsSource = _schedules.Select(s => new ScheduleItem
            {
                Id = s.Id,
                Name = s.Input.Name,
                Type = TypeOf(s.Input.Kind),
                Frequency = ScheduleEditor.FrequencyName(s.Input.Frequency),
                Status = s.Input.Active ? "Active" : "Paused",
                Opacity = s.Input.Active ? 1 : 0.6,
                Payee = PayeeOf(s.Input),
                Method = MethodOf(s.Input.Kind),
                Date = Format.Date(s.Input.NextDue),
                Cents = s.AmountCents,
            }).ToList();
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, "Couldn't show the schedules", e); }
    }

    static string TypeOf(string kind) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(kind);
    static string MethodOf(string kind) => kind switch { "bill" => "Payment", "income" => "Deposit", "group" => "Transaction", _ => "" };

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

    /// The year the month picker shows; picking a month is what moves the page.
    int _pickYear;

    void MonthFlyout_Opening(object sender, object e) => ShowYear(_month.Year);
    void PreviousYear_Click(object sender, RoutedEventArgs e) => ShowYear(_pickYear - 1);
    void NextYear_Click(object sender, RoutedEventArgs e) => ShowYear(_pickYear + 1);

    void ShowYear(int year)
    {
        _pickYear = Math.Clamp(year, 1900, 2999);
        YearText.Text = _pickYear.ToString(CultureInfo.InvariantCulture);
        MonthGrid.Children.Clear();
        for (var i = 0; i < 12; i++)
        {
            var month = new DateOnly(_pickYear, i + 1, 1);
            var b = new Button { Content = Format.Month(month, "MMM"), HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(b, Format.Month(month));
            if (month == _month) b.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            b.Click += (_, _) => { MonthFlyout.Hide(); _month = month; Reload(); };
            Grid.SetRow(b, i / 4);
            Grid.SetColumn(b, i % 4);
            MonthGrid.Children.Add(b);
        }
    }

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
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, "Couldn't open this schedule", e); }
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
        catch (LedgerException x) { _ = Dialogs.Error(XamlRoot, "Couldn't find this schedule's entries", x); return; }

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

    async void Delete(ScheduleItem item)
    {
        var index = AllList.SelectedIndex;
        try { File.DeleteSchedule(item.Id); }
        catch (LedgerException e) { await Dialogs.Error(XamlRoot, $"Couldn't delete “{item.Name}”", e); Reload(); return; }
        _changed();
        Reload();
        Rows.Return(AllList, index);
        ShowDeleted(item.Name);
    }

    static void ShowDeleted(string name) => Notice.Deleted($"“{name}”", "Entries it already made stay in the registers.");

    void New_Click(object sender, RoutedEventArgs e) => Edit(null);

    async void Edit(Schedule? schedule)
    {
        ScheduleEditor editor;
        try { editor = new ScheduleEditor(XamlRoot, File, schedule); }
        catch (LedgerException e) { await Dialogs.Error(XamlRoot, "Couldn't open the schedule editor", e); return; }
        await editor.ShowAsync();
        if (!editor.Saved && !editor.Deleted) return;
        // A schedule due today or earlier is entered right away, as it would be at the next launch. Not after a delete, which
        // must stay the latest change for Undo.
        try { if (editor.Saved) File.RunDueSchedules(Format.Iso(DateOnly.FromDateTime(DateTime.Today))); }
        catch (LedgerException e) { await Dialogs.Error(XamlRoot, "Couldn't enter the due schedules", e); }
        _changed();
        Reload();
        if (editor.Deleted) ShowDeleted(schedule!.Input.Name);
    }
}
