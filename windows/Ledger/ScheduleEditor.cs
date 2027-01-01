using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using uniffi.ledger_core;

namespace Ledger;

/// Wireframe 9, like ScheduleEditor in mac/Ledger/Scheduled.swift. Bill and Income have one line; Group has several,
/// all entered together on the due date.
sealed partial class ScheduleEditor : Dialog
{
    static readonly string[] Kinds = ["bill", "income", "group"];
    static readonly Frequency[] Frequencies = [Frequency.Weekly, Frequency.Biweekly, Frequency.Monthly, Frequency.Quarterly, Frequency.Yearly];

    /// The column headings, and each field's name for a screen reader.
    static readonly string[] LineFields = ["Account", "Pay to/receive from", "Category", "Amount"];

    /// `Was` is the saved line, whose check number and memos (not shown here) are kept.
    sealed record Line(Grid Row, ComboBox Account, AutoSuggestBox Payee, AutoSuggestBox Category, TextBox Amount, ScheduleLine? Was);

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

    internal bool Saved { get; private set; }
    /// After Save: the entries it enters that were asked about here, so they aren't asked about again.
    internal ulong Confirmed { get; private set; }
    /// After Save: payees renamed on the schedule whose old name is still used, to ask about (W3-17).
    internal List<Entries.Rename> Renames { get; private set; } = [];
    internal bool Deleted { get; private set; }

    internal static string FrequencyName(Frequency f) => f == Frequency.Biweekly ? "Every 2 weeks" : f.ToString();

    internal ScheduleEditor(XamlRoot root, LedgerFile file, Schedule? schedule) : base(root, schedule is null ? "New Schedule" : "Edit Schedule", "Save")
    {
        _file = file;
        _schedule = schedule;
        _names = new Names(file);
        _payees = [.. file.Payees("").Select(p => p.Name)];
        _accounts = file.Accounts().Where(a => !a.Closed || schedule?.Input.Lines.Any(l => l.AccountId == a.Id) == true).ToArray();
        _kind = schedule?.Input.Kind ?? "bill";

        Resources["ContentDialogMaxWidth"] = 820d;
        PrimaryButtonClick += Save;
        SecondaryButtonClick += (_, args) => { if (_asked is { } a) Commit(a.Input, args); };
        // Cancel or Esc on the question goes back to the schedule, like Reconcile's question.
        Closing += (_, args) =>
        {
            if (_asked is null || args.Result != ContentDialogResult.None) return;
            args.Cancel = true;
            Back();
        };

        _name.Text = schedule?.Input.Name ?? "";
        _type.SelectedIndex = Array.IndexOf(Kinds, _kind);
        _frequency.SelectedIndex = Array.IndexOf(Frequencies, schedule?.Input.Frequency ?? Frequency.Monthly);
        _due.Text = schedule is null ? Format.Date(Format.Today) : Format.Date(schedule.Input.NextDue);
        _active.IsChecked = schedule?.Input.Active ?? true;
        foreach (var l in schedule?.Input.Lines ?? []) AddLine(l.AccountId, l);
        if (_lines.Count == 0) AddLine(null, null);
        FitLines();
        _type.SelectionChanged += (_, _) => KindChanged();

        var when = new Grid { ColumnSpacing = 8 };
        for (var i = 0; i < 2; i++) when.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var due = DateButton.Beside(_due);
        Grid.SetColumn(due, 1);
        foreach (var e in new UIElement[] { _frequency, due }) when.Children.Add(e);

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
        foreach (var e in new UIElement[] { _name, _type, when, lines, foot, Error }) panel.Children.Add(e);
        Content = panel;
        Opened += (_, _) => _name.Focus(FocusState.Keyboard);
    }

