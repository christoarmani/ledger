using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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
    // Room for 12/31/2026 in a text box, and the calendar button beside it when Settings shows one.
    public static GridLength Date => new(116 * Scale + (DateButton.On ? DateButton.Width + DateButton.Gap : 0)); // the button doesn't scale
    public static GridLength Chk => W(72); // room for a 5-digit number in a text box
    /// Chk # shows only in Spending accounts (checking and cash). The register sets this for its account before it builds its
    /// heading, rows, edit row and reconcile lists; one register is on screen at a time.
    public static bool ShowChk { get; set; } = true;
    public static Visibility ChkVisibility => ShowChk ? Visibility.Visible : Visibility.Collapsed;
    /// Dates are right-aligned (Chris, 2026-12-16), ending where the entry row's date box ends, which keeps a gap before Chk #.
    public static Thickness DateText => new(0, 0, ShowChk ? 11 : 3, 0);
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
    // Import Statement: "Already in register", its longest status, and a payee box.
    public static GridLength ImportStatus => W(122);
    public static GridLength ImportPayee => W(190);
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
            // Without Chk # its column is empty, and Date gives up one 8 px gap so Payee doesn't move right.
            var (date, chk) = Cols.ShowChk ? (Cols.Date, Cols.Chk) : (new GridLength(Cols.Date.Value - 8), new GridLength(0));
            foreach (var w in new[] { date, chk, new GridLength(1, GridUnitType.Star), Cols.Amount, Cols.Clr, Cols.Deposit, Cols.Balance })
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        }));
    public static bool GetOn(Grid g) => (bool)g.GetValue(OnProperty);
    public static void SetOn(Grid g, bool on) => g.SetValue(OnProperty, on);
}
