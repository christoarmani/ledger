using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using uniffi.ledger_core;
using Windows.System;

namespace Ledger;

public sealed class CategoryItem
{
    public long Id { get; init; }
    /// The full name at the left edge (its parent isn't above it: searching, filtering, a hidden parent, or hidden itself).
    public string Name { get; init; } = "";
    public Thickness Indent { get; init; }
    public string Type { get; init; } = "";
    public string Description { get; init; } = "";
    /// In the Hidden section.
    public bool Hidden { get; init; }
    public Visibility HiddenVisibility => Hidden ? Visibility.Visible : Visibility.Collapsed;
    public Style? TextStyle => Hidden ? TextStyles.Secondary : null;
    public override string ToString() => Rows.Spoken(Hidden ? $"{Name}, hidden" : Name, Type, Description);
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

    /// Reads the list again, keeping the search, the filter and the selected category. Shown categories are an outline;
    /// hidden ones follow in the Hidden section (Chris, 2026-12-04).
    public void Reload()
    {
        var selected = List.SelectedItem switch { CategoryItem i => i.Id, SectionItem => -1L, _ => (long?)null };
        try
        {
            CategoryRow[] Read(string search, CategoryFilter filter) => [.. _file.Categories(search, filter).Where(c => c.Kind != "transfer")];
            _all = Read("", CategoryFilter.All);
            var search = SearchBox.Text.Trim();
            var filter = Filter.SelectedItem == IncomeTab ? CategoryFilter.Income : Filter.SelectedItem == ExpenseTab ? CategoryFilter.Expense : CategoryFilter.All;
            var rows = Read(search, filter);
            var items = new List<object>(Outline([.. rows.Where(r => !r.Hidden)], flat: search.Length > 0));
            var hidden = rows.Where(r => r.Hidden).ToArray();
            if (hidden.Length > 0)
            {
                var open = App.Current!.Prefs.HiddenCategoriesOpen;
                items.Add(new SectionItem("\uED1A", "Hidden", hidden.Length, "category", "categories", open));
                if (open) items.AddRange(hidden.Select(r => Item(r, 0, r.FullName)));
            }
            List.ItemsSource = items;
            ShowEmpty(items.Count == 0, search, filter);
            if (items.FirstOrDefault(i => i is CategoryItem c ? c.Id == selected : selected == -1 && i is SectionItem) is { } keep)
            {
                List.SelectedItem = keep;
                List.ScrollIntoView(keep);
            }
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, "Couldn't show the categories", e); }
    }

    /// No categories at all hides the type filter and the search box, as there's nothing to filter. An empty tab or search
    /// keeps them, so you can get back.
    void ShowEmpty(bool empty, string search, CategoryFilter filter)
    {
        var none = _all.Length == 0;
        Filter.Visibility = SearchBox.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        Header.Visibility = ListArea.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (!empty) Empty.Hide();
        else if (none) Empty.Show(EmptyState.Folder, "No Categories", "Categories group your entries so reports can total them.", "New Category…", () => Edit(null));
        else if (search.Length > 0) Empty.NoResults(search);
        else Empty.Show(EmptyState.Folder, filter == CategoryFilter.Income ? "No Income Categories" : "No Expense Categories", null, "New Category…", () => Edit(null));
    }

    /// Each category followed by its subcategories. One whose parent isn't listed (filtered out, or hidden) starts at the left
    /// by its full name.
    static List<CategoryItem> Outline(CategoryRow[] rows, bool flat)
    {
        var shown = rows.Select(r => r.Id).ToHashSet();
        var children = rows.ToLookup(r => !flat && r.ParentId is { } p && shown.Contains(p) ? p : 0);
        var items = new List<CategoryItem>();
        void Add(long parent, int level)
        {
            foreach (var r in children[parent])
            {
                items.Add(Item(r, level, level == 0 ? r.FullName : r.Name));
                if (!flat) Add(r.Id, level + 1);
            }
        }
        Add(0, 0);
        return items;
    }

    static CategoryItem Item(CategoryRow r, int level, string name) => new()
    {
        Id = r.Id,
        Name = name,
        Indent = new Thickness(level * 20, 0, 0, 0),
        Type = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(r.Kind),
        Description = r.Description,
        Hidden = r.Hidden,
    };

    /// Opens or closes the Hidden section, and remembers it.
    void Toggle(bool? open = null)
    {
        var prefs = App.Current!.Prefs;
        var now = open ?? !prefs.HiddenCategoriesOpen;
        if (now == prefs.HiddenCategoriesOpen) return;
        prefs.HiddenCategoriesOpen = now;
        prefs.Save();
        Reload();
        List.Focus(FocusState.Programmatic);
    }

    void List_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is SectionItem) Toggle();
    }

    void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => Reload();

    void Filter_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (IsLoaded) Reload();
    }

    void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is CategoryItem i) Edit(Row(i));
    }

    /// Enter edits; on the Hidden header Enter or Space opens or closes it, and Right and Left open and close it.
    void List_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.OriginalSource)
        {
            case ListViewItem { Content: SectionItem s } when e.Key is VirtualKey.Enter or VirtualKey.Space
                || (e.Key == VirtualKey.Right && !s.Open) || (e.Key == VirtualKey.Left && s.Open):
                e.Handled = true;
                Toggle(!s.Open);
                break;
            case ListViewItem { Content: CategoryItem i } when e.Key == VirtualKey.Enter:
                e.Handled = true;
                Edit(Row(i));
                break;
        }
    }

    /// Right-click, or the menu key on the selected row. None on the Hidden header.
    void List_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var item = e.OriginalSource is ListViewItem { Content: CategoryItem i } ? i : (e.OriginalSource as FrameworkElement)?.DataContext as CategoryItem;
        if (item is null) return;
        e.Handled = true;
        List.SelectedItem = item;
        var edit = new MenuFlyoutItem { Text = "Edit" };
        edit.Click += (_, _) => Edit(Row(item));
        var hide = new MenuFlyoutItem { Text = item.Hidden ? "Unhide" : "Hide" };
        hide.Click += (_, _) => { if (Row(item) is { } c) Hide(c, !c.Hidden); };
        var delete = new MenuFlyoutItem { Text = "Delete" };
        delete.Click += Delete_Click;
        var menu = new MenuFlyout { Items = { edit, hide, new MenuFlyoutSeparator(), delete } };
        if (e.TryGetPosition(List, out var at)) menu.ShowAt(List, at);
        else menu.ShowAt((FrameworkElement)e.OriginalSource);
    }

    /// Hide moves the category to the Hidden section; Unhide puts it back in the outline.
    async void Hide(CategoryRow c, bool hidden)
    {
        try { _file.EditCategory(c.Id, c.Name, c.Kind == "income", c.Description, hidden); }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, hidden ? $"Couldn't hide “{c.FullName}”" : $"Couldn't unhide “{c.FullName}”", ex); return; }
        Changed();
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
        // A group of its own, as on the Mac (Chris, 2026-12-04).
        var hidden = new ToggleSwitch { Header = "Hidden", IsOn = category?.Hidden ?? false };
        var hiding = new StackPanel
        {
            Margin = new Thickness(0, 12, 0, 0),
            Children = { hidden, new TextBlock { Text = "Left out of category boxes. Entries that use it keep it.", Style = TextStyles.SecondaryCaption, TextWrapping = TextWrapping.Wrap } },
        };
        UIElement[] fields = category is null ? [name, parent, type, description, hiding] : [name, type, description, hiding];

        if (await Dialogs.Form(XamlRoot, category is null ? "New Category" : "Edit Category", category is null ? "Create" : "Save", () =>
        {
            if (name.Text.Trim().Length == 0) return "Enter a name.";
            var income = type.SelectedIndex == 1;
            var under = category is null ? parent.SelectedIndex > 0 ? parents[parent.SelectedIndex - 1].Id : (long?)null : category.ParentId;
            if (_all.Any(c => c.Id != category?.Id && c.ParentId == under && c.Name == name.Text.Trim())) return $"There's already a category named {name.Text.Trim()} here.";
            if (category is null)
            {
                var id = _file.CreateCategory(under, name.Text, income, description.Text);
                // The core has no hidden flag on create.
                if (hidden.IsOn) _file.EditCategory(id, name.Text, income, description.Text, true);
            }
            else _file.EditCategory(category.Id, name.Text, income, description.Text, hidden.IsOn);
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
