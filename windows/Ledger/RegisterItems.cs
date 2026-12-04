using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using uniffi.ledger_core;

namespace Ledger;

/// Register column widths (the same fixed columns as the Mac) and font size, scaled by View → Text Size.
/// Read once when a register is built; changing the text size rebuilds the register.
public static class Cols
{
    public static double Scale { get; private set; } = 1;
    public static double FontSize { get; private set; } = 14;
    public static void Use(TextSize size) => (FontSize, Scale) = size switch
    {
        TextSize.Small => (12d, 0.88),
        TextSize.Large => (17d, 1.2),
        _ => (14d, 1d),
    };
    static GridLength W(double px) => new(px * Scale);
    public static GridLength Date => W(116); // room for 12/31/2026 in a text box
    public static GridLength Chk => W(72); // room for a 5-digit number in a text box
    public static GridLength Amount => W(96);
    public static GridLength Deposit => W(120);
    public static GridLength Clr => W(36);
    public static GridLength Balance => W(108);
    public static GridLength Category => W(240);
    public static GridLength Short => W(56); // one short word: Paused, Income
    // Reconcile's two lists are side by side and have no text boxes, so these only fit the text: 12/31/2026, 12345, 1,234,567.89.
    public static GridLength TickDate => W(76);
    public static GridLength TickChk => W(44);
    public static GridLength TickAmount => W(80);
    /// The narrowest the main area can be. The register needs its fixed columns, 160 for Payee (Category and Split… share it),
    /// the gaps and the side padding; 850 leaves room for every page's toolbar.
    public static double MinWidth => Math.Max(850,
        new[] { Date, Chk, W(160), Amount, Clr, Deposit, Balance }.Sum(c => c.Value) + 6 * 8 + 2 * 16);
}

/// The register's seven columns, Date · Chk # · Payee · Payment · Clr · Deposit · Balance, for its rows, its headings and the
/// edit row: `local:RegisterColumns.On="True"` on a Grid.
public sealed partial class RegisterColumns : DependencyObject
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(RegisterColumns),
        new PropertyMetadata(false, (d, e) =>
        {
            if (d is not Grid g || e.NewValue is not true) return;
            foreach (var w in new[] { Cols.Date, Cols.Chk, new GridLength(1, GridUnitType.Star), Cols.Amount, Cols.Clr, Cols.Deposit, Cols.Balance })
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        }));
    public static bool GetOn(Grid g) => (bool)g.GetValue(OnProperty);
    public static void SetOn(Grid g, bool on) => g.SetValue(OnProperty, on);
}

static class Rows
{
    /// After a change: on the list, with the row that took a deleted one's place. Otherwise focus ends up in the search box,
    /// where Ctrl+Z undoes typing and not the change.
    internal static void Return(ListView list, int index)
    {
        if (list.SelectedItem is null && index >= 0 && list.Items.Count > 0) list.SelectedIndex = Math.Min(index, list.Items.Count - 1);
        list.UpdateLayout();
        if (list.SelectedItem is { } row) list.ScrollIntoView(row);
        list.Focus(FocusState.Programmatic);
    }

    /// Column headings over a list follow View → Text Size, like its rows.
    internal static void Headings(params Grid[] headings)
    {
        foreach (var h in headings)
            h.Loaded += (_, _) => { foreach (var t in h.Children.OfType<TextBlock>()) t.FontSize = Cols.FontSize; };
    }

    /// A row's parts for a screen reader, leaving out the empty ones.
    internal static string Spoken(params string[] parts) => string.Join(", ", parts.Where(p => p.Length > 0));

    /// Text size and stripes for each list's rows (with the RowList style). A list has no border, so its
    /// BorderBrush holds the stripe brush, and a theme change reaches it.
    /// Every change that moves rows gives the list a new ItemsSource, which prepares every row again.
    internal static void Setup(params ListView[] lists)
    {
        foreach (var list in lists)
        {
            list.ContainerContentChanging += (_, e) =>
            {
                if (e.InRecycleQueue) return;
                // ListViewItem sets its own font size, so View → Text Size is applied to each row container.
                e.ItemContainer.FontSize = Cols.FontSize;
                Stripe(list, e.ItemContainer, e.ItemIndex);
            };
            list.RegisterPropertyChangedCallback(Control.BorderBrushProperty, (_, _) =>
            {
                if (list.ItemsPanelRoot is not { } panel) return;
                foreach (var row in panel.Children.OfType<ListViewItem>()) Stripe(list, row, list.IndexFromContainer(row));
            });
            // The list's own clip lets a half-scrolled last row draw over the footer in a long register.
            list.Loaded += (_, _) => // Parent is null until then
            {
                var host = ElementCompositionPreview.GetElementVisual((UIElement)list.Parent);
                host.Clip ??= host.Compositor.CreateInsetClip();
            };
        }
    }

    /// On the row template's root (a Grid), because the stock ListViewItem never paints its own Background. The stripe is
    /// translucent and lies over the hover and selection fill, so both still show. An entry keeps its stripe while it is
    /// edited; the blank new row has none.
    static void Stripe(ListView list, SelectorItem row, int index)
    {
        if (row.ContentTemplateRoot is Panel p) p.Background = index % 2 == 1 && list.Items[index] is not EditItem { IsNew: true } ? list.BorderBrush : Clear;
    }

    static readonly Brush Clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent); // not null: the whole row takes clicks
}

