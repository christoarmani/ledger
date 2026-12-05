using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ledger;

/// The header row of a collapsible section at the bottom of a Manage list: Hidden categories, Paused schedules (Chris,
/// 2026-12-04, like the Mac's disclosure row). A row of the list itself, so it scrolls and takes the keyboard with the rest.
public sealed class SectionItem(string glyph, string title, int count, string one, string many, bool open)
{
    public string Glyph { get; } = glyph;
    public string Title { get; } = title;
    public string Count { get; } = count.ToString(System.Globalization.CultureInfo.CurrentCulture);
    public bool Open { get; } = open;
    /// Down when open, right when closed.
    public string Chevron => Open ? "" : "";
    readonly string _spoken = $"{title}, {LedgerKit.Format.Count(count, one, many)}, {(open ? "expanded" : "collapsed")}";
    public override string ToString() => _spoken;
}

/// The row template for an item, or the section template for a section header.
public sealed partial class SectionTemplates : DataTemplateSelector
{
    public DataTemplate? Row { get; set; }
    public DataTemplate? Section { get; set; }
    protected override DataTemplate? SelectTemplateCore(object item) => item is SectionItem ? Section : Row;
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

/// In place of a list and its column headings when there is nothing to list: a symbol, a title, a line and maybe a button,
/// centered. WinUI has no empty-state control; these are stock parts (Chris OK'd it, 2026-12-04).
public sealed partial class EmptyState : StackPanel
{
    // A TextBlock in the symbol font, so the secondary color follows a theme change (a FontIcon has no style).
    readonly TextBlock _icon = new() { FontSize = 40, Style = TextStyles.Secondary, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock _title = new() { Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"], TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _text = new() { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
    readonly Button _button = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
    Action? _click;

    public EmptyState()
    {
        Spacing = 8;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        Padding = new Thickness(24);
        Visibility = Visibility.Collapsed;
        _icon.FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["SymbolThemeFontFamily"];
        _text.Style = TextStyles.Secondary;
        _icon.Margin = new Thickness(0, 0, 0, 4);
        _button.Click += (_, _) => _click?.Invoke();
        Children.Add(_icon);
        Children.Add(_title);
        Children.Add(_text);
        Children.Add(_button);
    }

    /// Shows it with these parts; a null text or button is left out.
    internal void Show(string glyph, string title, string? text = null, string? button = null, Action? click = null)
    {
        _icon.Text = glyph;
        _title.Text = title;
        _text.Text = text ?? "";
        _text.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        _button.Content = button;
        _click = click;
        _button.Visibility = button is null ? Visibility.Collapsed : Visibility.Visible;
        Visibility = Visibility.Visible;
    }

    internal void Hide() => Visibility = Visibility.Collapsed;

    internal const string Calendar = "", People = "", Search = "", Folder = "";

    /// "No Results for “…”", for a search that matches nothing.
    internal void NoResults(string search) => Show(Search, $"No Results for “{search}”", "Check the spelling or try a new search.");
}
