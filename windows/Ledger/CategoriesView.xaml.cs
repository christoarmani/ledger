using System.ComponentModel;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using uniffi.ledger_core;
using Windows.System;

namespace Ledger;

public sealed partial class CategoryItem : INotifyPropertyChanged
{
    public long Id { get; init; }
    /// The full name when its parent isn't on screen (searching or filtering).
    public string Name { get; init; } = "";
    public Thickness Indent { get; init; }
    public string Type { get; init; } = "";
    public string Description { get; init; } = "";
    /// Set by the tick box, so a row scrolled away and back shows it.
    public bool Hidden
    {
        get;
        set { field = value; PropertyChanged?.Invoke(this, new(nameof(Opacity))); }
    }
    /// Hidden categories are faded, except for the tick box.
    public double Opacity => Hidden ? 0.6 : 1;
    public event PropertyChangedEventHandler? PropertyChanged;
    public override string ToString() => Rows.Spoken(Name, Type, Description, Hidden ? "hidden" : "");
}

/// Wireframe 11, like CategoriesView in mac/Ledger/PayeesCategories.swift.
public sealed partial class CategoriesView : UserControl, IFilePage
{
    readonly LedgerFile _file;
    readonly Action _changed;
    /// Every category, whatever the search and filter.
    CategoryRow[] _all = [];

    LedgerFile IFilePage.File => _file;

    /// `changed` updates the sidebar and Undo.
    internal CategoriesView(LedgerFile file, Action changed)
    {
        InitializeComponent();
        Rows.Setup(List);
        _file = file;
        _changed = changed;
        Rows.Headings(Header);
        Loaded += (_, _) => Reload();
    }

    CategoryRow? Selected => Row(List.SelectedItem);
    CategoryRow? Row(object? item) => item is CategoryItem i ? _all.FirstOrDefault(c => c.Id == i.Id) : null;

