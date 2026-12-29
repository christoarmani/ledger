using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ledger;

/// The calendar button beside each date box (Dad, 2026-12-15): it picks a date into the box, and typing still works.
/// Settings > Show calendar buttons turns them off; the register and each dialog read it when they're built.
static class DateButton
{
    /// The button's width and its gap to the box: what a date column gives up or grows by.
    internal const double Width = 32, Gap = 4;

    internal static bool On => App.Current!.Prefs.CalendarButtons;

    /// Out of the tab order, so Tab still steps through the fields as before.
    internal static Button For(TextBox box)
    {
        var flyout = new Flyout();
        var button = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 14 },
            Width = Width,
            MinWidth = 0,
            Padding = new Thickness(0),
            IsTabStop = false,
            Flyout = flyout,
        };
        AutomationProperties.SetName(button, "Choose a date");
        ToolTipService.SetToolTip(button, "Choose a date");

        // Made when the button is first clicked: a calendar that has never been on screen is never freed, and through the box it
        // kept the whole register, one for every page visited and every search (PC check, B2).
        CalendarView? calendar = null;
        var filling = false;
        flyout.Opening += (_, _) =>
        {
            if (calendar is null) flyout.Content = calendar = Calendar();
            // Opens on the box's date, or today's month when the box has none.
            filling = true;
            calendar.SelectedDates.Clear();
            var date = Format.ParseDate(box.Text, Format.Today) ?? Format.Today;
            var shown = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue));
            if (box.Text.Trim().Length > 0) calendar.SelectedDates.Add(shown);
            calendar.SetDisplayDate(shown);
            filling = false;
        };
        return button;

        CalendarView Calendar()
        {
            var made = new CalendarView { SelectionMode = CalendarViewSelectionMode.Single };
            made.SelectedDatesChanged += (_, e) =>
            {
                if (filling || e.AddedDates.Count == 0) return;
                box.Text = Format.Date(DateOnly.FromDateTime(e.AddedDates[0].Date));
                flyout.Hide();
                box.Focus(FocusState.Programmatic);
                box.SelectionStart = box.Text.Length;
            };
            return made;
        }
    }

    /// A dialog's date box with its button on the right, or the box alone with the setting off.
    internal static FrameworkElement Beside(TextBox box)
    {
        if (!On) return box;
        var grid = new Grid { ColumnSpacing = Gap };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var button = For(box);
        button.VerticalAlignment = VerticalAlignment.Bottom; // level with the box, under its header
        button.Height = 32;
        Grid.SetColumn(button, 1);
        grid.Children.Add(box);
        grid.Children.Add(button);
        return grid;
    }
}
