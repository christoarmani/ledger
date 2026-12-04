using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace Ledger;

/// One row of Settings, like a card in Windows 11 Settings (review step 41): an icon, a title with a line under it, and
/// the row's control on the right. The card itself (padding, fill, border) is SettingsView's style for this type.
[ContentProperty(Name = nameof(Action))]
public sealed partial class SettingsRow : Grid
{
    readonly FontIcon _icon = new() { FontSize = 20 };
    readonly TextBlock _title = new() { TextWrapping = TextWrapping.Wrap };
    /// The line under the title; hidden while it is empty. Code can announce it to a screen reader.
    internal TextBlock DescriptionText { get; } = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

    public SettingsRow()
    {
        foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        DescriptionText.Style = (Style)Application.Current.Resources["SecondaryCaption"];
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, DescriptionText } };
        SetColumn(text, 1);
        Children.Add(_icon);
        Children.Add(text);
    }

    public string Glyph { get => _icon.Glyph; set => _icon.Glyph = value; }
    public string Title { get => _title.Text; set => _title.Text = value; }

    public string Description
    {
        get => DescriptionText.Text;
        set
        {
            DescriptionText.Text = value;
            DescriptionText.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// The control on the right.
    public UIElement? Action
    {
        get;
        set
        {
            if (field is not null) Children.Remove(field);
            field = value;
            if (value is null) return;
            SetColumn((FrameworkElement)value, 2);
            Children.Add(value);
        }
    }
}
