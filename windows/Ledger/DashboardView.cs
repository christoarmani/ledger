using System.Globalization;
using LedgerKit;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.Windows.Storage.Pickers;
using uniffi.ledger_core;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Ledger;

/// The Dashboard page: six cards in an adaptive grid, as in the "Ledger Dashboard Home" design's Windows artboards. Each card
/// has its own period, an options menu (Add transaction, Export as CSV, Customize card, Hide card) and an empty state. The
/// figures come from core/src/dashboard.rs, as on the Mac (mac/Ledger/Dashboard.swift).
sealed partial class DashboardView : UserControl, IFilePage
{
    readonly MainWindow _window;
    readonly Grid _grid = new() { ColumnSpacing = 16, RowSpacing = 16 };
    readonly StackPanel _page = new() { Padding = new Thickness(32), Spacing = 20 }; // the gap above the cards matches the gap beside them (W3-16)
    readonly List<DashboardCard> _cards = [];
    /// Columns at least this wide; as many as fit.
    const double MinCardWidth = 400; // as on the Mac

    public LedgerFile File { get; }
    internal MainWindow Window => _window;
    internal static Prefs Prefs => App.Current!.Prefs;

    internal DashboardView(LedgerFile file, MainWindow window)
    {
        File = file;
        _window = window;
        var title = new TextBlock { Text = "Dashboard", Style = (Style)Application.Current.Resources["TitleTextBlockStyle"], VerticalAlignment = VerticalAlignment.Center };
        var customize = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new FontIcon { Glyph = "", FontSize = 16 }, new TextBlock { Text = "Customize…" } } },
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        AutomationProperties.SetName(customize, "Customize dashboard");
        ToolTipService.SetToolTip(customize, "Choose and order the cards");
        customize.Click += (_, _) => CustomizeDashboard();
        var top = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        Grid.SetColumn(customize, 1);
        top.Children.Add(title);
        top.Children.Add(customize);
        _page.Children.Add(top);
        _page.Children.Add(_grid);
        Content = new ScrollViewer { Content = _page };
        _grid.SizeChanged += (_, e) => { if (e.NewSize.Width != e.PreviousSize.Width) Arrange(); };
        Keys.Add(this, Windows.System.VirtualKey.N, () => _window.AddTransaction());
        // The charts take their colours as plain colours, which don't follow a switch between light and dark: draw them again (R3-W10).
        ActualThemeChanged += (_, _) => Reload();
        Build();
    }

    /// Makes the cards Prefs lists, or the zero state when every card is hidden.
    void Build()
    {
        _cards.Clear();
        _grid.Children.Clear();
        if (_page.Children.Count > 2) _page.Children.RemoveAt(2);
        var shown = Dash.Shown(Prefs.DashboardOrder, Prefs.DashboardHidden);
        foreach (var c in shown)
        {
            var card = new DashboardCard(this, c);
            _cards.Add(card);
            _grid.Children.Add(card.Root);
        }
        if (shown.Count == 0) _page.Children.Add(Empty("", "No cards shown", "Choose the cards to show on the dashboard.", ("Customize dashboard…", CustomizeDashboard)));
        Arrange();
        Reload();
    }

    /// As many columns as fit, cards in reading order.
    void Arrange()
    {
        var width = _grid.ActualWidth > 0 ? _grid.ActualWidth : 2 * MinCardWidth + 16;
        var columns = Math.Max(1, (int)((width + _grid.ColumnSpacing) / (MinCardWidth + _grid.ColumnSpacing)));
        if (_grid.ColumnDefinitions.Count != columns)
        {
            _grid.ColumnDefinitions.Clear();
            for (var i = 0; i < columns; i++) _grid.ColumnDefinitions.Add(new ColumnDefinition());
        }
        _grid.RowDefinitions.Clear();
        for (var i = 0; i < (_cards.Count + columns - 1) / columns; i++) _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < _cards.Count; i++)
        {
            Grid.SetRow(_cards[i].Root, i / columns);
            Grid.SetColumn(_cards[i].Root, i % columns);
        }
    }

    /// The file changed (an entry, an account, Undo): every card reads its figures again.
    public void Reload()
    {
        foreach (var c in _cards) c.Load();
    }

    internal void Hide(DashCard card)
    {
        Prefs.DashboardHidden = [.. Prefs.DashboardHidden.Append(Dash.Key(card)).Distinct()];
        Prefs.Save();
        Build();
    }

    /// Show or hide each card, and drag them into order.
    async void CustomizeDashboard()
    {
        var hidden = Prefs.DashboardHidden.ToHashSet();
        var boxes = Dash.Ordered(Prefs.DashboardOrder)
            .Select(c => new CheckBox { Content = Dash.Title(c), IsChecked = !hidden.Contains(Dash.Key(c)), Tag = c, Margin = new Thickness(4, 0, 0, 0) }).ToList();
        var list = new ListView { CanReorderItems = true, CanDragItems = true, AllowDrop = true, SelectionMode = ListViewSelectionMode.None, ItemsSource = new System.Collections.ObjectModel.ObservableCollection<CheckBox>(boxes) };
        AutomationProperties.SetName(list, "Cards");
        var note = new TextBlock { Text = "Drag the cards to change their order.", Style = TextStyles.SecondaryCaption };
        if (!await Dialogs.Ask(XamlRoot, "Customize dashboard", new StackPanel { Spacing = 8, Width = 360, Children = { list, note } }, "Save")) return;
        var order = ((IEnumerable<CheckBox>)list.ItemsSource).ToList();
        Prefs.DashboardOrder = [.. order.Select(b => Dash.Key((DashCard)b.Tag))];
        Prefs.DashboardHidden = [.. order.Where(b => b.IsChecked != true).Select(b => Dash.Key((DashCard)b.Tag))];
        Prefs.Save();
        Build();
    }

    /// The design's empty state: an outline icon, a title, a line of help and maybe a button.
    internal static StackPanel Empty(string glyph, string title, string message, (string Text, Action Click)? action = null)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 4, Padding = new Thickness(24) };
        panel.Children.Add(new FontIcon { Glyph = glyph, FontSize = 36, Foreground = Brush("TextFillColorTertiaryBrush"), Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new TextBlock { Text = title, Style = StyleOf("BodyStrongTextBlockStyle"), HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = message, Style = TextStyles.SecondaryCaption, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 320 });
        if (action is { } a)
        {
            var button = new Button { Content = a.Text, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            button.Click += (_, _) => a.Click();
            panel.Children.Add(button);
        }
        return panel;
    }

    internal static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
    internal static Style StyleOf(string key) => (Style)Application.Current.Resources[key];
}

