using LedgerKit;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using uniffi.ledger_core;
using Windows.System;

namespace Ledger;

/// A card statement's lines, each with a payee and a category to fill, then Add puts them in the register uncleared
/// (plans/statement-import.md; the Mac's StatementImportWindow). In a window of its own, one per card, like Reconcile, so
/// the register stays in view. The main window closes it with the file.
sealed partial class StatementWindow : Window
{
    readonly LedgerFile _file;
    readonly long _accountId;
    readonly string _path;
    readonly Action _changed;
    readonly TitleBar _bar;
    readonly Grid _main;
    Prefs Prefs => App.Current!.Prefs;

    /// One line of the statement and what has been chosen for it.
    sealed class Row
    {
        internal required ImportLine Line;
        internal required AutoSuggestBox Payee, Category;
        internal required TextBlock Status;
        /// The category came from the payee, so picking another payee replaces it.
        internal bool Auto = true;
        /// The category the line opened with.
        internal required string FirstCategory;
        internal string PayeeText => Payee.Text.Trim();
        internal string CategoryText => Category.Text.Trim();
    }

    readonly List<Row> _rows = [];
    readonly string _name;
    /// A payee or category differs from what the line opened with: Cancel and the close button ask before it is lost (R3-W13).
    /// Compared, not counted from events, so a payee emptied with Esc counts too.
    bool Edited => _rows.Any(r => r.Payee.Text != r.Line.Payee || r.Category.Text != r.FirstCategory);
    /// Discard Import was answered: the close button may close it now.
    bool _discarded;
    /// The heading and each line: their columns and text follow View > Text Size.
    readonly List<Grid> _grids = [];
    string[] _payeeNames = [];
    Names _names = null!;
    List<string> _categories = [];
    readonly Button _add = new() { Style = (Style)Application.Current.Resources["AccentButtonStyle"] };

    /// `changed` runs after Add; `undo` is Edit > Undo. `scale` is the main window's, for the first size.
    internal StatementWindow(LedgerFile file, long accountId, string name, string path, Action changed, Action undo, double scale)
    {
        _file = file;
        _accountId = accountId;
        _path = path;
        _name = name;
        _changed = changed;
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
        var icon = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Ledger.ico");
        AppWindow.SetIcon(icon);
        _bar = new TitleBar { IconSource = new ImageIconSource { ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(icon)) } };
        Title = AppWindow.Title = _bar.Title = $"Import Statement: {name}";

