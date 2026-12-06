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
    /// This Month only: Paid or Received.
    public string Status { get; init; } = "";
    /// All only: in the Paused section, in secondary text.
    public bool Paused { get; init; }
    public Style? TextStyle => Paused ? TextStyles.Secondary : null;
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
    public string Payment => Format.Columns(Cents).Payment;
    public string Deposit => Format.Columns(Cents).Deposit;
    public override string ToString() => Rows.Spoken(Status, Paused ? $"{Name}, paused" : Name, Payee, Account, Type, Entry is null ? "" : Method, Frequency, Date,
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

    bool OnAll => Tabs.SelectedItem == AllTab;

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

            // Active ones by next due (the core's order), then the Paused section (Chris, 2026-12-04).
            var selected = AllList.SelectedItem switch { ScheduleItem i => i.Id, SectionItem => -1L, _ => (long?)null };
            var all = new List<object>(_schedules.Where(s => s.Input.Active).Select(AllItem));
            var paused = _schedules.Where(s => !s.Input.Active).ToArray();
            if (paused.Length > 0)
            {
                var open = App.Current!.Prefs.PausedSchedulesOpen;
                all.Add(new SectionItem("\uE769", "Paused", paused.Length, "schedule", "schedules", open));
                if (open) all.AddRange(paused.Select(AllItem));
            }
            AllList.ItemsSource = all;
            if (all.FirstOrDefault(i => i is ScheduleItem s ? s.Id == selected : selected == -1 && i is SectionItem) is { } keep) AllList.SelectedItem = keep;
            ShowEmpty(m.Transactions.Length == 0);
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, "Couldn't show the schedules", e); }
    }

    static ScheduleItem AllItem(Schedule s) => new()
    {
        Id = s.Id,
        Name = s.Input.Name,
        Type = TypeOf(s.Input.Kind),
        Frequency = ScheduleEditor.FrequencyName(s.Input.Frequency),
        Paused = !s.Input.Active,
        Payee = PayeeOf(s.Input),
        Date = Format.Date(s.Input.NextDue),
        Cents = s.AmountCents,
    };

    /// No schedules at all: one empty state in place of both tabs, and no tabs. Nothing entered in the month: an empty state
    /// under the month arrows. Only after the first load, so a full file doesn't flash it.
    void ShowEmpty(bool monthEmpty)
    {
        var none = _schedules.Length == 0;
        Tabs.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        if (none) Empty.Show(EmptyState.Calendar, "No Schedules", "Set up a bill, paycheck or transfer that repeats, and it will be listed here with its next due date.", "New Schedule…", () => Edit(null));
        else Empty.Hide();
        ShowTab();
        MonthHeader.Visibility = MonthListArea.Visibility = MonthFooter.Visibility = monthEmpty ? Visibility.Collapsed : Visibility.Visible;
        var today = DateTime.Today;
        if (monthEmpty)
            MonthEmpty.Show(EmptyState.Calendar, _month.Year == today.Year && _month.Month == today.Month ? "Nothing Entered This Month" : $"Nothing Entered in {Format.Month(_month)}",
                "Schedules due later are under All.", "Show All", () => Tabs.SelectedItem = AllTab);
        else MonthEmpty.Hide();
    }

    void ShowTab()
    {
        var none = _schedules.Length == 0;
        MonthPage.Visibility = !none && !OnAll ? Visibility.Visible : Visibility.Collapsed;
        AllPage.Visibility = !none && OnAll ? Visibility.Visible : Visibility.Collapsed;
    }

    static string TypeOf(string kind) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(kind);
    static string MethodOf(string kind) => kind switch { "bill" => "Payment", "income" => "Deposit", "group" => "Transaction", _ => "" };

    /// The payee, or how many when a Group has several.
    static string PayeeOf(ScheduleInput s)
    {
        var payees = s.Lines.Select(l => l.Payee).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return payees.Count > 1 ? Format.Count(payees.Count, "payee", "payees") : payees.FirstOrDefault() ?? "";
    }

    void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (AllPage is null) return; // still loading
        ShowTab();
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
    static ScheduleItem? RowOf(object source) => RowMenus.RowOf<ScheduleItem>(source);

    void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (RowOf(e.OriginalSource) is { } i) Open(i);
    }

    /// Enter edits; on the Paused header Enter or Space opens or closes it, and Right and Left open and close it.
    void List_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.OriginalSource is ListViewItem { Content: SectionItem s })
        {
            if (e.Key is VirtualKey.Enter or VirtualKey.Space || (e.Key == VirtualKey.Right && !s.Open) || (e.Key == VirtualKey.Left && s.Open))
            {
                e.Handled = true;
                Toggle(!s.Open);
            }
            return;
        }
        if (e.Key == VirtualKey.Enter && RowOf(e.OriginalSource) is { } i) { e.Handled = true; Open(i); }
    }

    void AllList_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is SectionItem) Toggle();
    }

    /// Opens or closes the Paused section, and remembers it.
    void Toggle(bool? open = null)
    {
        var prefs = App.Current!.Prefs;
        var now = open ?? !prefs.PausedSchedulesOpen;
        if (now == prefs.PausedSchedulesOpen) return;
        prefs.PausedSchedulesOpen = now;
        prefs.Save();
        Reload();
        AllList.Focus(FocusState.Programmatic);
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
            var pause = new MenuFlyoutItem { Text = item.Paused ? "Resume" : "Pause" };
            pause.Click += (_, _) => { if (_schedules.FirstOrDefault(s => s.Id == item.Id) is { } s) SetActive(s, item.Paused); };
            var delete = new MenuFlyoutItem { Text = "Delete" };
            delete.Click += (_, _) => Delete(item);
            menu.Items.Add(pause);
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(delete);
        }
        menu.ShowFor(list, e);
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

    /// Pause, or Resume. Resuming one that missed more than one due date asks first, as the schedule dialog does; one due
    /// today or earlier is then entered right away, before the page reads the file again, or its entries wouldn't show.
    async void SetActive(Schedule s, bool active)
    {
        var input = s.Input with { Active = active };
        var today = Format.Iso(Format.Today);
        if (active && Entries.MissedEntries(input, today) is { } count)
        {
            var resumed = input with { NextDue = LedgerCoreMethods.ScheduleDueFrom(input, today) };
            var q = ScheduleEditor.CatchUp(input, resumed, count);
            var ask = new Dialog(XamlRoot, q.Title, "Resume From Today")
            {
                SecondaryButtonText = q.All,
                Content = new TextBlock { Text = q.Text, TextWrapping = TextWrapping.Wrap },
            };
            switch (await ask.ShowAsync())
            {
                case ContentDialogResult.Primary: input = resumed; break;
                case ContentDialogResult.Secondary: break;
                default: return;
            }
        }
        try
        {
            File.EditSchedule(s.Id, input);
            if (active) File.RunDueSchedules(today);
        }
        catch (LedgerException e) { await Dialogs.Error(XamlRoot, active ? $"Couldn't resume “{s.Input.Name}”" : $"Couldn't pause “{s.Input.Name}”", e); }
        _changed();
        Reload();
        Rows.Return(AllList, -1);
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
        try { if (editor.Saved) File.RunDueSchedules(Format.Iso(Format.Today)); }
        catch (LedgerException e) { await Dialogs.Error(XamlRoot, "Couldn't enter the due schedules", e); }
        _changed();
        Reload();
        if (editor.Deleted) ShowDeleted(schedule!.Input.Name);
        // The payee was renamed on the schedule: Rename (or Merge) Everywhere, or Only This Schedule (W3-17, Chris 2026-12-06).
        if (editor.Renames is { Count: > 0 } renames)
        {
            var q = Entries.RenameQuestion(renames);
            if (!await Dialogs.Confirm(XamlRoot, q.Title, q.Text, q.Yes, "Only This Schedule")) return;
            try { foreach (var r in renames) File.MergePayee(r.Old.Id, r.New); }
            catch (LedgerException e) { await Dialogs.Error(XamlRoot, "Couldn't rename the payee", e); }
            _changed();
            Reload();
        }
    }
}