/// One card: header (title, summary, period, options) over its figures, a chart, a list or the empty state.
sealed class DashboardCard
{
    internal readonly Border Root;
    readonly DashboardView _page;
    readonly DashCard _card;
    readonly TextBlock _summary = new() { Style = TextStyles.SecondaryCaption };
    readonly ComboBox _period = new() { MinWidth = 150 };
    readonly Border _body = new();
    readonly MenuFlyoutItem _export = new() { Text = "Export as CSV…" };
    /// The rows behind the card, for Export as CSV: a heading row, then the figures.
    List<string[]> _csv = [];

    LedgerFile File => _page.File;

    internal DashboardCard(DashboardView page, DashCard card)
    {
        _page = page;
        _card = card;
        var title = Dash.Title(card);

        foreach (var p in Enum.GetValues<Period>()) _period.Items.Add(Dash.Label(p));
        _period.SelectedIndex = (int)Period;
        _period.SelectionChanged += (_, _) =>
        {
            DashboardView.Prefs.DashboardPeriods[Dash.Key(card)] = (Period)_period.SelectedIndex;
            DashboardView.Prefs.Save();
            Load();
        };
        AutomationProperties.SetName(_period, $"Time period for {title}");

        var more = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 16 },
            Width = 32, Height = 32, Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetName(more, $"More options for {title}");
        ToolTipService.SetToolTip(more, "More options");
        var add = new MenuFlyoutItem { Text = "Add transaction", KeyboardAcceleratorTextOverride = "Ctrl+N", Icon = new FontIcon { Glyph = "" } };
        add.Click += (_, _) => _page.Window.AddTransaction();
        _export.Icon = new FontIcon { Glyph = "" };
        _export.Click += (_, _) => ExportCsv();
        var customize = new MenuFlyoutItem { Text = "Customize card…", Icon = new FontIcon { Glyph = "" } };
        customize.Click += (_, _) => CustomizeCard();
        var hide = new MenuFlyoutItem { Text = "Hide card", Icon = new FontIcon { Glyph = "" } };
        hide.Click += (_, _) => _page.Hide(card);
        more.Flyout = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight, Items = { add, new MenuFlyoutSeparator(), _export, new MenuFlyoutSeparator(), customize, hide } };

        var heading = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new TextBlock { Text = title, Style = DashboardView.StyleOf("BodyStrongTextBlockStyle"), TextTrimming = TextTrimming.CharacterEllipsis });
        heading.Children.Add(_summary);
        var header = new Grid
        {
            ColumnSpacing = 8,
            Padding = new Thickness(16, 12, 8, 12),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = DashboardView.Brush("DividerStrokeColorDefaultBrush"),
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto } },
        };
        Grid.SetColumn(_period, 1);
        Grid.SetColumn(more, 2);
        _period.VerticalAlignment = more.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(heading);
        header.Children.Add(_period);
        header.Children.Add(more);

        var layout = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        Grid.SetRow(_body, 1);
        layout.Children.Add(header);
        layout.Children.Add(_body);
        Root = new Border
        {
            Height = 352,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            BorderBrush = DashboardView.Brush("CardStrokeColorDefaultBrush"),
            Background = DashboardView.Brush("CardBackgroundFillColorDefaultBrush"),
            Child = layout,
        };
        AutomationProperties.SetName(Root, title);
    }

    Period Period => DashboardView.Prefs.DashboardPeriods.TryGetValue(Dash.Key(_card), out var p) && Enum.IsDefined(p) ? p : Dash.DefaultPeriod(_card);

    /// The accounts this card follows; empty is every account.
    long[] Accounts()
    {
        try { return File.Setting(Dash.AccountsKey(_card))?.Split(',').Select(s => long.TryParse(s, out var id) ? id : 0).Where(id => id > 0).ToArray() ?? []; }
        catch (LedgerException) { return []; }
    }

    /// Reads the card's figures for its period and accounts, and shows them.
    internal void Load()
    {
        var (from, to) = Dash.Range(Period, Format.Today);
        var (f, t, a) = (Format.Iso(from), Format.Iso(to), Accounts());
        try
        {
            UIElement? content = _card switch
            {
                DashCard.Category => Category(File.SpendingByCategory(f, t, a)),
                DashCard.Income => Income(Format.Today),
                DashCard.NetWorth => NetWorth(from, to, a),
                DashCard.Payees => Payees(File.TopPayees(f, t, a, 10), File.SpendingByCategory(f, t, a).Sum(r => r.Cents)),
                DashCard.Recent => Transactions(File.DashboardTransactions(f, t, a, false)),
                _ => Transactions(File.DashboardTransactions(f, t, a, true)),
            };
            _export.IsEnabled = content is not null;
            _body.Child = content ?? EmptyState();
        }
        catch (LedgerException e)
        {
            _export.IsEnabled = false;
            _summary.Text = "";
            _body.Child = DashboardView.Empty("", "Couldn’t load", e.Message);
        }
    }

    StackPanel EmptyState()
    {
        var (title, message, summary) = Dash.Empty(_card);
        _summary.Text = summary;
        _csv = [];
        var w = _page.Window;
        var hasAccounts = File.Accounts().Length > 0;
        // The design's buttons. Add transaction needs an account, so without one it offers that first.
        (string, Action)? action = _card switch
        {
            DashCard.NetWorth => ("Add account", w.NewAccount),
            DashCard.Category or DashCard.Income => hasAccounts ? ("Add transaction", w.AddTransaction) : ("Add account", w.NewAccount),
            DashCard.Payees or DashCard.Recent => ("Import from Quicken…", () => w.Import_Click(w, new RoutedEventArgs())),
            _ => null,
        };
        var glyph = _card switch
        {
            DashCard.Category => "",
            DashCard.Income => "",
            DashCard.NetWorth => "",
            DashCard.Payees => "",
            DashCard.Recent => "",
            _ => "",
        };
        return DashboardView.Empty(glyph, title, message, action);
    }

    // ---- Colors ----

    /// The design's category colors after the accent, then grey for Other.
    static readonly Color[] Palette = [Rgb(0xEAA300), Rgb(0xB146C2), Rgb(0x13A10E), Rgb(0xF7630C), Rgb(0x00B7C3), Rgb(0xE43BA6)];
    static readonly Color Other = Rgb(0x8A8886);
    static readonly Color Expense = Rgb(0xF7630C);
    static readonly Color Purple = Rgb(0xB146C2);
    static Color Rgb(int rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    static Color Accent => ((SolidColorBrush)DashboardView.Brush("AccentFillColorDefaultBrush")).Color;
    static Color Good => ((SolidColorBrush)DashboardView.Brush("SystemFillColorSuccessBrush")).Color;
    static Color Bad => ((SolidColorBrush)DashboardView.Brush("SystemFillColorCriticalBrush")).Color;
    static Color Text => ((SolidColorBrush)DashboardView.Brush("TextFillColorPrimaryBrush")).Color;
    static SolidColorBrush Fill(Color c, double alpha = 1) => new(Color.FromArgb((byte)(c.A * alpha), c.R, c.G, c.B));

    static TextBlock Figure(string text, Style? style = null) => new() { Text = text, Style = style, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

    /// The design's pill: text on a wash of its color.
    static Border Pill(string text, Color c, double width, double alpha) => new()
    {
        Background = Fill(c, alpha),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(6, 2, 6, 2),
        MinWidth = width,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 12, LineHeight = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
    };

    // ---- Spending by category ----

    UIElement? Category(CategorySpend[] rows)
    {
        if (rows.Length == 0) return null;
        var total = rows.Sum(r => r.Cents);
        _summary.Text = $"Total: {Dash.Dollars(total)}";
        _csv = [["Category", "Count", "Value"], .. rows.Select(r => new[] { r.Name, r.Count.ToString(CultureInfo.InvariantCulture), Format.Money(r.Cents) })];
        // The six largest, then Other in grey.
        var slices = rows.Take(6).Select((r, i) => (r.Name, r.Count, r.Cents, Color: i == 0 ? Accent : Palette[i - 1])).ToList();
        if (rows.Length > 6) slices.Add(("Other", rows.Skip(6).Sum(r => r.Count), rows.Skip(6).Sum(r => r.Cents), Other));
        var whole = Math.Max(total, 1);

        var table = new Grid { ColumnSpacing = 8, RowSpacing = 0, VerticalAlignment = VerticalAlignment.Center };
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto }) table.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        void Cell(FrameworkElement e, int row, int col) { Grid.SetRow(e, row); Grid.SetColumn(e, col); table.Children.Add(e); }
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var (text, col) in new[] { ("Category", 0), ("Count", 1), ("Value", 2), ("Percent", 3) })
            Cell(new TextBlock { Text = text, Style = TextStyles.SecondaryCaption, HorizontalAlignment = col == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 6) }, 0, col);
        var line = new Border { Height = 1, Background = DashboardView.Brush("DividerStrokeColorDefaultBrush"), VerticalAlignment = VerticalAlignment.Bottom };
        Grid.SetColumnSpan(line, 4);
        Cell(line, 0, 0);
        for (var i = 0; i < slices.Count; i++)
        {
            var s = slices[i];
            table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
            var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = Fill(s.Color) });
            var label = new TextBlock { Text = s.Name, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTipService.SetToolTip(label, s.Name);
            name.Children.Add(label);
            Cell(name, i + 1, 0);
            Cell(Figure(s.Count.ToString(CultureInfo.InvariantCulture), TextStyles.Secondary), i + 1, 1);
            Cell(Figure(Dash.Dollars(s.Cents)), i + 1, 2);
            var pill = Pill((s.Cents * 100.0 / whole).ToString("0.00", CultureInfo.InvariantCulture) + "%", s.Color, 56, 0.28);
            pill.HorizontalAlignment = HorizontalAlignment.Right;
            Cell(pill, i + 1, 3);
        }

        var donut = Donut(slices.Select(s => (s.Cents, s.Color)).ToList(), Dash.Compact(total));
        var body = new Grid { ColumnSpacing = 20, Padding = new Thickness(16), ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        Grid.SetColumn(table, 1);
        body.Children.Add(donut);
        body.Children.Add(table);
        return body;
    }

    /// A ring of slices with the total in the middle.
    static Grid Donut(List<(long Cents, Color Color)> slices, string middle)
    {
        const double size = 140, outer = size / 2, inner = outer * 0.62;
        var canvas = new Canvas { Width = size, Height = size };
        var total = (double)Math.Max(slices.Sum(s => s.Cents), 1);
        var start = -90.0;
        foreach (var (cents, color) in slices)
        {
            var sweep = cents / total * 360;
            if (sweep >= 359.9) { canvas.Children.Add(Ring(size, outer - inner, color)); break; }
            // A degree's gap between slices, as in the design.
            var gap = Math.Min(1, sweep / 4);
            canvas.Children.Add(Slice(outer, inner, start + gap / 2, sweep - gap, color));
            start += sweep;
        }
        var label = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        label.Children.Add(new TextBlock { Text = middle, Style = DashboardView.StyleOf("BodyStrongTextBlockStyle"), HorizontalAlignment = HorizontalAlignment.Center });
        label.Children.Add(new TextBlock { Text = "spent", Style = TextStyles.SecondaryCaption, HorizontalAlignment = HorizontalAlignment.Center });
        var grid = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Children = { canvas, label } };
        AutomationProperties.SetName(grid, "Donut chart of spending by category");
        return grid;
    }

    static Ellipse Ring(double size, double thickness, Color c) => new() { Width = size - thickness, Height = size - thickness, Stroke = Fill(c), StrokeThickness = thickness, Margin = new Thickness(thickness / 2) };

    static Path Slice(double outer, double inner, double startDeg, double sweepDeg, Color c)
    {
        Windows.Foundation.Point At(double r, double deg) => new(outer + r * Math.Cos(deg * Math.PI / 180), outer + r * Math.Sin(deg * Math.PI / 180));
        var end = startDeg + sweepDeg;
        var large = sweepDeg > 180;
        var figure = new PathFigure { StartPoint = At(outer, startDeg), IsClosed = true };
        figure.Segments.Add(new ArcSegment { Point = At(outer, end), Size = new(outer, outer), IsLargeArc = large, SweepDirection = SweepDirection.Clockwise });
        figure.Segments.Add(new LineSegment { Point = At(inner, end) });
        figure.Segments.Add(new ArcSegment { Point = At(inner, startDeg), Size = new(inner, inner), IsLargeArc = large, SweepDirection = SweepDirection.Counterclockwise });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return new Path { Data = geometry, Fill = Fill(c) };
    }

    // ---- Charts ----

    /// A chart area drawn again whenever its size changes: a money axis on the left with gridlines, labels underneath.
    /// `draw` gets the canvas, the plot's left, top, width and height, and a function from dollars to y.
    static Canvas Plot(double low, double high, IReadOnlyList<string> labels, Action<Canvas, double, double, double, double, Func<double, double>> draw)
    {
        var (lo, hi, step, first) = Dash.Axis(low, high);
        var canvas = new Canvas();
        canvas.SizeChanged += (_, e) =>
        {
            canvas.Children.Clear();
            const double left = 52, top = 8, bottomRoom = 22;
            var (w, h) = (e.NewSize.Width - left, e.NewSize.Height - top - bottomRoom);
            if (w <= 0 || h <= 0) return;
            double Y(double dollars) => top + (hi - dollars) / (hi - lo) * h;
            for (var v = first; v <= hi + step / 2; v += step)
            {
                var y = Y(v);
                canvas.Children.Add(new Line { X1 = left, X2 = left + w, Y1 = y, Y2 = y, StrokeThickness = 1, Stroke = DashboardView.Brush(Math.Abs(v) < step / 2 ? "TextFillColorTertiaryBrush" : "DividerStrokeColorDefaultBrush") });
                var label = new TextBlock { Text = Dash.AxisMoney(v), Style = TextStyles.SecondaryCaption, Width = left - 8, TextAlignment = TextAlignment.Right };
                Canvas.SetTop(label, y - 8);
                canvas.Children.Add(label);
            }
            // Labels under evenly spaced points, at most about one per 48 px.
            var every = Math.Max(1, (int)Math.Ceiling(labels.Count * 48 / w));
            for (var i = 0; i < labels.Count; i += every)
            {
                var slot = w / labels.Count;
                var label = new TextBlock { Text = labels[i], Style = TextStyles.SecondaryCaption, Width = slot * every, TextAlignment = TextAlignment.Center };
                Canvas.SetLeft(label, left + slot * i + slot / 2 - slot * every / 2);
                Canvas.SetTop(label, top + h + 4);
                canvas.Children.Add(label);
            }
            draw(canvas, left, top, w, h, Y);
        };
        return canvas;
    }

    /// A legend figure under a chart: a color bar, a caption and the amount.
    static StackPanel FooterFigure(string caption, long cents, Color? bar, Style? amountStyle = null, bool sign = false)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (bar is { } c) panel.Children.Add(new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = Fill(c) });
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = caption, Style = TextStyles.SecondaryCaption });
        text.Children.Add(new TextBlock { Text = Dash.Dollars(cents, sign), Style = amountStyle, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(text);
        return panel;
    }

    /// A chart over its footer figures, left and right.
    static Grid ChartWithFooter(UIElement chart, IEnumerable<UIElement> leftFigures, IEnumerable<UIElement> rightFigures)
    {
        var footer = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24 };
        foreach (var f in leftFigures) left.Children.Add(f);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24 };
        foreach (var f in rightFigures) right.Children.Add(f);
        Grid.SetColumn(right, 2);
        footer.Children.Add(left);
        footer.Children.Add(right);
        var grid = new Grid { Padding = new Thickness(16, 12, 16, 16), RowSpacing = 12, RowDefinitions = { new RowDefinition(), new RowDefinition { Height = GridLength.Auto } } };
        Grid.SetRow(footer, 1);
        grid.Children.Add(chart);
        grid.Children.Add(footer);
        return grid;
    }

    // ---- Income and expense ----

    UIElement? Income(DateOnly today)
    {
        var (bf, bt, weekly) = Dash.BarRange(Period, today);
        var months = weekly ? File.IncomeExpenseByWeek(Format.Iso(bf), Format.Iso(bt), Accounts()) : File.IncomeExpenseByMonth(Format.Iso(bf), Format.Iso(bt), Accounts());
        if (months.All(m => m.IncomeCents == 0 && m.ExpenseCents == 0)) return null;
        var (income, expense) = (months.Sum(m => m.IncomeCents), months.Sum(m => m.ExpenseCents));
        _summary.Text = $"Net: {Dash.Dollars(income - expense, sign: true)}";
        _csv = [[weekly ? "Week" : "Month", "Income", "Expense"], .. months.Select(m => new[] { weekly ? m.Month : m.Month[..7], Format.Money(m.IncomeCents), Format.Money(m.ExpenseCents) })];
        // A week is labeled by its first day ("Oct 11"); every other label when there are more than 7.
        var labels = months.Select((m, i) => !weekly ? Dash.ShortDate(m.Month)[..3] : months.Length > 7 && i % 2 == 1 ? "" : Dash.ShortDate(m.Month)).ToList();
        // A week or month can come out below $0 (more refunds than spending); its bar goes down (Chris, 2026-12-06).
        var high = Math.Max(0, months.Max(m => Math.Max(m.IncomeCents, m.ExpenseCents))) / 100.0;
        var low = Math.Min(0, months.Min(m => Math.Min(m.IncomeCents, m.ExpenseCents))) / 100.0;
        var accent = Accent;
        var chart = Plot(low, high, labels, (canvas, left, top, w, h, y) =>
        {
            var slot = w / months.Length;
            var bar = Math.Clamp(slot * 0.3, 2, 14);
            for (var i = 0; i < months.Length; i++)
            {
                var middle = left + slot * i + slot / 2;
                foreach (var (cents, color, x) in new[] { (months[i].IncomeCents, accent, middle - bar - 1), (months[i].ExpenseCents, Expense, middle + 1) })
                {
                    if (cents == 0) continue;
                    var (y0, y1) = (y(Math.Max(cents, 0) / 100.0), y(Math.Min(cents, 0) / 100.0));
                    var r = new Rectangle { Width = bar, Height = Math.Max(1, y1 - y0), Fill = Fill(color), RadiusX = 2, RadiusY = 2 };
                    Canvas.SetLeft(r, x);
                    Canvas.SetTop(r, y0);
                    canvas.Children.Add(r);
                }
            }
            HoverAmounts(canvas, left, top, w, h, months, weekly);
        });
        AutomationProperties.SetName(chart, $"Bar chart of income and expense by {(weekly ? "week" : "month")}. Total income {Dash.Dollars(income)}, total expense {Dash.Dollars(-expense)}");
        var net = income - expense;
        return ChartWithFooter(chart,
            [FooterFigure("Total income", income, accent), FooterFigure("Total expense", -expense, Expense)],
            [FooterFigure("Net income", net, null, net < 0 ? TextStyles.Negative : TextStyles.Deposit, sign: true)]);
    }

    /// Pointing at a bar shows its week or month with its income and expense, signed as in the footer (Chris, 2026-12-07).
    static void HoverAmounts(Canvas canvas, double left, double top, double w, double h, MonthFlow[] months, bool weekly)
    {
        var slot = w / months.Length;
        var rule = new Rectangle { Width = 1, Height = h, Fill = DashboardView.Brush("DividerStrokeColorDefaultBrush"), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        Canvas.SetTop(rule, top);
        var title = new TextBlock { Style = TextStyles.SecondaryCaption };
        var income = new TextBlock { FontSize = 12 };
        var expense = new TextBlock { FontSize = 12 };
        var tip = new Border
        {
            Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
            Background = DashboardView.Brush("SolidBackgroundFillColorTertiaryBrush"), BorderBrush = DashboardView.Brush("SurfaceStrokeColorFlyoutBrush"),
            Child = new StackPanel { Spacing = 2, Children = { title, income, expense } },
            Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        for (var i = 0; i < months.Length; i++)
        {
            var (m, middle) = (months[i], left + slot * i + slot / 2);
            var hit = new Rectangle { Width = slot, Height = h, Fill = new SolidColorBrush(Colors.Transparent) };
            Canvas.SetLeft(hit, left + slot * i);
            Canvas.SetTop(hit, top);
            hit.PointerEntered += (_, _) =>
            {
                var day = DateOnly.ParseExact(m.Month, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                title.Text = weekly ? $"Week of {Dash.ShortDate(m.Month)}" : day.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
                income.Text = $"Income {Dash.Dollars(m.IncomeCents)}";
                expense.Text = $"Expense {Dash.Dollars(-m.ExpenseCents)}";
                Canvas.SetLeft(rule, middle);
                rule.Visibility = tip.Visibility = Visibility.Visible;
                tip.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                // Beside the bar, kept inside the chart.
                var x = middle + 8 + tip.DesiredSize.Width <= left + w ? middle + 8 : middle - 8 - tip.DesiredSize.Width;
                Canvas.SetLeft(tip, Math.Max(left, x));
                Canvas.SetTop(tip, top);
            };
            hit.PointerExited += (_, _) => rule.Visibility = tip.Visibility = Visibility.Collapsed;
            canvas.Children.Add(hit);
        }
        canvas.Children.Add(rule);
        canvas.Children.Add(tip);
    }

    // ---- Net worth ----

    UIElement? NetWorth(DateOnly from, DateOnly to, long[] picked)
    {
        // Every account means the open ones, as the sidebar's Net worth counts them (N6).
        var accounts = File.Accounts();
        var ids = picked.Length == 0 ? accounts.Where(x => !x.Closed).Select(x => x.Id).ToArray() : picked.Where(id => accounts.Any(x => x.Id == id)).ToArray();
        if (ids.Length == 0) return null;
        var points = File.BalanceHistory([.. Dash.ChartDays(from, to).Select(Format.Iso)], ids);
        // Accounts with nothing in them yet chart a flat line at $0; the empty state says more.
        if (points.All(p => p.AssetsCents == 0 && p.LiabilitiesCents == 0)) return null;
        static long Net(BalancePoint p) => p.AssetsCents + p.LiabilitiesCents;
        var change = Net(points[^1]) - Net(points[0]);
        _summary.Text = change < 0 ? $"Down {Dash.Dollars(-change)}" : $"Up {Dash.Dollars(change)}";
        _csv = [["Date", "Assets", "Liabilities", "Net Worth"], .. points.Select(p => new[] { p.Date, Format.Money(p.AssetsCents), Format.Money(p.LiabilitiesCents), Format.Money(Net(p)) })];
        var daily = points.Length > 1 && DateOnly.Parse(points[1].Date, CultureInfo.InvariantCulture).DayNumber - DateOnly.Parse(points[0].Date, CultureInfo.InvariantCulture).DayNumber == 1;
        var labels = points.Select(p => daily ? Dash.ShortDate(p.Date) : Dash.ShortDate(p.Date)[..3]).ToList();
        var all = points.SelectMany(p => new[] { p.AssetsCents, p.LiabilitiesCents, Net(p) }).Select(c => c / 100.0).ToList();
        var (good, bad, text) = (Good, Bad, Text);
        var chart = Plot(Math.Min(0, all.Min()), Math.Max(0, all.Max()), labels, (canvas, left, top, w, h, y) =>
        {
            var slot = w / points.Length;
            double X(int i) => left + slot * i + slot / 2;
            var area = new Polygon { Fill = Fill(text, 0.08) };
            area.Points.Add(new(X(0), y(0)));
            for (var i = 0; i < points.Length; i++) area.Points.Add(new(X(i), y(Net(points[i]) / 100.0)));
            area.Points.Add(new(X(points.Length - 1), y(0)));
            canvas.Children.Add(area);
            foreach (var (value, color) in new (Func<BalancePoint, long>, Color)[] { (p => p.AssetsCents, good), (p => p.LiabilitiesCents, bad), (Net, text) })
            {
                var line = new Polyline { Stroke = Fill(color), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
                for (var i = 0; i < points.Length; i++) line.Points.Add(new(X(i), y(value(points[i]) / 100.0)));
                canvas.Children.Add(line);
            }
        });
        var last = points[^1];
        AutomationProperties.SetName(chart, $"Line chart of net worth. Today {Dash.Dollars(Net(last))}");
        return ChartWithFooter(chart,
            [FooterFigure("Net worth (today)", Net(last), text)],
            [FooterFigure("Assets", last.AssetsCents, good), FooterFigure("Liabilities", last.LiabilitiesCents, bad)]);
    }

    // ---- Top spending payees ----

    UIElement? Payees(PayeeSpend[] rows, long spending)
    {
        if (rows.Length == 0) return null;
        _summary.Text = $"{Dash.Dollars(rows.Sum(r => r.Cents))} of {Dash.Dollars(spending)}";
        _csv = [["Payee", "Spending"], .. rows.Select(r => new[] { r.Payee, Format.Money(r.Cents) })];
        var top = (double)Math.Max(rows[0].Cents, 1);
        var list = new StackPanel { Padding = new Thickness(16, 14, 16, 14) };
        foreach (var r in rows)
        {
            var row = new Grid
            {
                Height = 26, ColumnSpacing = 12,
                ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(34, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(66, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(96) } },
            };
            var name = new TextBlock { Text = r.Payee, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            ToolTipService.SetToolTip(name, r.Payee);
            var share = Math.Clamp(r.Cents / top, 0, 1);
            var track = new Grid
            {
                Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center,
                Background = DashboardView.Brush("ControlStrongFillColorDisabledBrush"),
                ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1 - share, GridUnitType.Star) } },
                Children = { new Border { CornerRadius = new CornerRadius(2), Background = DashboardView.Brush("AccentFillColorDefaultBrush") } },
            };
            var amount = Figure(Dash.Dollars(r.Cents));
            Grid.SetColumn(track, 1);
            Grid.SetColumn(amount, 2);
            row.Children.Add(name);
            row.Children.Add(track);
            row.Children.Add(amount);
            AutomationProperties.SetName(row, $"{r.Payee}, {Dash.Dollars(r.Cents)}");
            list.Children.Add(row);
        }
        return new ScrollViewer { Content = list };
    }

    // ---- Recent and uncategorized transactions ----

    UIElement? Transactions(DashTxn[] rows)
    {
        if (rows.Length == 0) return null;
        var uncategorized = _card == DashCard.Uncategorized;
        _summary.Text = Format.Count(rows.Length, "transaction", "transactions");
        _csv = [["Date", "Payee", "Account", "Category", "Amount"], .. rows.Select(r => new[] { r.Date, r.Payee, r.AccountName, r.Category, Format.Money(r.AmountCents) })];
        var list = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true };
        AutomationProperties.SetName(list, Dash.Title(_card));
        var pill = uncategorized ? Purple : Accent;
        foreach (var t in rows)
        {
            var row = new Grid
            {
                MinHeight = 48, ColumnSpacing = 12, Padding = new Thickness(0, 4, 0, 4), Tag = t,
                ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
            };
            row.Children.Add(Pill(Dash.ShortDate(t.Date), pill, 56, 0.3));
            var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            middle.Children.Add(new TextBlock { Text = t.Payee.Length > 0 ? t.Payee : "No payee", TextTrimming = TextTrimming.CharacterEllipsis });
            middle.Children.Add(new TextBlock { Text = t.AccountName, Style = TextStyles.SecondaryCaption, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(middle, 1);
            row.Children.Add(middle);
            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(Figure(Dash.Dollars(t.AmountCents, sign: t.AmountCents > 0), t.AmountCents > 0 ? TextStyles.Deposit : null));
            if (!uncategorized) right.Children.Add(new TextBlock { Text = t.Category, Style = TextStyles.SecondaryCaption, HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 160 });
            Grid.SetColumn(right, 2);
            row.Children.Add(right);
            AutomationProperties.SetName(row, $"{Dash.ShortDate(t.Date)}, {middle.Children.OfType<TextBlock>().First().Text}, {t.AccountName}, {Dash.Dollars(t.AmountCents)}");
            ToolTipService.SetToolTip(row, $"Show in {t.AccountName}");
            list.Items.Add(row);
        }
        // A click shows the entry in its register.
        list.ItemClick += (_, e) => { if (e.ClickedItem is FrameworkElement { Tag: DashTxn t }) _page.Window.GoToEntry(t.AccountId, t.Id); };
        return list;
    }

    // ---- Options ----

    async void ExportCsv()
    {
        if (_csv.Count == 0) return;
        var picker = new FileSavePicker(_page.Window.AppWindow.Id) { SuggestedFileName = Dash.Title(_card), DefaultFileExtension = ".csv", CommitButtonText = "Export" };
        picker.FileTypeChoices.Add("CSV file", [".csv"]);
        if (await picker.PickSaveFileAsync() is not { } result) return;
        if (_page.Window.IsOpenFile(result.Path))
        {
            await Dialogs.Message(_page.XamlRoot, "Couldn't export", "That's the file you have open. Pick another name.");
            return;
        }
        try
        {
            // File > Export's quoting, byte-order mark and formula guard (R3-7).
            LedgerCoreMethods.WriteCsv(result.Path, [.. _csv]);
            Notice.Saved("Exported", $"{Format.Count(_csv.Count - 1, "row", "rows")} saved as {result.Path}.", result.Path);
        }
        catch (LedgerException e) { await Dialogs.Error(_page.XamlRoot, "Couldn't export", e); }
    }

    /// Which accounts the card follows: all of them, or the ones ticked. Kept in the file, as on the Mac.
    async void CustomizeCard()
    {
        Account[] accounts;
        try { accounts = File.Accounts(); }
        catch (LedgerException e) { await Dialogs.Error(_page.XamlRoot, "Couldn't read the accounts", e); return; }
        var picked = Accounts().ToHashSet();
        var all = new CheckBox { Content = "All accounts", IsChecked = picked.Count == 0 };
        var boxes = accounts.Select(a => new CheckBox { Content = Format.AccountName(a.Name, a.Closed), Tag = a.Id, IsChecked = picked.Contains(a.Id) }).ToList();
        var list = new StackPanel();
        foreach (var b in boxes) list.Children.Add(b);
        var scroller = new ScrollViewer { Content = list, MaxHeight = 280, Margin = new Thickness(28, 0, 0, 0) };
        void ShowList() => scroller.Visibility = all.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        all.Click += (_, _) => ShowList();
        ShowList();
        if (!await Dialogs.Form(_page.XamlRoot, $"Customize {Dash.Title(_card).ToLowerInvariant()}", "Save", () =>
        {
            var ticked = boxes.Where(b => b.IsChecked == true).Select(b => (long)b.Tag).ToList();
            if (all.IsChecked != true && ticked.Count == 0) return "Tick the accounts to show, or All accounts.";
            File.SetSetting(Dash.AccountsKey(_card), all.IsChecked == true ? null : string.Join(",", ticked));
            return null;
        }, all, scroller)) return;
        Load();
    }
}
