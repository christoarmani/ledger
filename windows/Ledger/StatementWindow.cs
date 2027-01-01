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
sealed partial class StatementWindow : ExtraWindow
{
    readonly LedgerFile _file;
    readonly long _accountId;
    readonly string _path;
    readonly Action _changed;
    readonly Grid _main;

    /// One line of the statement and what has been chosen for it.
    sealed class Row
    {
        internal required ImportLine Line;
        /// Ticked: Add enters it. Off at first for a line already typed in the register (Chris, 2026-12-22).
        internal required CheckBox Tick;
        internal required AutoSuggestBox Payee, Category;
        internal required TextBlock Status;
        /// The category came from the payee, so picking another payee replaces it.
        internal bool Auto = true;
        /// The category the line opened with.
        internal required string FirstCategory;
        internal bool Ticked => Tick.IsChecked == true;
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
    /// Most lines are refunds, so it may be another bank's file with every amount backwards; still to be asked about (W6-20).
    bool _asksRefunds;
    /// The heading and each line: their columns and text follow View > Text Size.
    readonly List<Grid> _grids = [];
    string[] _payeeNames = [];
    Names _names = null!;
    List<string> _categories = [];
    /// What was skipped, on the left of the footer.
    readonly TextBlock _footer = new() { Style = TextStyles.Secondary, VerticalAlignment = VerticalAlignment.Center };
    string _skipped = "";
    readonly Button _add = new() { Style = TextStyles.Get("AccentButtonStyle") };

    /// `changed` runs after Add; `undo` is Edit > Undo. `scale` is the main window's, for the first size.
    internal StatementWindow(LedgerFile file, long accountId, string name, string path, Action changed, Action undo, double scale)
        : base($"Import Statement: {name}")
    {
        _file = file;
        _accountId = accountId;
        _path = path;
        _name = name;
        _changed = changed;

        _main = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        _main.Children.Add(Bar);
        var page = Page(name);
        Grid.SetRow(page, 1);
        _main.Children.Add(page);
        // Where the last one was closed; the first time 1100 × 700, room for a month of charges and their whole bank names.
        Use(_main, undo, scale, Prefs.StatementWindow, (1100, 700), (970, 480), p => Prefs.StatementWindow = p);
        this.WhenActivated(active =>
        {
            _active = active;
            if (_active && _namesOld) Reload();
            if (_active) AskRefunds();
        });
        _main.Loaded += (_, _) => AskRefunds();
        Look.WhenChanged(_main, () => _rows.ForEach(ShowStatus)); // their colours are looked up
    }

    /// Once, over the lines. Cancel closes the window and adds nothing. While a dialog is open in another window it can't be
    /// shown, so it waits until this window is next in front; nothing is added before it is answered.
    async void AskRefunds()
    {
        if (!_asksRefunds || !_main.IsLoaded || Dialog.IsOpen) return;
        _asksRefunds = false;
        if (await new Dialog(_main.XamlRoot, "Most lines here are refunds. Import anyway?", "Import").ShowAsync() != ContentDialogResult.Primary) Close();
    }

    /// In front, so a change made elsewhere is read at once; behind, at the next activation (see NamesChanged).
    bool _active;
    bool _namesOld;

