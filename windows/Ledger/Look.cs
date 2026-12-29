using LedgerKit;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Ledger;

/// Settings > Appearance: System, Light or Dark, in every window and dialog (like AppearancePreference in
/// mac/Ledger/Settings.swift). WinUI can't change the app's own theme while it runs, so each window's content is given one.
static class Look
{
    static Appearance Chosen => App.Current!.Prefs.Appearance;

    internal static ElementTheme Theme => Chosen switch { Appearance.Light => ElementTheme.Light, Appearance.Dark => ElementTheme.Dark, _ => ElementTheme.Default };

    /// A window's content, and the title bar's buttons, which Windows draws.
    internal static void Apply(Window window)
    {
        window.AppWindow.TitleBar.PreferredTheme = Chosen switch
        {
            Appearance.Light => TitleBarTheme.Light,
            Appearance.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
        if (window.Content is FrameworkElement root) root.RequestedTheme = Theme;
    }

    /// The colours for the theme chosen here, for code that looks one up by name: the app's own resources always follow
    /// Windows. Null when those are right, with System chosen or in high contrast, which wins over any theme.
    internal static ResourceDictionary? Colours =>
        Chosen == Appearance.System || new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast ? null
            : (ResourceDictionary)Application.Current.Resources.MergedDictionaries[0].ThemeDictionaries[Chosen == Appearance.Light ? "Light" : "Default"];

    /// Runs `draw` when the theme changes, for a page whose code gave out plain colours. A page made for a theme Windows isn't
    /// in also hears of it when it comes on screen, already drawn in the right colours; that one is skipped.
    internal static void WhenChanged(FrameworkElement page, Action draw)
    {
        var drawn = Chosen;
        page.ActualThemeChanged += (_, _) =>
        {
            if (Chosen != Appearance.System && drawn == Chosen) return;
            drawn = Chosen;
            draw();
        };
    }
}
