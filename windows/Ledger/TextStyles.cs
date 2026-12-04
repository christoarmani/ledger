using Microsoft.UI.Xaml;

namespace Ledger;

/// The text colors in App.xaml. They follow a theme change while the app is open; a null Style is the normal text color.
static class TextStyles
{
    internal static readonly Style Negative = Get("NegativeText");
    internal static readonly Style Secondary = Get("SecondaryText");
    internal static readonly Style Deposit = Get("DepositText");
    internal static readonly Style ClrIcon = Get("ClrIcon");
    internal static readonly Style ClrIconGreen = Get("ClrIconGreen");
    internal static readonly Style SecondaryCaption = Get("SecondaryCaption");

    static Style Get(string key) => (Style)Application.Current.Resources[key];
}