/// A saved entry as plain text for the read-only two-line row. The text is made when the row is shown, so a long register
/// only formats the rows on screen (review step 32).
public sealed class ReadItem
{
    readonly RegisterLine _t;
    internal ReadItem(RegisterLine t) => _t = t;
    public long Id => _t.Id;
    public string Date => Format.Date(_t.Date);
    public string Chk => _t.ChkNo;
    public string Payee => _t.IsVoid ? $"VOID  {_t.Payee}" : _t.Payee;
    public string Payment => _t.AmountCents < 0 ? Format.Money(-_t.AmountCents) : "";
    public string Clr => _t.Cleared switch { Cleared.Cleared => "c", Cleared.Reconciled => "R", _ => "" };
    public string Deposit => _t.AmountCents > 0 ? Format.Money(_t.AmountCents) : "";
    public string Balance => Format.Money(_t.BalanceCents);
    public Style? BalanceStyle => _t.BalanceCents < 0 ? TextStyles.Negative : null;
    /// The category, "[Account]" for a transfer, or "--Split--".
    public string Category => _t.Category;
    public string Memo => _t.Memo;
    /// Reconciled entries are faded.
    public double Opacity => _t.Cleared == Cleared.Reconciled ? 0.6 : 1;
    /// What a screen reader says for the row (review step 39); otherwise it reads the class name.
    public override string ToString() => Rows.Spoken(Date, Chk.Length > 0 ? $"check {Chk}" : "", Payee,
        Payment.Length > 0 ? $"payment {Payment}" : $"deposit {Deposit}",
        _t.Cleared switch { Cleared.Cleared => "cleared", Cleared.Reconciled => "reconciled", _ => "" }, Category, Memo, $"balance {Balance}");
}

/// The one row being edited (or the blank new row at the bottom).
public sealed class EditItem(EditRow row, long id)
{
    public const long NewRow = -1;
    public EditRow Row { get; } = row;
    /// Where the row is shown now.
    internal ContentPresenter? Host { get; set; }
    public long Id { get; } = id;
    public bool IsNew => Id == NewRow;
    public override string ToString() => IsNew ? "New entry" : "Entry being edited";
    /// A line sets the new row apart from the entries above it.
    public Thickness TopLine => new(0, IsNew ? 1 : 0, 0, 0);
}

/// Category full names by id and transfer names ("[Savings]") by account id, and both back by lowercased name.
internal sealed class Names
{
    readonly Dictionary<long, string> _categories = [], _transfers = [];
    readonly Dictionary<string, long> _categoryIds = [], _transferIds = [];
    readonly List<string> _shown = [];

    internal Names(LedgerFile file)
    {
        foreach (var c in file.Categories("", CategoryFilter.All))
        {
            if (!c.Hidden) _shown.Add(c.FullName);
            if (c.Kind == "transfer") { _transfers[c.Id] = c.FullName; _transferIds[c.FullName.ToLowerInvariant()] = c.Id; }
            else { _categories[c.Id] = c.FullName; _categoryIds[c.FullName.ToLowerInvariant()] = c.Id; }
        }
    }

    internal string Category(long id) => _categories.GetValueOrDefault(id, "");

    /// A split line's name: "[Account]" for a transfer, else the category.
    internal string Of(long? categoryId, long? transferAccountId) =>
        transferAccountId is { } a ? _transfers.GetValueOrDefault(a, "[?]") : categoryId is { } c ? Category(c) : "";

    /// Category text as typed → (category, transfer account), or null with `problem` set.
    internal (long? Category, long? Transfer)? Parse(string text, out string? problem)
    {
        problem = null;
        var name = text.Trim();
        if (name.Length == 0) return (null, null);
        if (name.StartsWith('['))
        {
            if (_transferIds.TryGetValue(name.ToLowerInvariant(), out var a)) return (null, a);
            problem = $"There's no account named {name}.";
        }
        else
        {
            if (_categoryIds.TryGetValue(name.ToLowerInvariant(), out var c)) return (c, null);
            problem = $"There's no category named {name}.";
        }
        return null;
    }

    /// Everything to pick from without typing: categories, then transfers. Hidden categories and closed accounts are left out;
    /// they can still be typed. Without the given account's own transfer, or without any.
    internal List<string> All(long? accountId = null, bool transfers = true)
    {
        var own = accountId is { } a ? _transfers.GetValueOrDefault(a) : null;
        return [.. _shown.Where(n => n != own && (transfers || !n.StartsWith('['))).OrderBy(n => n.StartsWith('[')).ThenBy(n => n)];
    }

    /// Category box suggestions: categories and transfer names containing `q`, without the given account's own.
    internal List<string>? Suggest(string q, long? accountId = null) =>
        Typeahead.Suggest(_categories.Values.Concat(_transfers.Where(t => t.Key != accountId).Select(t => t.Value)), q);
}

public sealed partial class RowStyles : StyleSelector
{
    public Style? Read { get; set; }
    public Style? Edit { get; set; }
    protected override Style? SelectStyleCore(object item, DependencyObject container) => item is EditItem ? Edit : Read;
}

public sealed partial class RowTemplates : DataTemplateSelector
{
    public DataTemplate? Read { get; set; }
    public DataTemplate? Edit { get; set; }
    protected override DataTemplate? SelectTemplateCore(object item) => item is EditItem ? Edit : Read;
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
