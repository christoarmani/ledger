using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using uniffi.ledger_core;
using Windows.System;

namespace Ledger;

public sealed class PayeeItem
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Amount { get; init; } = "";
    public string Category { get; init; } = "";
    public string LastUsed { get; init; } = "";
}

/// Wireframe 10, like PayeesView in mac/Ledger/PayeesCategories.swift. Changes here never touch register entries, except
/// Merge/Rename, which renames the payee on every entry.
public sealed partial class PayeesView : UserControl, IFilePage
{
    readonly LedgerFile _file;
    readonly Action _changed;
    Payee[] _payees = [];
    Names? _names;

    LedgerFile IFilePage.File => _file;

    /// `changed` updates the sidebar and Undo.
    internal PayeesView(LedgerFile file, Action changed)
    {
        InitializeComponent();
        Rows.Setup(List);
        _file = file;
        _changed = changed;
        Header.Loaded += (_, _) => { foreach (var t in Header.Children.OfType<TextBlock>()) t.FontSize = Cols.FontSize; };
        Loaded += (_, _) => Reload();
    }

    Payee? Selected => List.SelectedItem is PayeeItem i ? _payees.FirstOrDefault(p => p.Id == i.Id) : null;

    /// Reads the list again, keeping the search and the selected payee.
    public void Reload()
    {
        var selected = (List.SelectedItem as PayeeItem)?.Id;
        try
        {
            _payees = _file.Payees(SearchBox.Text.Trim());
            _names = new Names(_file);
            var items = _payees.Select(p => new PayeeItem
            {
                Id = p.Id,
                Name = p.Name,
                Amount = p.AmountCents is { } a ? Format.Money(a) : "",
                Category = p.IsSplit ? "--Split--" : _names.Of(p.CategoryId, p.TransferAccountId),
                LastUsed = p.LastUsedOn is { } d ? Format.Date(d) : "",
            }).ToList();
            List.ItemsSource = items;
            if (items.FirstOrDefault(i => i.Id == selected) is { } keep)
            {
                List.SelectedItem = keep;
                List.ScrollIntoView(keep);
            }
            var months = _file.Setting("payees.auto_delete_months") ?? "0";
            foreach (var i in ((MenuFlyout)AutoDeleteButton.Flyout).Items.OfType<RadioMenuFlyoutItem>())
            {
                i.IsChecked = (string)i.Tag == months;
                if (i.IsChecked) AutoDeleteButton.Content = i.Text;
            }
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, e); }
    }

    void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => Reload();

    void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is PayeeItem i) Edit(_payees.FirstOrDefault(p => p.Id == i.Id));
    }

    void List_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || e.OriginalSource is not ListViewItem { Content: PayeeItem i }) return;
        e.Handled = true;
        Edit(_payees.FirstOrDefault(p => p.Id == i.Id));
    }

    /// Right-click, or the menu key on the selected row.
    void List_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var item = e.OriginalSource is ListViewItem { Content: PayeeItem i } ? i : (e.OriginalSource as FrameworkElement)?.DataContext as PayeeItem;
        if (item is null) return;
        e.Handled = true;
        List.SelectedItem = item;
        var edit = new MenuFlyoutItem { Text = "Edit" };
        edit.Click += (_, _) => Edit(Selected);
        var merge = new MenuFlyoutItem { Text = "Merge/Rename" };
        merge.Click += Merge_Click;
        var delete = new MenuFlyoutItem { Text = "Delete" };
        delete.Click += Delete_Click;
        var menu = new MenuFlyout { Items = { edit, merge, delete } };
        if (e.TryGetPosition(List, out var at)) menu.ShowAt(List, at);
        else menu.ShowAt((FrameworkElement)e.OriginalSource);
    }

    /// What autofill fills in for a payee.
    async void Edit(Payee? payee)
    {
        if (payee is null || _names is not { } names) return;
        var amount = new TextBox { Header = "Amount", PlaceholderText = "None", Text = payee.AmountCents is { } a ? Format.Money(a) : "" };
        var category = new AutoSuggestBox { Header = "Category", PlaceholderText = "None", Text = names.Of(payee.CategoryId, payee.TransferAccountId) };
        if (payee.IsSplit)
        {
            category.Text = "--Split--";
            category.IsEnabled = false;
        }
        category.TextChanged += (box, e) =>
        {
            if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput) box.ItemsSource = names.Suggest(box.Text);
        };
        var saved = await Dialogs.Form(XamlRoot, $"Edit {payee.Name}", "Save", () =>
        {
            long? cents = null;
            if (amount.Text.Trim().Length > 0 && (cents = LedgerCoreMethods.ParseMoney(amount.Text)) is null) return "Enter the amount as a number, like 12.50.";
            (long? Category, long? Transfer) to = (payee.CategoryId, payee.TransferAccountId);
            if (!payee.IsSplit)
            {
                if (names.Parse(category.Text, out var problem) is not { } ids) return problem;
                to = ids;
            }
            // The core drops the split mark on any edit, so an unchanged payee is left alone.
            if (cents != payee.AmountCents || to != (payee.CategoryId, payee.TransferAccountId)) _file.EditPayee(payee.Id, cents, to.Category, to.Transfer);
            return null;
        }, amount, category);
        if (saved) Changed();
    }

    /// Naming a payee after another one merges the two.
    async void Merge_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } payee) return;
        var name = new TextBox { Header = "New name", Text = payee.Name };
        name.Loaded += (_, _) => name.SelectAll();
        var note = new TextBlock { Text = "This renames the payee on every entry. If another payee already has the new name, the two are merged.", TextWrapping = TextWrapping.Wrap };
        if (await Dialogs.Form(XamlRoot, $"Merge/Rename {payee.Name}", "Rename", () =>
        {
            if (name.Text.Trim().Length == 0) return "Enter a name.";
            _file.MergePayee(payee.Id, name.Text);
            return null;
        }, name, note)) Changed();
    }

    async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } payee) return;
        if (!await Dialogs.Confirm(XamlRoot, $"Delete “{payee.Name}”?", "It's removed from the autofill list. Register entries keep this payee.", "Delete")) return;
        try { _file.DeletePayee(payee.Id); }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, ex); }
        Changed();
    }

    /// As on the Mac, payees are only auto-deleted here, when a time is picked.
    async void AutoDelete_Click(object sender, RoutedEventArgs e)
    {
        var months = (string)((FrameworkElement)sender).Tag;
        try
        {
            _file.SetSetting("payees.auto_delete_months", months == "0" ? null : months);
            if (months != "0") _file.ApplyPayeeAutoDelete(Format.Iso(DateOnly.FromDateTime(DateTime.Today)));
        }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, ex); }
        Changed();
    }

    void Changed()
    {
        var index = List.SelectedIndex;
        _changed();
        Reload();
        Rows.Return(List, index);
    }
}
