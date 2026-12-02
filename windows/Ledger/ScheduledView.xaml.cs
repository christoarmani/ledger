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
    /// The entry's id on This Month, the schedule's id on All.
    public long Id { get; init; }
    /// This Month only: the entry's account.
    public long AccountId { get; init; }
    public string Date { get; init; } = "";
    public string Name { get; init; } = "";
    /// Account on This Month, Type on All.
    public string Detail { get; init; } = "";
    public string Frequency { get; init; } = "";
    public string Payment { get; init; } = "";
    /// Deposit on This Month, Amount on All.
    public string Amount { get; init; } = "";
}

/// Wireframes 7 and 8, like ScheduledView in mac/Ledger/Scheduled.swift.
public sealed partial class ScheduledView : UserControl
{
    readonly Action _changed;
    readonly Action<long, long> _goTo;
    DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    Schedule[] _schedules = [];

    internal LedgerFile File { get; }

    /// `changed` updates the sidebar and Undo; `goTo` (account, entry) jumps to an entry in its register.
    internal ScheduledView(LedgerFile file, Action changed, Action<long, long> goTo)
    {
        InitializeComponent();
        File = file;
        _changed = changed;
        _goTo = goTo;
        Loaded += (_, _) => Reload();
    }

    /// Reads both tabs again; the tab and month on screen stay.
    internal void Reload()
    {
        try
        {
            var names = File.Accounts().ToDictionary(a => a.Id, a => a.Name);
            var m = File.SchedulesThisMonth(_month.Year, (uint)_month.Month);
            MonthText.Text = _month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
            MonthList.ItemsSource = m.Transactions.Select(t => new ScheduleItem
            {
                Id = t.Id,
                AccountId = t.AccountId,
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
                Date = s.Input.Active ? Format.Date(s.Input.NextDue) : "Paused",
                Amount = Format.Money(s.AmountCents),
            }).ToList();
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, e); }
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

    void List_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args) =>
        args.ItemContainer.FontSize = Cols.FontSize;

    void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is ScheduleItem i) Open(i);
    }

    void List_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && e.OriginalSource is ListViewItem { Content: ScheduleItem i }) { e.Handled = true; Open(i); }
    }

    /// This Month jumps to the entry in its register; All opens the editor.
    void Open(ScheduleItem item)
    {
        if (Tabs.SelectedItem == AllTab) Edit(_schedules.FirstOrDefault(s => s.Id == item.Id));
        else _goTo(item.AccountId, item.Id);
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