    /// WinUI can't grey out the close button as the Mac does, so once something was filled in it asks Cancel's question instead.
    protected override bool MayClose()
    {
        if (!Edited || _discarded) return true;
        if (!Dialog.IsOpen) Cancel();
        return false;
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

    /// After a change made elsewhere (Manage, the register, Undo, a Reconcile tick): the names are read again now if this
    /// window is in front, else when it next is. Reading them on every tick gave back part of R3-W8's 15–17 ms.
    internal void NamesChanged()
    {
        _namesOld = true;
        if (_active) Reload();
    }

    /// The payee and category names are read again, so a name made meanwhile is taken. The lines and what was filled in on them stay.
    void Reload()
    {
        _namesOld = false;
        try
        {
            _payeeNames = [.. _file.Payees("").Select(p => p.Name)];
            _names = new Names(_file);
            _categories = _names.All(transfers: false);
        }
        catch (LedgerException) { return; } // the names read when the window opened stay
        foreach (var r in _rows) ShowStatus(r);
        UpdateAdd(); // a category typed here may have been made or deleted meanwhile
    }

    // ---- The page ----

    /// The title row with the file's name on the right, the lines, and the footer: laid out like Reconcile.
    Grid Page(string name)
    {
        var page = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition(), new RowDefinition { Height = GridLength.Auto } } };
        var title = new Grid { Style = TextStyles.Get("PageTitle"), ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        title.Children.Add(new TextBlock { Text = $"Import Statement: {name}", Style = TextStyles.Get("PageTitleText"), TextTrimming = TextTrimming.CharacterEllipsis });
        var fileName = new TextBlock { Text = System.IO.Path.GetFileName(_path), Style = TextStyles.Secondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360 };
        ToolTipService.SetToolTip(fileName, _path);
        Grid.SetColumn(fileName, 1);
        title.Children.Add(fileName);
        page.Children.Add(title);

        var body = Body();
        Grid.SetRow(body, 1);
        page.Children.Add(body);

        var cancel = new Button { Content = "Cancel" };
        cancel.Click += (_, _) => Cancel();
        _add.Click += async (_, _) => await Add();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { cancel, _add } };
        Grid.SetColumn(buttons, 1);
        var footer = new Border
        {
            Style = TextStyles.Get("PageFooter"), Padding = new Thickness(16, 12, 16, 12),
            Child = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { _footer, buttons } },
        };
        Grid.SetRow(footer, 2);
        page.Children.Add(footer);
        UpdateAdd();
        return page;
    }

    /// The lines under their headings, or why there are none.
    FrameworkElement Body()
    {
        StatementPreview preview;
        try
        {
            _payeeNames = [.. _file.Payees("").Select(p => p.Name)];
            _names = new Names(_file);
            _categories = _names.All(transfers: false);
            preview = _file.PreviewStatementAsking(_accountId, _path);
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
        _skipped = string.Join(", ", parts);
        if (preview.Lines.Length == 0)
        {
            var empty = new EmptyState();
            empty.Show("", "Nothing New to Add", "Every line on this statement is a card payment or was imported before.");
            return empty;
        }

        _asksRefunds = preview.MostlyRefunds;
        var made = preview.Lines.Select(MakeRow).ToList();
        // Lines needing an answer on top, in the statement's order; Known lines with a category and lines left out below (plan, Flow).
        bool Answered(Row r) => Statement.Answered(r.Line, r.CategoryText);
        _rows.AddRange(made.Where(r => !Answered(r)).Concat(made.Where(Answered)));

        var list = new StackPanel { Padding = new Thickness(16, 4, 16, 8), Spacing = 4 };
        foreach (var r in _rows) list.Children.Add(Line(r));
        var heading = Columns();
        foreach (var (text, column, right) in new[] { ("Status", 1, false), ("Date", 2, true), ("Bank name", 3, false), ("Payee", 4, false), ("Category", 5, false), ("Amount", 6, true) })
        {
            var t = new TextBlock { Text = text, TextAlignment = right ? TextAlignment.Right : TextAlignment.Left };
            Grid.SetColumn(t, column);
            heading.Children.Add(t);
        }
        heading.Style = TextStyles.Get("ListHeading");
        Resize();
        var scroller = new ScrollViewer { Content = list };
        Grid.SetRow(scroller, 1);
        return new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() }, Children = { heading, scroller } };
    }

    /// The tick (as wide as Reconcile's), Status, Date, Bank name (the rest), Payee, Category, Amount.
    static GridLength[] Widths() => [new(24), Cols.ImportStatus, Cols.TickDate, new(1, GridUnitType.Star), Cols.ImportPayee, Cols.Category, Cols.Amount];

    Grid Columns()
    {
        var grid = new Grid { ColumnSpacing = 8 };
        foreach (var w in Widths()) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        grid.ColumnDefinitions[3].MinWidth = 120;
        _grids.Add(grid);
        return grid;
    }

    Row MakeRow(ImportLine line)
    {
        var category = line.CategoryId is { } c ? _names.Category(c) : "";
        var row = new Row
        {
            Line = line,
            Tick = new CheckBox { IsChecked = !line.InRegister, MinWidth = 0 },
            Payee = new AutoSuggestBox { PlaceholderText = "Payee", Text = line.Payee },
            Category = new AutoSuggestBox { PlaceholderText = "Category", Text = category },
            FirstCategory = category,
            Status = new TextBlock { VerticalAlignment = VerticalAlignment.Center },
        };
        AutomationProperties.SetName(row.Tick, $"Add {line.BankName}");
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
        // Not Click: a screen reader's toggle doesn't raise it. Ticking is no edit, so Cancel doesn't ask about it.
        row.Tick.Checked += (_, _) => Ticked(row);
        row.Tick.Unchecked += (_, _) => Ticked(row);
        ShowTick(row);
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
        foreach (var e in new FrameworkElement[] { r.Tick, r.Status, date, bank, r.Payee, r.Category, amount })
        {
            Grid.SetColumn(e, column++);
            grid.Children.Add(e);
        }
        return grid;
    }

    /// Unchanged, it closes at once; once a payee or category was filled in, it asks first. Keep Importing is the default.
    async void Cancel() => await MayDiscard();

    /// Cancel's question, also asked when the main window closes or opens another file, which would close this one without
    /// asking. True once this window has closed: nothing was filled in, or Discard Import was answered.
    internal async Task<bool> MayDiscard()
    {
        if (Edited && !_discarded)
        {
            if (Dialog.IsOpen) return false;
            BringToFront(); // asked for from the main window, this one may be behind it or minimized
            var ask = new Dialog(_main.XamlRoot, "Discard this import?", "Discard Import")
            {
                Content = new TextBlock { Text = $"The payees and categories you filled in are lost. Nothing has been added to {_name}.", TextWrapping = TextWrapping.Wrap },
                CloseButtonText = "Keep Importing",
                DefaultButton = ContentDialogButton.Close,
            };
            if (await ask.ShowAsync() != ContentDialogResult.Primary) return false;
        }
        _discarded = true;
        Close();
        return true;
    }

    void Ticked(Row r)
    {
        ShowTick(r);
        Changed(r);
    }

    /// A line left out needs no payee or category.
    static void ShowTick(Row r) => r.Payee.IsEnabled = r.Category.IsEnabled = r.Ticked;

    void Changed(Row r)
    {
        ShowStatus(r);
        UpdateAdd();
    }

    /// What a line still needs, or how its payee was found. Words, not colour alone.
    void ShowStatus(Row r)
    {
        var category = Statement.Category(_names, r.CategoryText);
        var (text, warn) = Statement.Status(r.Line, r.Ticked, r.Payee.Text, category, _payeeNames);
        r.Status.Text = text;
        // Why a category that was typed doesn't count.
        ToolTipService.SetToolTip(r.Status, r.Ticked && category is null && r.CategoryText.Length > 0 ? NoCategory(r) : null);
        r.Status.Foreground = TextStyles.Brush(warn ? "SystemFillColorCautionBrush" : "TextFillColorSecondaryBrush");
    }

    static string NoCategory(Row r) => $"There's no category named {r.CategoryText}.";

    void UpdateAdd()
    {
        var ticked = _rows.Where(r => r.Ticked).ToList();
        _add.Content = Statement.AddLabel(ticked.Count);
        _add.IsEnabled = Statement.CanAdd([.. ticked.Select(r => (r.Payee.Text, Statement.Category(_names, r.CategoryText)))]);
        // Why Add is dimmed when nothing was left to tick (Chris, 2026-12-23).
        var allInRegister = _rows.Count > 0 && _rows.All(r => r.Line.InRegister && !r.Ticked);
        _footer.Text = allInRegister ? $"Every line is already in your register, so there’s nothing to add. {_skipped}".TrimEnd() : _skipped;
    }

    async Task Add()
    {
        if (Dialog.IsOpen) return;
        if (_asksRefunds) { AskRefunds(); return; }
        var lines = new List<ImportLine>();
        foreach (var r in _rows.Where(r => r.Ticked))
        {
            if (Statement.Category(_names, r.CategoryText) is not { } category)
            {
                await Dialogs.Message(_main.XamlRoot, "Couldn't add the entries", NoCategory(r));
                r.Category.Focus(FocusState.Programmatic);
                return;
            }
            // A payee typed in other capitals is matched to the existing one by the core (R3-5).
            lines.Add(r.Line with { Payee = r.PayeeText, CategoryId = category });
        }
        // Remembered, so the next statement skips them and the entry typed for one doesn't stand for another charge.
        var leftOut = _rows.Where(r => !r.Ticked && r.Line.InRegister).Select(r => r.Line);
        try { _file.AddStatementExcept(_accountId, [.. lines], [.. leftOut]); }
        catch (LedgerException ex) { await Dialogs.Error(_main.XamlRoot, "Couldn't add the entries", ex); return; }
        _changed();
        Close();
    }
}
