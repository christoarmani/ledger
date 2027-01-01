using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using uniffi.ledger_core;

namespace Ledger;

/// Wireframe 14, like ImportCheckView in mac/Ledger/Backup.swift, in two steps in one dialog (Chris, 2026-12-04). Step 1: the
/// user types each ending balance from Quicken's Account List; Continue only works when every account matches to the cent.
/// Step 2: which accounts are closed, as a QIF export doesn't say. Step 3: each account's group, which sets the sidebar's
/// order as Move Accounts does (Dad, 2026-12-15). Back returns a step. It can be shown again and keeps what was typed and ticked.
sealed partial class ImportCheckDialog : Dialog
{
    readonly List<(AccountReport Account, TextBox Typed, TextBlock Result)> _rows = [];
    readonly List<CheckBox> _closed = [];
    readonly List<(long Id, string Kind, ComboBox Box)> _kinds = [];
    readonly TextBlock _count = new() { Style = TextStyles.Secondary };
    FrameworkElement _balances = null!, _closedPage = null!, _groupsPage = null!;
    int _step;

    internal bool AnythingTyped => _rows.Any(r => r.Typed.Text.Trim().Length > 0);

    /// The accounts ticked as closed in step 2.
    internal long[] ClosedAccounts => [.. _closed.Where(b => b.IsChecked == true).Select(b => (long)b.Tag)];

    /// The accounts whose group was changed in step 3, by new group.
    internal IEnumerable<(AccountKind Kind, long[] Ids)> Regrouped =>
        _kinds.Where(k => MainWindow.AccountTypes[k.Box.SelectedIndex].Kind.ToString().ToLowerInvariant() != k.Kind)
              .GroupBy(k => MainWindow.AccountTypes[k.Box.SelectedIndex].Kind, k => k.Id)
              .Select(g => (g.Key, g.ToArray()));

    internal ImportCheckDialog(XamlRoot root, ImportReport report) : base(root, "", "Continue")
    {
        Resources["ContentDialogMaxWidth"] = 760d;

        // The scroll bar lies over the right edge, so the table keeps clear of it.
        var table = new Grid { ColumnSpacing = 16, RowSpacing = 4, Padding = new Thickness(0, 0, 16, 0) };
        table.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var w in new[] { GridLength.Auto, new GridLength(144), new GridLength(136) }) table.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        void Put(FrameworkElement e, int column)
        {
            Grid.SetRow(e, table.RowDefinitions.Count - 1);
            Grid.SetColumn(e, column);
            table.Children.Add(e);
        }
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Put(new TextBlock { Text = "Account", Style = TextStyles.SecondaryCaption }, 0);
        Put(new TextBlock { Text = "Imported", Style = TextStyles.SecondaryCaption, HorizontalAlignment = HorizontalAlignment.Right }, 1);
        Put(new TextBlock { Text = "Quicken says", Style = TextStyles.SecondaryCaption, HorizontalAlignment = HorizontalAlignment.Right }, 2);
        // Placeholders weren't in the export, so Quicken's balance can't match them.
        foreach (var a in report.Accounts.Where(a => !a.Placeholder))
        {
            var typed = new TextBox { TextAlignment = TextAlignment.Right };
            AutomationProperties.SetName(typed, $"Quicken's balance for {a.Name}");
            var result = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            typed.TextChanged += (_, _) => Check();
            // "0" becomes "0.00" when you leave the field, as Quicken shows it (like the Mac).
            typed.Tidy();
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Put(new TextBlock { Text = a.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }, 0);
            Put(new TextBlock { Text = Format.Money(a.EndingBalanceCents), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center }, 1);
            Put(typed, 2);
            Put(result, 3);
            _rows.Add((a, typed, result));
        }

        var panel = new Grid { RowSpacing = 12, Width = 640 };
        foreach (var h in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) panel.RowDefinitions.Add(new RowDefinition { Height = h });
        void Add(FrameworkElement e, int row) { Grid.SetRow(e, row); panel.Children.Add(e); }
        Add(new TextBlock
        {
            Text = $"Type each ending balance from Quicken's Account List. {Format.Count(report.MemorizedPayees, "payee", "payees")} and {Format.Count(report.Categories, "category", "categories")} were imported.",
            TextWrapping = TextWrapping.Wrap,
        }, 0);
        Add(new ScrollViewer { Content = table, MaxHeight = 400 }, 1);
        var notes = new StackPanel { Spacing = 12 };
        // Shut at first: most are harmless, but an amount that couldn't be read came in as 0.00 (W6-13).
        if (report.Warnings.Length > 0)
            notes.Children.Add(new Expander
            {
                Header = $"{Format.Count(report.Warnings.Length, "line", "lines")} in the file to check",
                Content = new ScrollViewer
                {
                    Content = new TextBlock { Text = string.Join("\n", report.Warnings), Style = TextStyles.Secondary, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                    MaxHeight = 100,
                    Padding = new Thickness(0, 0, 16, 0),
                },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            });
        if (report.SkippedAccounts.Length > 0)
            notes.Children.Add(new TextBlock
            {
                Text = "Not imported: " + string.Join(", ", report.SkippedAccounts.Select(s => $"{s.Name} ({s.QifType})")),
                Style = TextStyles.Secondary,
                TextWrapping = TextWrapping.Wrap,
            });
        Add(notes, 2);
        Add(_count, 3);
        _balances = panel;
        _closedPage = ClosedPage(report);
        _groupsPage = GroupsPage(report);
        PrimaryButtonClick += (_, e) => { if (_step < 3) { e.Cancel = true; Step(_step + 1); } };
        SecondaryButtonClick += (_, e) => { e.Cancel = true; Step(_step - 1); };
        Opened += (_, _) => Focus();
        Step(1);
    }

