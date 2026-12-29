using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using uniffi.ledger_core;

namespace Ledger;

/// A saved entry as plain text for the read-only two-line row. The text is made when the row is shown, so a long register
/// only formats the rows on screen (review step 32).
public sealed class ReadItem
{
    readonly RegisterLine _t;
    readonly AmountNames _names;
    internal ReadItem(RegisterLine t, AmountNames names) => (_t, _names) = (t, names);
    public long Id => _t.Id;
    public string Date => Format.Date(_t.Date);
    public string Chk => _t.ChkNo;
    public string Payee => _t.IsVoid ? $"VOID  {_t.Payee}" : _t.Payee;
    public string Payment => Format.Columns(_t.AmountCents).Payment;
    public string Clr => Rows.ClrMark(_t.Cleared).Text;
    public Style? ClrStyle => Rows.ClrMark(_t.Cleared).Style;
    public string Deposit => Format.Columns(_t.AmountCents).Deposit;
    /// Settings > Show deposits in green; a reconciled row's green is faded with the rest of it.
    public Style? DepositStyle => App.Current!.Prefs.GreenDeposits ? TextStyles.Deposit : null;
    public string Balance => Format.Money(_t.BalanceCents);
    public Style? BalanceStyle => _t.BalanceCents < 0 ? TextStyles.Negative : null;
    /// The category, "[Account]" for a transfer, or "--Split--".
    public string Category => _t.Category;
    public string Memo => _t.Memo;
    /// Reconciled entries are faded.
    public double Opacity => _t.Cleared == Cleared.Reconciled ? 0.6 : 1;
    /// What a screen reader says for the row (review step 39); otherwise it reads the class name.
    public override string ToString() => Rows.Spoken(Date, Chk.Length > 0 ? $"check {Chk}" : "", Payee,
        Payment.Length > 0 ? $"{_names.Out.ToLowerInvariant()} {Payment}" : $"{_names.In.ToLowerInvariant()} {Deposit}",
        _t.Cleared switch { Cleared.Cleared => "cleared", Cleared.Reconciled => "reconciled", _ => "" }, Category, Memo, $"balance {Balance}");
}

/// The one row being edited (or the blank new row at the bottom).
public sealed class EditItem(EditRow row, long id)
{
    public const long NewRow = -1;
    public EditRow Row { get; private set; } = row;
    /// Call once it is out of the list. The list never lets go of an item taken out of it, and through the row this one kept the
    /// whole register, about 20 MB for each account left after opening an entry there. Row is gone after this.
    internal void Drop() => Row = null!;
    /// Where the row is shown now.
    internal ContentPresenter? Host { get; set; }
    public long Id { get; } = id;
    public bool IsNew => Id == NewRow;
    public override string ToString() => IsNew ? "New entry" : "Entry being edited";
    /// A line sets the new row apart from the entries above it.
    public Thickness TopLine => new(0, IsNew ? 1 : 0, 0, 0);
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
