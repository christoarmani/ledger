using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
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
    public override string ToString() => Rows.Spoken(Name, Category, LastUsed.Length > 0 ? $"last used {LastUsed}" : "", Amount);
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
        Rows.Headings(Header);
        Keys.Add(this, VirtualKey.F, () => SearchBox.Focus(FocusState.Keyboard));
        Loaded += (_, _) => Reload();
    }

    internal void MergeSelected() { if (Selected is { } p) Merge(p); }

    internal Payee? Selected => List.SelectedItem is PayeeItem i ? _payees.FirstOrDefault(p => p.Id == i.Id) : null;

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
            ShowEmpty(items.Count == 0);
            if (items.FirstOrDefault(i => i.Id == selected) is { } keep)
            {
                List.SelectedItem = keep;
                List.ScrollIntoView(keep);
            }
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, "Couldn't show the payees", e); }
    }

    /// No payees at all hides the search box (Possible Merges stays); a search that matches nothing says so.
    void ShowEmpty(bool empty)
    {
        var search = SearchBox.Text.Trim();
        var none = empty && search.Length == 0;
        SearchBox.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        Header.Visibility = ListArea.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (!empty) Empty.Hide();
        else if (none) Empty.Show(EmptyState.People, "No Payees", "Payees are added as you enter transactions.");
        else Empty.NoResults(search);
    }

    void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => (_reloadSoon ??= Typeahead.AfterPause(DispatcherQueue, Reload))();

    Action? _reloadSoon;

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
        var item = RowMenus.RowOf<PayeeItem>(e.OriginalSource);
        if (item is null) return;
        e.Handled = true;
        List.SelectedItem = item;
        var edit = new MenuFlyoutItem { Text = "Edit" };
        edit.Click += (_, _) => Edit(Selected);
        var merge = new MenuFlyoutItem { Text = "Merge/Rename" };
        merge.Click += (_, _) => MergeSelected();
        var delete = new MenuFlyoutItem { Text = "Delete" };
        delete.Click += Delete_Click;
        var menu = new MenuFlyout { Items = { edit, merge, delete } };
        menu.ShowFor(List, e);
    }

    /// What autofill fills in for a payee.
    async void Edit(Payee? payee)
    {
        if (payee is null || _names is not { } names) return;
        var amount = new TextBox { Header = "Amount", PlaceholderText = "None", Text = payee.AmountCents is { } a ? Format.Money(a) : "" }.Tidy();
        var category = new AutoSuggestBox { Header = "Category", PlaceholderText = "None", Text = names.Of(payee.CategoryId, payee.TransferAccountId) };
        if (payee.IsSplit)
        {
            category.Text = "--Split--";
            category.IsEnabled = false;
        }
        Typeahead.Add(category, q => names.Suggest(q), parts: true);
        CategoryArrow.Add(category, () => names.All());
        // Card statement bank names linked to this payee; Remove takes one out when Save is pressed (S-3).
        string[] bankNames = [];
        try { bankNames = _file.PayeeBankNames(payee.Id); } catch (LedgerException) { }
        var removed = new HashSet<string>();
        var fields = new List<UIElement> { amount, category };
        if (bankNames.Length > 0)
        {
            var section = new StackPanel { Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };
            section.Children.Add(new TextBlock { Text = "Bank names" });
            foreach (var n in bankNames)
            {
                var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
                row.Children.Add(new TextBlock { Text = n, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                var remove = new Button { Content = "Remove" };
                AutomationProperties.SetName(remove, $"Remove {n}");
                remove.Click += (_, _) =>
                {
                    removed.Add(n);
                    section.Children.Remove(row);
                    if (removed.Count == bankNames.Length) section.Visibility = Visibility.Collapsed;
                };
                Grid.SetColumn(remove, 1);
                row.Children.Add(remove);
                section.Children.Add(row);
            }
            section.Children.Add(new TextBlock { Text = "A statement line with one of these names gets this payee.", Style = TextStyles.SecondaryCaption, TextWrapping = TextWrapping.Wrap });
            fields.Add(section);
        }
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
            // Nothing changed, nothing saved: a save would be an Undo step that undoes nothing.
            if (cents != payee.AmountCents || to != (payee.CategoryId, payee.TransferAccountId)) _file.EditPayee(payee.Id, cents, to.Category, to.Transfer);
            foreach (var n in removed) _file.RemoveBankName(n);
            return null;
        }, [.. fields]);
        if (saved) Changed();
    }

    /// One box for both: another payee's name merges into it, any other name renames. The note and the button say which
    /// (Chris, 2026-12-02).
    async void Merge(Payee payee, string? suggested = null)
    {
        Payee[] others;
        try { others = [.. _file.Payees("").Where(p => p.Id != payee.Id)]; } // the page's own list may be a search
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, "Couldn't read the payees", ex); return; }

        var name = new AutoSuggestBox { Header = "Rename to, or merge into", Text = suggested ?? payee.Name, QueryIcon = new SymbolIcon(Symbol.Find) };
        name.Loaded += (_, _) => Typeahead.InnerBox(name)?.SelectAll();
        Typeahead.Add(name, q => Typeahead.Suggest(others.Select(p => p.Name), q), complete: false); // or a rename could turn into a merge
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
        name.TextChanged += (_, _) => Show();
        Show();
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) Changed();
    }

    /// Payees that look like the same one written twice, whatever the search. The one used last is kept. Picking a pair only
    /// opens Merge/Rename filled in (Chris, 2026-12-02).
    /// Comparing every payee with every other takes a while on a long list, so it runs off the screen's thread and the menu
    /// says so until it's done (review step 34).
    async void MergesMenu_Opening(object sender, object e)
    {
        MergesMenu.Items.Clear();
        List<Payee> all;
        try { all = [.. _file.Payees("").OrderByDescending(p => p.LastUsedOn)]; }
        catch (LedgerException ex) { _ = Dialogs.Error(XamlRoot, "Couldn't look for possible merges", ex); return; }
        MergesMenu.Items.Add(new MenuFlyoutItem { Text = "Looking for payees that look alike…", IsEnabled = false });
        var opened = ++_mergesOpened;
        string[] names = [.. all.Select(p => p.Name)];
        var found = await Task.Run(() => LedgerCoreMethods.SimilarPayees(names));
        if (opened != _mergesOpened) return; // opened again since
        MergesMenu.Items.Clear();
        foreach (var (from, into) in found.Select(m => (m.From, m.Into)))
        {
            var item = new MenuFlyoutItem { Text = $"{from}  →  {into}" };
            AutomationProperties.SetName(item, $"Merge {from} into {into}");
            item.Click += (_, _) => Merge(all.First(p => p.Name == from), into);
            MergesMenu.Items.Add(item);
        }
        if (MergesMenu.Items.Count == 0) MergesMenu.Items.Add(new MenuFlyoutItem { Text = "No payees look alike", IsEnabled = false });
    }

    int _mergesOpened;

    async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } payee) return;
        try { _file.DeletePayee(payee.Id); }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, $"Couldn't delete “{payee.Name}”", ex); Changed(); return; }
        Changed();
        Notice.Deleted($"“{payee.Name}”", "Register entries keep this payee.");
    }

    void Changed()
    {
        var index = List.SelectedIndex;
        _changed();
        Reload();
        Rows.Return(List, index);
    }
}
