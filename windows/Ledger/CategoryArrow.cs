using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.System;
using Windows.UI.Core;

namespace Ledger;

/// The down arrow in a category box, which lists everything there is to pick (Chris, 2026-12-02). The list has its own flyout;
/// the box's suggestion list stays for typing.
static class CategoryArrow
{
    /// `all` is read each time the list opens. `picked` runs after a name is picked from the list: the box's own TextChanged
    /// calls that a programmatic change, not one made by hand.
    internal static void Add(AutoSuggestBox box, Func<List<string>> all, Action? picked = null)
    {
        box.QueryIcon = new FontIcon { Glyph = "\uE70D", FontSize = 12 };
        box.QuerySubmitted += (_, e) =>
        {
            // Enter comes here too, and it isn't a request for the list.
            var enter = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Enter).HasFlag(CoreVirtualKeyStates.Down);
            if (e.ChosenSuggestion is null && !enter) Open(box, all(), picked);
        };
    }

    static void Open(AutoSuggestBox box, List<string> all, Action? picked)
    {
        // The register's box can be narrower than its names.
        var list = new ListView { ItemsSource = all, SelectedItem = all.Find(n => n == box.Text), IsItemClickEnabled = true, Width = Math.Max(240, box.ActualWidth), MaxHeight = 300 };
        // The spacing of a ComboBox's list: the highlight is 5 px in from the sides and 6 px from the top and bottom, and rows are 37 px. A ListView's own is 4, 2 and 40.
        list.Padding = new Thickness(1, 4, 1, 4);
        var row = new Style(typeof(ListViewItem)) { BasedOn = (Style)Application.Current.Resources["DefaultListViewItemStyle"] };
        row.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(15, 7, 11, 9)));
        row.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 37d));
        list.ItemContainerStyle = row;
        // Based on the stock style, which has the rounded corners.
        var flush = new Style(typeof(FlyoutPresenter)) { BasedOn = (Style)Application.Current.Resources["DefaultFlyoutPresenterStyle"] };
        flush.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        var flyout = new Flyout { Content = list, FlyoutPresenterStyle = flush, Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        list.ItemClick += (_, e) => { box.Text = (string)e.ClickedItem; picked?.Invoke(); flyout.Hide(); };
        list.Loaded += (_, _) => { if (list.SelectedItem is { } now) list.ScrollIntoView(now); };
        flyout.Closed += (_, _) => box.Focus(FocusState.Programmatic); // Tab goes on from here
        flyout.ShowAt(box);
    }
}