    /// Each step has its own title and buttons; the first balance field (or the first account) has focus.
    void Step(int step)
    {
        _step = step;
        Title = StepTitle(step switch { 1 => "Check your balances", 2 => "Which accounts are closed?", _ => "Which group is each account in?" }, step);
        Content = step switch { 1 => _balances, 2 => _closedPage, _ => _groupsPage };
        PrimaryButtonText = step == 3 ? "Done" : "Continue";
        SecondaryButtonText = step == 1 ? "" : "Back";
        if (step == 1) Check();
        else IsPrimaryButtonEnabled = true;
        if (IsLoaded) DispatcherQueue.TryEnqueue(Focus);
    }

    void Focus()
    {
        Control? first = _step switch { 1 => _rows.FirstOrDefault().Typed, 2 => _closed.FirstOrDefault(), _ => _kinds.FirstOrDefault().Box };
        first?.Focus(FocusState.Programmatic);
    }

    static StackPanel StepTitle(string title, int step) => new()
    {
        Children =
        {
            new TextBlock { Text = $"Step {step} of 3", Style = TextStyles.SecondaryCaption },
            new TextBlock { Text = title },
        },
    };

    /// One line per account, the balance on the right.
    FrameworkElement ClosedPage(ImportReport report)
    {
        var list = new StackPanel();
        foreach (var a in report.Accounts.Where(a => !a.Placeholder))
        {
            var line = new Grid { ColumnSpacing = 16 };
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Children.Add(new TextBlock { Text = a.Name, TextTrimming = TextTrimming.CharacterEllipsis });
            var amount = new TextBlock { Text = Format.Money(a.EndingBalanceCents) };
            Grid.SetColumn(amount, 1);
            line.Children.Add(amount);
            var box = new CheckBox { Content = line, Tag = a.Id, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(box, $"{a.Name}, {Format.Money(a.EndingBalanceCents)}");
            _closed.Add(box);
            list.Children.Add(box);
        }
        var panel = new StackPanel { Spacing = 12, Width = 640 };
        panel.Children.Add(new TextBlock
        {
            Text = "Quicken's export doesn't say. Closed accounts keep their entries but leave the sidebar. You can also do this later by right-clicking an account.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 400, Padding = new Thickness(0, 0, 16, 0) });
        return panel;
    }

    /// One line per account with its group. The sidebar lists Checking, then Cash, Savings and Credit Card, as Move Accounts does.
    FrameworkElement GroupsPage(ImportReport report)
    {
        var list = new StackPanel { Spacing = 4 };
        foreach (var a in report.Accounts.Where(a => !a.Placeholder))
        {
            var line = new Grid { ColumnSpacing = 16 };
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            line.Children.Add(new TextBlock { Text = a.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var box = new ComboBox
            {
                ItemsSource = MainWindow.AccountTypes.Select(t => t.Text).ToList(),
                SelectedIndex = Math.Max(0, Array.FindIndex(MainWindow.AccountTypes, t => t.Kind.ToString().ToLowerInvariant() == a.Kind)),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetName(box, $"{a.Name} group");
            Grid.SetColumn(box, 1);
            line.Children.Add(box);
            _kinds.Add((a.Id, a.Kind, box));
            list.Children.Add(line);
        }
        var panel = new StackPanel { Spacing = 12, Width = 640 };
        panel.Children.Add(new TextBlock
        {
            Text = "The sidebar lists Checking first, then Cash, Savings and Credit Card. Drag an account in the sidebar to change its place in a group. You can also do this later with Move Accounts.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 400, Padding = new Thickness(0, 0, 16, 0) });
        return panel;
    }

    void Check()
    {
        var matched = 0;
        foreach (var (a, typed, result) in _rows)
        {
            var cents = LedgerCoreMethods.ParseMoney(typed.Text);
            // Quicken's Account List can show the balance without future-dated entries, so today's balance matches too.
            var today = cents is not null && cents == a.BalanceTodayCents && cents != a.EndingBalanceCents;
            var off = today ? 0 : a.EndingBalanceCents - cents;
            if (off == 0) matched++;
            result.Text = typed.Text.Trim().Length == 0 ? "" : off switch { null => "Not an amount", 0 => today ? "Match today" : "Match", { } d => $"Off {Format.Money(Math.Abs(d))}" };
            result.Style = off == 0 ? null : TextStyles.Negative;
        }
        _count.Text = $"{matched} of {_rows.Count} match";
        if (_step == 1) IsPrimaryButtonEnabled = matched == _rows.Count;
    }
}
