using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using uniffi.ledger_core;

namespace Ledger;

/// Wireframe 9, like ScheduleEditor in mac/Ledger/Scheduled.swift. Bill and Income have one line; Group has several,
/// all entered together on the due date.
sealed partial class ScheduleEditor : Dialog
{
    static readonly string[] Kinds = ["bill", "income", "group"];
    static readonly Frequency[] Frequencies = [Frequency.Weekly, Frequency.Biweekly, Frequency.Monthly, Frequency.Quarterly, Frequency.Yearly];

    /// The column headings, and each field's name for a screen reader.
    static readonly string[] LineFields = ["Account", "Pay To/Receive From", "Category", "Amount"];

    /// `Was` is the saved line, whose check number and memos (not shown here) are kept.
    sealed record Line(Grid Row, ComboBox Account, AutoSuggestBox Payee, AutoSuggestBox Category, TextBox Amount, ScheduleLine? Was)
    {
        /// A saved line with more than one split; its splits stay as they are and the editor shows the total.
        internal SplitInput[]? KeptSplits => Was is { Splits.Length: not 1 } ? Was.Splits : null;
        internal bool IsBlank => Payee.Text.Trim().Length == 0 && Category.Text.Trim().Length == 0 && Amount.Text.Trim().Length == 0;
    }

    readonly LedgerFile _file;
    readonly Names _names;
    readonly List<string> _payees;
    readonly Schedule? _schedule;
    /// Open accounts, plus any closed one this schedule already uses.
    readonly Account[] _accounts;
    string _kind;
    readonly List<Line> _lines = [];
    readonly TextBox _name = new() { Header = "Name" };
    readonly RadioButtons _type = new() { Header = "Type", MaxColumns = 3, ItemsSource = new[] { "Bill", "Income", "Group" } };
    readonly ComboBox _frequency = new() { Header = "Frequency", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = Frequencies.Select(FrequencyName).ToList() };
    readonly TextBox _due = new() { Header = "Next due" };
    readonly CheckBox _active = new() { Content = "Active", IsChecked = true };
    readonly StackPanel _rows = new() { Spacing = 6 };
    readonly TextBlock _error = new() { Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"], TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

    /// True after a save or a delete.
    internal bool Changed { get; private set; }

    internal static string FrequencyName(Frequency f) => f == Frequency.Biweekly ? "Every 2 weeks" : f.ToString();

    internal ScheduleEditor(XamlRoot root, LedgerFile file, Schedule? schedule)
    {
        XamlRoot = root;
        _file = file;
        _schedule = schedule;
        _names = new Names(file);
        _payees = [.. file.Payees("").Select(p => p.Name)];
        _accounts = file.Accounts().Where(a => !a.Closed || schedule?.Input.Lines.Any(l => l.AccountId == a.Id) == true).ToArray();
        _kind = schedule?.Input.Kind ?? "bill";

        Title = schedule is null ? "New Schedule" : "Edit Schedule";
        PrimaryButtonText = "Save";
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;
        Resources["ContentDialogMaxWidth"] = 820d;
        PrimaryButtonClick += Save;

        _name.Text = schedule?.Input.Name ?? "";
        _type.SelectedIndex = Array.IndexOf(Kinds, _kind);
        _frequency.SelectedIndex = Array.IndexOf(Frequencies, schedule?.Input.Frequency ?? Frequency.Monthly);
        _due.Text = schedule is null ? Format.Date(DateOnly.FromDateTime(DateTime.Today)) : Format.Date(schedule.Input.NextDue);
        _active.IsChecked = schedule?.Input.Active ?? true;
        foreach (var l in schedule?.Input.Lines ?? []) AddLine(l.AccountId, l);
        if (_lines.Count == 0) AddLine(null, null);
        FitLines();
        _type.SelectionChanged += (_, _) => KindChanged();

        var when = new Grid { ColumnSpacing = 8 };
        for (var i = 0; i < 2; i++) when.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_due, 1);
        foreach (var e in new UIElement[] { _frequency, _due }) when.Children.Add(e);

        var header = Columns();
        foreach (var (text, i) in LineFields.Select((t, i) => (t, i)))
        {
            var t = new TextBlock { Text = text };
            if (i == 3) t.TextAlignment = TextAlignment.Right;
            Grid.SetColumn(t, i);
            header.Children.Add(t);
        }
        // The scroll bar sits in the dialog's own margin, so the lines end level with the fields above.
        var lines = new StackPanel { Spacing = 8 };
        lines.Children.Add(header);
        lines.Children.Add(new ScrollViewer { Content = _rows, MaxHeight = 260, Padding = new Thickness(0, 0, 16, 0), Margin = new Thickness(0, 0, -16, 0) });

        var foot = new Grid();
        foot.Children.Add(_active);
        if (schedule is not null) foot.Children.Add(DeleteButton(schedule));

        var panel = new StackPanel { Spacing = 16, Width = 700 };
        foreach (var e in new UIElement[] { _name, _type, when, lines, foot, _error }) panel.Children.Add(e);
        Content = panel;
        Opened += (_, _) => _name.Focus(FocusState.Keyboard);
    }

