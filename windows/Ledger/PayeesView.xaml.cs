using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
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
        merge.Click += (_, _) => { if (Selected is { } p) Merge(p); };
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
        CategoryArrow.Add(category, () => names.All());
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

    /// One box for both: another payee's name merges into it, any other name renames. The note and the button say which
    /// (Chris, 2026-12-02).
    async void Merge(Payee payee, string? suggested = null)
    {
        Payee[] others;
        try { others = [.. _file.Payees("").Where(p => p.Id != payee.Id)]; } // the page's own list may be a search
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, ex); return; }

        var name = new AutoSuggestBox { Header = "Rename to, or merge into", Text = suggested ?? payee.Name, QueryIcon = new SymbolIcon(Symbol.Find) };
        name.Loaded += (_, _) => InnerBox(name)?.SelectAll();
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap };
        Payee? into = null;
        Dialog dialog = null!;
        void Show()
        {
            var text = name.Text.Trim();
            // Capitals don't matter, except to tell apart two payees that differ only by them.
            into = text == payee.Name ? null : others.FirstOrDefault(p => p.Name == text) ?? others.FirstOrDefault(p => p.Name.Equals(text, StringComparison.OrdinalIgnoreCase));
            dialog.PrimaryButtonText = into is null ? "Rename" : "Merge";
            dialog.IsPrimaryButtonEnabled = text.Length > 0 && text != payee.Name;
            note.Text = !dialog.IsPrimaryButtonEnabled ? "Type a new name, or search for another payee to merge into."
                : into is null ? $"Renames {payee.Name} to {text} on every entry."
                : $"Merges into {into.Name}. Every {payee.Name} entry will show {into.Name}, which keeps its own autofill amount and category.";
        }
        dialog = Dialogs.FormDialog(XamlRoot, $"Merge/Rename {payee.Name}", "Rename", () =>
        {
            // TextChanged comes a moment after typing, so the button may not have caught up.
            var shown = into;
            Show();
            if (name.Text.Trim().Length == 0) return "Enter a name.";
            if (shown?.Id != into?.Id) return "Check the note above, then choose the button again.";
            _file.MergePayee(payee.Id, into?.Name ?? name.Text);
            return null;
        }, name, note);
        name.TextChanged += (_, e) =>
        {
            var q = name.Text.Trim();
            if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
                name.ItemsSource = q.Length == 0 ? null : others.Select(p => p.Name).Where(n => n.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(12).ToList();
            Show();
        };
        Show();
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) Changed();
    }

    static TextBox? InnerBox(DependencyObject o)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if ((c as TextBox ?? InnerBox(c)) is { } box) return box;
        }
        return null;
    }

    /// Payees that look like the same one written twice, whatever the search. The one used last is kept. Picking a pair only
    /// opens Merge/Rename filled in (Chris, 2026-12-02).
    void MergesMenu_Opening(object sender, object e)
    {
        MergesMenu.Items.Clear();
        try
        {
            var all = _file.Payees("").OrderByDescending(p => p.LastUsedOn).ToList();
            foreach (var (from, into) in PayeeMatch.Find(all.Select(p => p.Name)))
            {
                var item = new MenuFlyoutItem { Text = $"{from}  →  {into}" };
                AutomationProperties.SetName(item, $"Merge {from} into {into}");
                item.Click += (_, _) => Merge(all.First(p => p.Name == from), into);
                MergesMenu.Items.Add(item);
            }
        }
        catch (LedgerException ex) { _ = Dialogs.Error(XamlRoot, ex); }
        if (MergesMenu.Items.Count == 0) MergesMenu.Items.Add(new MenuFlyoutItem { Text = "No payees look alike", IsEnabled = false });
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
