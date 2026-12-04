using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using uniffi.ledger_core;

namespace Ledger;

/// Wireframe 14, like ImportCheckView in mac/Ledger/Backup.swift: the user types each ending balance from Quicken's Account
/// List. Done only works when every account matches to the cent. It can be shown again and keeps what was typed.
sealed partial class ImportCheckDialog : Dialog
{
    readonly List<(AccountReport Account, TextBox Typed, TextBlock Result)> _rows = [];
    readonly TextBlock _count = new() { Style = TextStyles.Secondary };

    internal bool AnythingTyped => _rows.Any(r => r.Typed.Text.Trim().Length > 0);

    internal ImportCheckDialog(XamlRoot root, ImportReport report) : base(root, "Check your balances", "Done")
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
            typed.LostFocus += (_, _) => { if (LedgerCoreMethods.ParseMoney(typed.Text) is { } c) typed.Text = Format.Money(c); };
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
        Content = panel;
        Check();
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
        IsPrimaryButtonEnabled = matched == _rows.Count;
    }
}