    void ShowProblem(string text)
    {
        _error.Text = text;
        _error.Visibility = Visibility.Visible;
    }

    /// Only one ContentDialog can be open, so Delete asks in a flyout.
    Button DeleteButton(Schedule schedule)
    {
        var yes = new Button { Content = "Delete Schedule" };
        var ask = new StackPanel { Spacing = 12, MaxWidth = 300 };
        ask.Children.Add(new TextBlock { Text = $"Delete “{schedule.Input.Name}”?", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], TextWrapping = TextWrapping.Wrap });
        ask.Children.Add(new TextBlock { Text = "Entries it already made stay in the registers.", TextWrapping = TextWrapping.Wrap });
        ask.Children.Add(yes);
        var flyout = new Flyout { Content = ask };
        yes.Click += (_, _) =>
        {
            flyout.Hide();
            try { _file.DeleteSchedule(schedule.Id); }
            catch (LedgerException e) { ShowProblem(e.Message); return; }
            Changed = true;
            Hide();
        };
        return new Button { Content = "Delete Schedule…", Flyout = flyout, HorizontalAlignment = HorizontalAlignment.Right };
    }

    /// Account and Pay To/Receive From fill the left half of the 700 panel (150 + 8 + 188 = 346), so Category starts level with Next due.
    static Grid Columns()
    {
        var g = new Grid { ColumnSpacing = 8 };
        foreach (var w in new[] { new GridLength(150), new GridLength(188), new GridLength(1, GridUnitType.Star), new GridLength(110) })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        return g;
    }

    void AddLine(long? accountId, ScheduleLine? was)
    {
        var account = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = _accounts.Select(a => a.Name).ToList() };
        account.SelectedIndex = _accounts.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(_accounts, a => a.Id == accountId));
        var payee = new AutoSuggestBox { Text = was?.Payee ?? "", UpdateTextOnSelect = true };
        Typeahead.Add(payee, q => Suggestions.For(_payees, q));
        var category = new AutoSuggestBox { UpdateTextOnSelect = true };
        CategoryArrow.Add(category, () => _names.All(account.SelectedIndex < 0 ? null : _accounts[account.SelectedIndex].Id));
        var amount = new TextBox { PlaceholderText = "0.00", TextAlignment = TextAlignment.Right };
        var row = Columns();
        var line = new Line(row, account, payee, category, amount, was);
        if (was is not null)
        {
            var total = was.Splits.Sum(s => s.AmountCents);
            amount.Text = Format.Money(_kind == "group" ? total : Math.Abs(total));
            if (line.KeptSplits is not null)
            {
                category.PlaceholderText = "--Split--";
                category.IsEnabled = amount.IsEnabled = false;
            }
            else category.Text = _names.Of(was.Splits[0].CategoryId, was.Splits[0].TransferAccountId);
        }
        Typeahead.Add(category, q => _names.Suggest(q, account.SelectedIndex < 0 ? 0 : _accounts[account.SelectedIndex].Id), parts: true);
        payee.TextChanged += (_, _) => FitLines();
        amount.TextChanged += (_, _) => FitLines();
        FrameworkElement[] cells = [account, payee, category, amount];
        for (var i = 0; i < cells.Length; i++)
        {
            AutomationProperties.SetName(cells[i], LineFields[i]);
            Grid.SetColumn(cells[i], i);
            row.Children.Add(cells[i]);
        }
        _rows.Children.Add(row);
        _lines.Add(line);
    }

    /// Bill and Income keep exactly one line; Group always ends with a blank line to type into.
    void FitLines()
    {
        if (_lines.Count == 0) return;
        if (_kind != "group")
        {
            while (_lines.Count > 1)
            {
                _rows.Children.Remove(_lines[^1].Row);
                _lines.RemoveAt(_lines.Count - 1);
            }
        }
        else if (_lines[^1].Payee.Text.Length > 0 || _lines[^1].Amount.Text.Length > 0)
        {
            var i = _lines[^1].Account.SelectedIndex;
            AddLine(i < 0 ? null : _accounts[i].Id, null);
        }
    }

    /// Group amounts carry their sign; Bill and Income amounts are typed without one.
    void KindChanged()
    {
        if (_type.SelectedIndex < 0 || Kinds[_type.SelectedIndex] is var kind && kind == _kind) return;
        var old = _kind;
        _kind = Kinds[_type.SelectedIndex];
        if (old == "group" || _kind == "group")
            foreach (var l in _lines.ToList())
                if (l.KeptSplits is null && LedgerCoreMethods.ParseMoney(l.Amount.Text) is { } c)
                    l.Amount.Text = Format.Money(old == "bill" ? -Math.Abs(c) : Math.Abs(c));
        FitLines();
    }

    void Save(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true; // closed below only when it worked
        if (Input(out var problem) is not { } input) { ShowProblem(problem!); return; }
        try
        {
            if (_schedule is { } s) _file.EditSchedule(s.Id, input);
            else _file.CreateSchedule(input);
            Changed = true;
            args.Cancel = false;
        }
        catch (LedgerException e) { ShowProblem(e.Message); }
    }

    /// The core input, or null with `problem` saying what's wrong.
    ScheduleInput? Input(out string? problem)
    {
        var name = _name.Text.Trim();
        if (name.Length == 0) { problem = "Enter a name."; return null; }
        if (Format.ParseDate(_due.Text, DateOnly.FromDateTime(DateTime.Today)) is not { } due) { problem = "Enter the next due date as M/D/YYYY."; return null; }
        var lines = new List<ScheduleLine>();
        foreach (var l in _lines.Where(l => !l.IsBlank))
        {
            var payee = l.Payee.Text.Trim();
            if (l.Account.SelectedIndex < 0) { problem = "Choose an account for each line."; return null; }
            SplitInput[] splits;
            if (l.KeptSplits is { } kept) splits = kept;
            else
            {
                if (LedgerCoreMethods.ParseMoney(l.Amount.Text) is not { } cents || cents == 0)
                {
                    problem = $"Enter an amount for {(payee.Length == 0 ? "each line" : payee)}.";
                    return null;
                }
                // Bill amounts are payments and Income amounts deposits, whatever sign was typed; Group lines keep their sign.
                cents = _kind switch { "bill" => -Math.Abs(cents), "income" => Math.Abs(cents), _ => cents };
                if (_names.Parse(l.Category.Text, out problem) is not { } ids) return null;
                splits = [new SplitInput(ids.Category, ids.Transfer, cents, l.Was?.Splits[0].Memo ?? "")];
            }
            lines.Add(new ScheduleLine(_accounts[l.Account.SelectedIndex].Id, payee, l.Was?.ChkNo ?? "", l.Was?.Memo ?? "", splits));
        }
        if (lines.Count == 0) { problem = "Add at least one line."; return null; }
        problem = null;
        // anchor_day is the due date's day, so "the 31st" stays the last day in short months. An unchanged due date keeps
        // the saved one: a schedule on the 31st may be sitting on 2/28.
        var iso = Format.Iso(due);
        var anchor = _schedule is { } s && s.Input.NextDue == iso ? s.Input.AnchorDay : (uint)due.Day;
        return new ScheduleInput(name, _kind, Frequencies[_frequency.SelectedIndex], anchor, iso, _active.IsChecked == true, [.. lines]);
    }
}
