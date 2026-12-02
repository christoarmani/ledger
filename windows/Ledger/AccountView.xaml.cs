using LedgerKit;
using Microsoft.UI.Xaml.Controls;
using uniffi.ledger_core;

namespace Ledger;

/// One account's main area: toolbar, register (step 2) and ending balance.
public sealed partial class AccountView : UserControl
{
    public long AccountId { get; }

    internal AccountView(Account account, long endingCents)
    {
        InitializeComponent();
        AccountId = account.Id;
        NameText.Text = account.Name;
        BalanceText.Text = Format.Money(endingCents);
    }
}
