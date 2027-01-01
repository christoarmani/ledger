using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace Ledger;

static class Rows
{
    /// The Clr menu, for a saved row and the row being edited alike: Uncleared / Cleared / Reconciled with a check on
    /// `current`. Leaving Reconciled is asked about by `pick` on a saved row, and by Save on the row being edited.
    internal static MenuFlyout ClrMenu(uniffi.ledger_core.Cleared current, Action<uniffi.ledger_core.Cleared> pick)
    {
        var menu = new MenuFlyout();
        foreach (var (text, state) in new[] { ("Uncleared", uniffi.ledger_core.Cleared.None), ("Cleared", uniffi.ledger_core.Cleared.Cleared), ("Reconciled", uniffi.ledger_core.Cleared.Reconciled) })
        {
            var choice = new ToggleMenuFlyoutItem { Text = text, IsChecked = state == current };
            choice.Click += (_, _) => pick(state);
            menu.Items.Add(choice);
        }
        return menu;
    }

    /// What the Clr column shows: an outlined check for Cleared and a filled one for Reconciled, green with Show deposits in
    /// green (like the Mac's marks, Chris 2026-12-04). Always icons: the c and R letters setting is gone (2026-12-15).
    internal static (string Text, Style? Style) ClrMark(uniffi.ledger_core.Cleared state)
    {
        var prefs = App.Current!.Prefs;
        return state switch
        {
            uniffi.ledger_core.Cleared.Cleared => ("", TextStyles.ClrIcon),
            uniffi.ledger_core.Cleared.Reconciled => ("", prefs.GreenDeposits ? TextStyles.ClrIconGreen : TextStyles.ClrIcon),
            _ => ("", null),
        };
    }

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
    /// Every change that moves rows gives the list a new ItemsSource, which prepares every row again, or calls Restripe.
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
            list.RegisterPropertyChangedCallback(Control.BorderBrushProperty, (_, _) => Restripe(list));
            // The list's own clip lets a half-scrolled last row draw over the footer in a long register.
            list.Loaded += (_, _) => // Parent is null until then
            {
                var host = ElementCompositionPreview.GetElementVisual((UIElement)list.Parent);
                host.Clip ??= host.Compositor.CreateInsetClip();
            };
        }
    }

    /// After a theme change, or rows that came or went in place.
    internal static void Restripe(ListView list)
    {
        if (list.ItemsPanelRoot is not { } panel) return;
        list.UpdateLayout();
        foreach (var row in panel.Children.OfType<ListViewItem>())
            if (list.IndexFromContainer(row) is >= 0 and var index) Stripe(list, row, index);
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
