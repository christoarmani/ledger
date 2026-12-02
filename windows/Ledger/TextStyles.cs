using Microsoft.UI.Xaml;

namespace Ledger;

/// The text colors in App.xaml. They follow a theme change while the app is open; a null Style is the normal text color.
static class TextStyles
{
    internal static readonly Style Negative = Get("NegativeText");
    internal static readonly Style Secondary = Get("SecondaryText");
    internal static readonly Style SecondaryCaption = Get("SecondaryCaption");
    internal static readonly Style WarningIcon = Get("WarningIcon");

    static Style Get(string key) => (Style)Application.Current.Resources[key];
}
