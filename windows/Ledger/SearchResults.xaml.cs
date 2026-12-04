using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using uniffi.ledger_core;
using Windows.System;

namespace Ledger;

public sealed class HitItem
{
    public long Id { get; init; }
    public long AccountId { get; init; }
    public string Date { get; init; } = "";
    public string Account { get; init; } = "";
    public string Chk { get; init; } = "";
    public string Payee { get; init; } = "";
    public string Memo { get; init; } = "";
    public string Amount { get; init; } = "";
    public override string ToString() => Rows.Spoken(Date, Account, Chk.Length > 0 ? $"check {Chk}" : "", Payee, Memo, Amount);
}

/// Wireframe 12, like mac/Ledger/SearchResults.swift: entries found in every account, shown in place of the register.
public sealed partial class SearchResults : UserControl
{
    /// Double-click or Enter: shows the entry (account, entry) in its register.
    internal Action<long, long>? GoTo { get; set; }

    public SearchResults()
    {
        InitializeComponent();
        Rows.Setup(List);
        Rows.Headings(Header);
    }

    internal void Search(LedgerFile file, string query)
    {
        try
        {
            var hits = file.Search(query, null);
            List.ItemsSource = hits.Select(h => new HitItem
            {
                Id = h.Txn.Id,
                AccountId = h.Txn.AccountId,
                Date = Format.Date(h.Txn.Date),
                Account = h.AccountName,
                Chk = h.Txn.ChkNo,
                Payee = h.Txn.IsVoid ? $"VOID  {h.Txn.Payee}" : h.Txn.Payee,
                Memo = h.Txn.Memo,
                Amount = Format.Money(h.Txn.AmountCents),
            }).ToList();
            // The core stops at 1000, newest first.
            CountText.Text = hits.Length switch { 0 => "Nothing found", >= 1000 => "Newest 1,000 shown", var n => $"{n} found" };
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, "Couldn't search", e); }
    }

    void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is HitItem h) GoTo?.Invoke(h.AccountId, h.Id);
    }

    void List_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || e.OriginalSource is not ListViewItem { Content: HitItem h }) return;
        e.Handled = true;
        GoTo?.Invoke(h.AccountId, h.Id);
    }
}