        _main = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        _main.Children.Add(_bar);
        var page = Page(name);
        Grid.SetRow(page, 1);
        _main.Children.Add(page);
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_main, FontNumeralAlignment.Tabular);
        var ctrlZ = new KeyboardAccelerator { Modifiers = VirtualKeyModifiers.Control, Key = VirtualKey.Z };
        ctrlZ.Invoked += (_, e) => { e.Handled = true; undo(); };
        _main.KeyboardAccelerators.Add(ctrlZ);
        Content = _main;
        SetTitleBar(_bar);

        Place(scale);
        AppWindow.Closing += (_, e) =>
        {
            // WinUI can't grey out the close button as the Mac does, so it asks Cancel's question instead.
            e.Cancel = VisualTreeHelper.GetOpenPopupsForXamlRoot(_main.XamlRoot).Any(p => p.Child is ContentDialog) || (Edited && !_discarded);
            if (e.Cancel && !Dialog.IsOpen) Cancel();
        };
        Closed += (_, _) => SavePlace();
    }

    internal long AccountId => _accountId;
    internal string Path => _path;

    /// A second statement dropped on the card's register while this one is open: it isn't opened, and this says why.
    internal async void DroppedAnother(string path)
    {
        if (Dialog.IsOpen) return;
        await Dialogs.Message(_main.XamlRoot, "Finish this import first",
            $"{System.IO.Path.GetFileName(path)} wasn't opened. Add or cancel the lines from {System.IO.Path.GetFileName(_path)}, then drop it again.");
    }

    /// View > Text Size changed: the columns and text take the new size; the lines and what was filled in stay.
    internal void Resize()
    {
        foreach (var g in _grids)
        {
            var widths = Widths();
            for (var i = 0; i < widths.Length; i++) g.ColumnDefinitions[i].Width = widths[i];
            foreach (var e in g.Children)
            {
                if (e is TextBlock t) t.FontSize = Cols.FontSize;
                else if (e is Control c) c.FontSize = Cols.FontSize;
            }
        }
    }

    /// After a change made elsewhere (Manage, the register, Undo): the payee and category names are read again, so a name
    /// made meanwhile is taken. The lines and what was filled in on them stay.
    internal void Reload()
    {
        try
        {
            _payeeNames = [.. _file.Payees("").Select(p => p.Name)];
            _names = new Names(_file);
            _categories = _names.All(transfers: false);
        }
        catch (LedgerException) { return; } // the names read when the window opened stay
        foreach (var r in _rows) ShowStatus(r);
    }

    internal void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
    }

    // ---- The page ----

    /// The title row with the file's name on the right, the lines, and the footer: laid out like Reconcile.
    Grid Page(string name)
    {
        var page = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition(), new RowDefinition { Height = GridLength.Auto } } };
        var title = new Grid { Style = (Style)Application.Current.Resources["PageTitle"], ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        title.Children.Add(new TextBlock { Text = $"Import Statement: {name}", Style = (Style)Application.Current.Resources["PageTitleText"], TextTrimming = TextTrimming.CharacterEllipsis });
        var fileName = new TextBlock { Text = System.IO.Path.GetFileName(_path), Style = TextStyles.Secondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360 };
        ToolTipService.SetToolTip(fileName, _path);
        Grid.SetColumn(fileName, 1);
        title.Children.Add(fileName);
        page.Children.Add(title);

        var skipped = new TextBlock { Style = TextStyles.Secondary, VerticalAlignment = VerticalAlignment.Center };
        var body = Body(skipped);
        Grid.SetRow(body, 1);
        page.Children.Add(body);

        var cancel = new Button { Content = "Cancel" };
        cancel.Click += (_, _) => Cancel();
        _add.Click += async (_, _) => await Add();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { cancel, _add } };
        Grid.SetColumn(buttons, 1);
        var footer = new Border
        {
            Style = (Style)Application.Current.Resources["PageFooter"], Padding = new Thickness(16, 12, 16, 12),
            Child = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { skipped, buttons } },
        };
        Grid.SetRow(footer, 2);
        page.Children.Add(footer);
        UpdateAdd();
        return page;
    }

    /// The lines under their headings, or why there are none.
    FrameworkElement Body(TextBlock skipped)
    {
        StatementPreview preview;
        try
        {
            _payeeNames = [.. _file.Payees("").Select(p => p.Name)];
            _names = new Names(_file);
            _categories = _names.All(transfers: false);
            preview = _file.PreviewStatement(_accountId, _path);
        }
        catch (Exception ex)
        {
            var empty = new EmptyState();
            empty.Show("", "Can’t Read This File", ex is LedgerException ? ex.Message : $"{ex.Message}");
            return empty;
        }
        var parts = new List<string>();
        if (preview.PaymentsSkipped > 0) parts.Add(Format.Count((int)preview.PaymentsSkipped, "payment", "payments") + " skipped");
        if (preview.DuplicatesSkipped > 0) parts.Add($"{preview.DuplicatesSkipped} already imported");
        skipped.Text = string.Join(", ", parts);
        if (preview.Lines.Length == 0)
        {
            var empty = new EmptyState();
            empty.Show("", "Nothing New to Add", "Every line on this statement is a card payment or was imported before.");
            return empty;
        }

        var made = preview.Lines.Select(MakeRow).ToList();
        // Lines needing an answer on top, in the statement's order; Known lines with a category below (plan, Flow).
        bool Answered(Row r) => r.Line.Matched == PayeeMatch.Known && r.CategoryText.Length > 0;
        _rows.AddRange(made.Where(r => !Answered(r)).Concat(made.Where(Answered)));

        var list = new StackPanel { Padding = new Thickness(16, 4, 16, 8), Spacing = 4 };
        foreach (var r in _rows) list.Children.Add(Line(r));
        var heading = Columns();
        foreach (var (text, column, right) in new[] { ("Status", 0, false), ("Date", 1, true), ("Bank name", 2, false), ("Payee", 3, false), ("Category", 4, false), ("Amount", 5, true) })
        {
            var t = new TextBlock { Text = text, TextAlignment = right ? TextAlignment.Right : TextAlignment.Left };
            Grid.SetColumn(t, column);
            heading.Children.Add(t);
        }
        heading.Style = (Style)Application.Current.Resources["ListHeading"];
        Resize();
        var scroller = new ScrollViewer { Content = list };
        Grid.SetRow(scroller, 1);
        return new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() }, Children = { heading, scroller } };
    }

    /// Status, Date, Bank name (the rest), Payee, Category, Amount.
    static GridLength[] Widths() => [Cols.ImportStatus, Cols.TickDate, new(1, GridUnitType.Star), Cols.ImportPayee, Cols.Category, Cols.Amount];

    Grid Columns()
    {
        var grid = new Grid { ColumnSpacing = 8 };
        foreach (var w in Widths()) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        grid.ColumnDefinitions[2].MinWidth = 120;
        _grids.Add(grid);
        return grid;
    }

    Row MakeRow(ImportLine line)
    {
        var category = line.CategoryId is { } c ? _names.Category(c) : "";
        var row = new Row
        {
            Line = line,
            Payee = new AutoSuggestBox { PlaceholderText = "Payee", Text = line.Payee },
            Category = new AutoSuggestBox { PlaceholderText = "Category", Text = category },
            FirstCategory = category,
            Status = new TextBlock { VerticalAlignment = VerticalAlignment.Center },
        };
        AutomationProperties.SetName(row.Payee, $"Payee for {line.BankName}");
        AutomationProperties.SetName(row.Category, $"Category for {line.BankName}");
        Typeahead.Add(row.Payee, q => Typeahead.Suggest(_payeeNames, q));
        Typeahead.Add(row.Category, q => Names.Matching(_categories, q), parts: true);
        CategoryArrow.Add(row.Category, () => _categories, () => row.Auto = false); // picked by hand, so a new payee keeps it
        row.Payee.TextChanged += (_, _) =>
        {
            // The payee's one category, or blank to pick; a category typed by hand stays.
            if (row.Auto || row.CategoryText.Length == 0)
            {
                long? id = null;
                try { if (row.PayeeText.Length > 0) id = _file.PayeeCategory(row.PayeeText); } catch (LedgerException) { }
                row.Category.Text = id is { } cat ? _names.Category(cat) : "";
                row.Auto = true;
            }
            Changed(row);
        };
        row.Category.TextChanged += (_, e) =>
        {
            if (e.Reason != AutoSuggestionBoxTextChangeReason.ProgrammaticChange) row.Auto = false;
            Changed(row);
        };
        ShowStatus(row);
        return row;
    }

    Grid Line(Row r)
    {
        var grid = Columns();
        var date = new TextBlock { Text = Format.Date(r.Line.Date), TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var bank = new TextBlock { Text = r.Line.BankName, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTipService.SetToolTip(bank, r.Line.BankName);
        // As the statement shows it: a charge positive, a refund with a minus.
        var amount = new TextBlock { Text = Format.Money(-r.Line.AmountCents), TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var column = 0;
        foreach (var e in new FrameworkElement[] { r.Status, date, bank, r.Payee, r.Category, amount })
        {
            Grid.SetColumn(e, column++);
            grid.Children.Add(e);
        }
        return grid;
    }

    /// Unchanged, it closes at once; once a payee or category was filled in, it asks first. Keep Importing is the default.
    async void Cancel()
    {
        if (Edited)
        {
            if (Dialog.IsOpen) return;
            var ask = new Dialog(_main.XamlRoot, "Discard this import?", "Discard Import")
            {
                Content = new TextBlock { Text = $"The payees and categories you filled in are lost. Nothing has been added to {_name}.", TextWrapping = TextWrapping.Wrap },
                CloseButtonText = "Keep Importing",
                DefaultButton = ContentDialogButton.Close,
            };
            if (await ask.ShowAsync() != ContentDialogResult.Primary) return;
        }
        _discarded = true;
        Close();
    }

    void Changed(Row r)
    {
        ShowStatus(r);
        UpdateAdd();
    }

    /// What a line still needs, or how its payee was found. Words, not colour alone.
    void ShowStatus(Row r)
    {
        var (text, warn) =
            r.PayeeText.Length == 0 ? ("Needs payee", true)
            : r.CategoryText.Length == 0 ? ("Needs category", true)
            : !_payeeNames.Any(n => n.Equals(r.PayeeText, StringComparison.OrdinalIgnoreCase)) ? ("New payee", false)
            : r.Line.Matched == PayeeMatch.Suggested && r.Payee.Text == r.Line.Payee ? ("Suggested", false)
            : ("", false);
        r.Status.Text = text;
        r.Status.Foreground = DashboardView.Brush(warn ? "SystemFillColorCautionBrush" : "TextFillColorSecondaryBrush");
    }

    void UpdateAdd()
    {
        _add.Content = _rows.Count == 0 ? "Add" : $"Add {_rows.Count} {(_rows.Count == 1 ? "Entry" : "Entries")}";
        _add.IsEnabled = _rows.Count > 0 && _rows.All(r => r.PayeeText.Length > 0 && r.CategoryText.Length > 0);
    }

    async Task Add()
    {
        if (Dialog.IsOpen) return;
        var lines = new List<ImportLine>();
        foreach (var r in _rows)
        {
            var parsed = r.CategoryText.StartsWith('[') ? null : _names.Parse(r.CategoryText, out _);
            if (parsed?.Category is not { } category)
            {
                await Dialogs.Message(_main.XamlRoot, "Couldn't add the entries", $"There's no category named {r.CategoryText}.");
                r.Category.Focus(FocusState.Programmatic);
                return;
            }
            // A payee typed in other capitals is matched to the existing one by the core (R3-5).
            lines.Add(r.Line with { Payee = r.PayeeText, CategoryId = category });
        }
        try { _file.AddStatement(_accountId, [.. lines]); }
        catch (LedgerException ex) { await Dialogs.Error(_main.XamlRoot, "Couldn't add the entries", ex); return; }
        _changed();
        Close();
    }

    // ---- Size and place ----

    WindowPlacer _place = null!;

    /// Where the last one was closed; the first time 1100 × 700, room for a month of charges and their whole bank names.
    void Place(double scale)
    {
        _place = new WindowPlacer(AppWindow, Prefs.StatementWindow, new Windows.Graphics.SizeInt32((int)(1100 * scale), (int)(700 * scale)));
        if (AppWindow.Presenter is OverlappedPresenter o) { o.PreferredMinimumWidth = (int)(920 * scale); o.PreferredMinimumHeight = (int)(480 * scale); }
    }

    void SavePlace()
    {
        Prefs.StatementWindow = _place.Place;
        Prefs.Save();
    }
}