    /// Deletes at once, like Delete on the Scheduled page, which then shows the bar with Undo.
    Button DeleteButton(Schedule schedule)
    {
        var button = new Button { Content = "Delete Schedule", HorizontalAlignment = HorizontalAlignment.Right };
        button.Click += (_, _) =>
        {
            if (Deleted) return; // a double-click
            try { _file.DeleteSchedule(schedule.Id); }
            catch (LedgerException e) { Error.Text = e.Message; return; }
            Deleted = true;
            Hide();
        };
        return button;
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
        Typeahead.Add(payee, q => Typeahead.Suggest(_payees, q));
        var category = new AutoSuggestBox { UpdateTextOnSelect = true };
        CategoryArrow.Add(category, () => _names.All(account.SelectedIndex < 0 ? null : _accounts[account.SelectedIndex].Id));
        var amount = new TextBox { PlaceholderText = "0.00", TextAlignment = TextAlignment.Right }.Tidy();
        var row = Columns();
        var line = new Line(row, account, payee, category, amount, was);
        if (was is not null)
        {
            var total = was.Splits.Sum(s => s.AmountCents);
            amount.Text = Format.Money(Entries.Shown(_kind, total));
            if (was.Splits.Length != 1)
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

    /// The lines that count: Bill and Income have one; a Group has all of them.
    IEnumerable<Line> Shown => _kind == "group" ? _lines : _lines.Take(1);

    /// Bill and Income show exactly one line; Group always ends with a blank line to type into. A Group's other lines are only
    /// hidden while it is a Bill or Income, so clicking Group again brings them back.
    void FitLines()
    {
        if (_lines.Count == 0) return;
        for (var i = 1; i < _lines.Count; i++) _lines[i].Row.Visibility = _kind == "group" ? Visibility.Visible : Visibility.Collapsed;
        if (_kind == "group" && (_lines[^1].Payee.Text.Length > 0 || _lines[^1].Amount.Text.Length > 0))
        {
            var i = _lines[^1].Account.SelectedIndex;
            AddLine(i < 0 ? null : _accounts[i].Id, null);
        }
    }

    /// Group amounts carry their sign; Bill and Income amounts are typed without one.
    void KindChanged()
    {
        if (_type.SelectedIndex < 0) return;
        var kind = Kinds[_type.SelectedIndex];
        if (kind == _kind) return;
        // A Bill or Income saves only the first line, so a Group with more is asked about first, as on the Mac.
        var filled = _lines.Count(l => l.Payee.Text.Length > 0 || l.Amount.Text.Length > 0);
        if (kind != "group" && filled > 1 && !_oneLine)
        {
            AskOneLine(kind, filled);
            return;
        }
        _oneLine = false;
        var old = _kind;
        _kind = kind;
        // Only the first line is shown in a Bill or Income; the hidden ones keep their Group signs.
        if (_lines[0] is { Was.Splits.Length: 1 } or { Was: null } && LedgerCoreMethods.ParseMoney(_lines[0].Amount.Text) is { } c
            && Entries.KindChanged(old, _kind, c) is { } shown)
            _lines[0].Amount.Text = Format.Money(shown);
        FitLines();
    }

    /// Set by Keep First Line, for the one change of Type that follows it.
    bool _oneLine;

    /// "Keep only the first line?" beside Type, with Keep First Line and Cancel, as on the Mac. Anything but Keep First Line
    /// leaves the schedule a Group. The other lines are only hidden until Save, so Group brings them back.
    void AskOneLine(string kind, int filled)
    {
        var flyout = new Flyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom };
        var keep = new Button { Content = "Keep First Line" };
        var cancel = new Button { Content = "Cancel" };
        // Type shows the new choice while the question is up, and goes back to Group unless Keep First Line is pressed.
        var kept = false;
        keep.Click += (_, _) =>
        {
            kept = _oneLine = true;
            flyout.Hide();
            KindChanged();
        };
        cancel.Click += (_, _) => flyout.Hide();
        flyout.Closed += (_, _) => { if (!kept) _type.SelectedIndex = Array.IndexOf(Kinds, _kind); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(keep);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Spacing = 12, MaxWidth = 320 };
        panel.Children.Add(new TextBlock { Text = "Keep only the first line?", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = $"{(kind == "bill" ? "A bill" : "Income")} has one line. The other {filled - 1} in this group {(filled == 2 ? "is" : "are")} removed.",
        });
        panel.Children.Add(buttons);
        flyout.Content = panel;
        flyout.Opened += (_, _) => cancel.Focus(FocusState.Keyboard);
        // Shown a moment later: Type changes while the keyboard is moving to the new choice, and a flyout can't open then.
        DispatcherQueue.TryEnqueue(() => flyout.ShowAt(_type));
    }

    /// The question in place of the schedule, and what it would save; the schedule's own title and content come back on Cancel.
    (ScheduleInput Input, ScheduleInput Resumed, object Title, object Content)? _asked;

    void Save(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // On the question, the main button is Resume From Today.
        if (_asked is { } a) { Commit(a.Resumed, args); return; }
        args.Cancel = true;
        if (Input(out var problem) is not { } input) { Error.Text = problem!; return; }
        // Resuming a paused schedule, or a next due date long ago, would enter several entries in one go: ask first
        // (Chris, 2026-12-04). Entering at launch doesn't ask.
        var today = Format.Iso(Format.Today);
        if (Entries.MissedEntries(input, today) is { } count)
        {
            Ask(input, input with { NextDue = LedgerCoreMethods.ScheduleDueFrom(input, today) }, count);
            return;
        }
        Commit(input, args);
    }

    /// "Enter N missed entries?" with Resume From Today (the default), Enter All N and Cancel, as on the Mac.
    void Ask(ScheduleInput input, ScheduleInput resumed, ulong count)
    {
        _asked = (input, resumed, Title, Content);
        var q = CatchUp(input, resumed, count);
        Title = q.Title;
        Content = new TextBlock { Width = 700, TextWrapping = TextWrapping.Wrap, Text = q.Text };
        PrimaryButtonText = "Resume From Today";
        SecondaryButtonText = q.All;
        if (GetTemplateChild("PrimaryButton") is Button b) b.Focus(FocusState.Keyboard);
    }

    /// The question's title, text and Enter All button; also asked by Resume on the Scheduled page.
    internal static (string Title, string Text, string All) CatchUp(ScheduleInput input, ScheduleInput resumed, ulong count) => (
        $"Enter {Format.Count((long)count, "missed entry", "missed entries")}?",
        $"This schedule was due on {Format.Date(input.NextDue)} and hasn't been entered since. Resume From Today skips the missed entries; the next one is {Format.Date(resumed.NextDue)}.",
        $"Enter All {Format.Count((long)count, "", "").Trim()}");

    void Back()
    {
        if (_asked is not { } a) return;
        _asked = null;
        (Title, Content, PrimaryButtonText, SecondaryButtonText) = (a.Title, a.Content, "Save", "");
        _due.Focus(FocusState.Keyboard);
    }

    /// Saves and closes, or shows what went wrong back on the schedule.
    void Commit(ScheduleInput input, ContentDialogButtonClickEventArgs args)
    {
        try
        {
            if (_schedule is { } s) _file.EditSchedule(s.Id, input);
            else _file.CreateSchedule(input);
            Saved = true;
            Confirmed = Entries.MissedEntries(input, Format.Iso(Format.Today)) ?? 0;
            Renames = Entries.Renamed(_schedule?.Input, input, _file.Payees(""));
            args.Cancel = false;
        }
        catch (LedgerException e)
        {
            args.Cancel = true;
            Back();
            Error.Text = e.Message;
        }
    }

    /// The core input, or null with `problem` saying what's wrong.
    ScheduleInput? Input(out string? problem) =>
        Entries.Schedule(_name.Text, _kind, Frequencies[_frequency.SelectedIndex], _due.Text, _active.IsChecked == true,
            Shown.Select(l => new Entries.ScheduleTyped(l.Account.SelectedIndex < 0 ? null : _accounts[l.Account.SelectedIndex].Id,
                l.Payee.Text, l.Category.Text, l.Amount.Text, l.Was)),
            _schedule?.Input, _names, Format.Today, out problem);
}
