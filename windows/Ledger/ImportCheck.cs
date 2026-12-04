using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using uniffi.ledger_core;

namespace Ledger;

/// Wireframe 14, like ImportCheckView in mac/Ledger/Backup.swift, in two steps in one dialog (Chris, 2026-12-04). Step 1: the
/// user types each ending balance from Quicken's Account List; Continue only works when every account matches to the cent.
/// Step 2: which accounts are closed, as a QIF export doesn't say. Back returns to step 1. It can be shown again and keeps
/// what was typed and ticked.
sealed partial class ImportCheckDialog : Dialog
{
    readonly List<(AccountReport Account, TextBox Typed, TextBlock Result)> _rows = [];
    readonly List<CheckBox> _closed = [];
    readonly TextBlock _count = new() { Style = TextStyles.Secondary };
    FrameworkElement _balances = null!, _closedPage = null!;
    bool _second;

    internal bool AnythingTyped => _rows.Any(r => r.Typed.Text.Trim().Length > 0);

    /// The accounts ticked as closed in step 2.
    internal long[] ClosedAccounts => [.. _closed.Where(b => b.IsChecked == true).Select(b => (long)b.Tag)];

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
        if (report.SkippedAccounts.Length > 0)
            Add(new TextBlock
            {
                Text = "Not imported: " + string.Join(", ", report.SkippedAccounts.Select(s => $"{s.Name} ({s.QifType})")),
                Style = TextStyles.Secondary,
                TextWrapping = TextWrapping.Wrap,
            }, 2);
        Add(_count, 3);
        _balances = panel;
        _closedPage = ClosedPage(report);
        PrimaryButtonClick += (_, e) => { if (!_second) { e.Cancel = true; Step(second: true); } };
        SecondaryButtonClick += (_, e) => { e.Cancel = true; Step(second: false); };
        Opened += (_, _) => Focus();
        Step(second: false);
    }

    /// Each step has its own title and buttons; the first balance field (or the first account) has focus.
    void Step(bool second)
    {
        _second = second;
        Title = StepTitle(second ? "Which accounts are closed?" : "Check your balances", second ? 2 : 1);
        Content = second ? _closedPage : _balances;
        PrimaryButtonText = second ? "Done" : "Continue";
        SecondaryButtonText = second ? "Back" : "";
        if (second) IsPrimaryButtonEnabled = true;
        else Check();
        if (IsLoaded) DispatcherQueue.TryEnqueue(Focus);
    }

    void Focus()
    {
        Control? first = _second ? _closed.FirstOrDefault() : _rows.FirstOrDefault().Typed;
        first?.Focus(FocusState.Programmatic);
    }

    static StackPanel StepTitle(string title, int step) => new()
    {
        Children =
        {
            new TextBlock { Text = $"Step {step} of 2", Style = TextStyles.SecondaryCaption },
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

    void Check()
    {
        var matched = 0;
        foreach (var (a, typed, result) in _rows)
        {
            var off = LedgerCoreMethods.ParseMoney(typed.Text) is { } cents ? a.EndingBalanceCents - cents : (long?)null;
            if (off == 0) matched++;
            result.Text = typed.Text.Trim().Length == 0 ? "" : off switch { null => "Not an amount", 0 => "Match", { } d => $"Off {Format.Money(Math.Abs(d))}" };
            result.Style = off == 0 ? null : TextStyles.Negative;
        }
        _count.Text = $"{matched} of {_rows.Count} match";
        if (!_second) IsPrimaryButtonEnabled = matched == _rows.Count;
    }
}