    /// Reads the list again, keeping the search, the filter and the selected category.
    public void Reload()
    {
        var selected = (List.SelectedItem as CategoryItem)?.Id;
        try
        {
            CategoryRow[] Read(string search, CategoryFilter filter) => [.. _file.Categories(search, filter).Where(c => c.Kind != "transfer")];
            _all = Read("", CategoryFilter.All);
            var search = SearchBox.Text.Trim();
            var filter = Filter.SelectedItem == IncomeTab ? CategoryFilter.Income : Filter.SelectedItem == ExpenseTab ? CategoryFilter.Expense : CategoryFilter.All;
            var items = Outline(Read(search, filter), flat: search.Length > 0);
            List.ItemsSource = items;
            if (items.FirstOrDefault(i => i.Id == selected) is { } keep)
            {
                List.SelectedItem = keep;
                List.ScrollIntoView(keep);
            }
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, "Couldn't show the categories", e); }
    }

    /// Each category followed by its subcategories. One whose parent was filtered out starts at the left by its full name.
    static List<CategoryItem> Outline(CategoryRow[] rows, bool flat)
    {
        var shown = rows.Select(r => r.Id).ToHashSet();
        var children = rows.ToLookup(r => !flat && r.ParentId is { } p && shown.Contains(p) ? p : 0);
        var items = new List<CategoryItem>();
        void Add(long parent, int level)
        {
            foreach (var r in children[parent])
            {
                items.Add(new CategoryItem
                {
                    Id = r.Id,
                    Name = level == 0 ? r.FullName : r.Name,
                    Indent = new Thickness(level * 20, 0, 0, 0),
                    Type = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(r.Kind),
                    Description = r.Description,
                    Hidden = r.Hidden,
                });
                if (!flat) Add(r.Id, level + 1);
            }
        }
        Add(0, 0);
        return items;
    }

    void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => Reload();

    void Filter_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (IsLoaded) Reload();
    }

    void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        // Two quick clicks on the tick box aren't a request to edit.
        if (e.OriginalSource is FrameworkElement { DataContext: CategoryItem i } el && !InCheckBox(el)) Edit(Row(i));
    }

    static bool InCheckBox(DependencyObject? el)
    {
        for (; el is not null and not ListViewItem; el = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(el))
            if (el is CheckBox) return true;
        return false;
    }

    void List_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || e.OriginalSource is not ListViewItem { Content: CategoryItem i }) return;
        e.Handled = true;
        Edit(Row(i));
    }

    /// Right-click, or the menu key on the selected row.
    void List_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var item = e.OriginalSource is ListViewItem { Content: CategoryItem i } ? i : (e.OriginalSource as FrameworkElement)?.DataContext as CategoryItem;
        if (item is null) return;
        e.Handled = true;
        List.SelectedItem = item;
        var edit = new MenuFlyoutItem { Text = "Edit" };
        edit.Click += (_, _) => Edit(Row(item));
        var delete = new MenuFlyoutItem { Text = "Delete" };
        delete.Click += Delete_Click;
        var menu = new MenuFlyout { Items = { edit, delete } };
        if (e.TryGetPosition(List, out var at)) menu.ShowAt(List, at);
        else menu.ShowAt((FrameworkElement)e.OriginalSource);
    }

    /// A tick only fades its own row, so the list stays where it is.
    async void Hide_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: CategoryItem item } box || Row(item) is not { } c) return;
        var hidden = box.IsChecked == true;
        try { _file.EditCategory(c.Id, c.Name, c.Kind == "income", c.Description, hidden); }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, hidden ? $"Couldn't hide “{c.FullName}”" : $"Couldn't unhide “{c.FullName}”", ex); Reload(); return; }
        item.Hidden = hidden;
        _all[Array.IndexOf(_all, c)] = c with { Hidden = hidden };
        _changed();
    }

    void New_Click(object sender, RoutedEventArgs e) => Edit(null);

    /// New Category (null) asks for a parent too, and starts with the selected one.
    async void Edit(CategoryRow? category)
    {
        var parents = _all.Where(c => c.Depth < 3).ToArray();
        var name = new TextBox { Header = "Name", Text = category?.Name ?? "" };
        var parent = new ComboBox { Header = "Subcategory of", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = parents.Select(p => p.FullName).Prepend("None").ToList() };
        parent.SelectedIndex = Array.FindIndex(parents, p => p.Id == Selected?.Id) + 1;
        var type = new RadioButtons { Header = "Type", MaxColumns = 2, ItemsSource = new[] { "Expense", "Income" } };
        var like = category ?? (parent.SelectedIndex > 0 ? parents[parent.SelectedIndex - 1] : null);
        type.SelectedIndex = like?.Kind == "income" ? 1 : 0;
        var description = new TextBox { Header = "Description", Text = category?.Description ?? "" };
        UIElement[] fields = category is null ? [name, parent, type, description] : [name, type, description];

        if (await Dialogs.Form(XamlRoot, category is null ? "New Category" : "Edit Category", category is null ? "Create" : "Save", () =>
        {
            if (name.Text.Trim().Length == 0) return "Enter a name.";
            var income = type.SelectedIndex == 1;
            var under = category is null ? parent.SelectedIndex > 0 ? parents[parent.SelectedIndex - 1].Id : (long?)null : category.ParentId;
            if (_all.Any(c => c.Id != category?.Id && c.ParentId == under && c.Name == name.Text.Trim())) return $"There's already a category named {name.Text.Trim()} here.";
            if (category is null) _file.CreateCategory(under, name.Text, income, description.Text);
            else _file.EditCategory(category.Id, name.Text, income, description.Text, category.Hidden);
            return null;
        }, fields)) Changed();
    }

    /// The core refuses to delete a category in use without a replacement, so only then is there something to ask.
    async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } category) return;
        try { _file.DeleteCategory(category.Id, null); }
        catch (LedgerException.Invalid) when (!_all.Any(c => c.ParentId == category.Id))
        {
            var others = _all.Where(c => c.Id != category.Id).ToArray();
            var replacement = new ComboBox { Header = "Replace with", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = others.Select(c => c.FullName).ToList() };
            if (!await Dialogs.Form(XamlRoot, $"Delete “{category.FullName}”", "Delete", () =>
            {
                if (replacement.SelectedIndex < 0) return "Choose a category.";
                _file.DeleteCategory(category.Id, others[replacement.SelectedIndex].Id);
                return null;
            }, new TextBlock { Text = "This category is in use. Its entries, schedules and payees get the one you choose.", TextWrapping = TextWrapping.Wrap }, replacement)) return;
        }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, $"Couldn't delete “{category.FullName}”", ex); return; }
        Changed();
        Notice.Deleted($"“{category.FullName}”");
    }

    void Changed()
    {
        var index = List.SelectedIndex;
        _changed();
        Reload();
        Rows.Return(List, index);
    }
}
