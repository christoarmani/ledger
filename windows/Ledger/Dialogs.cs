using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using uniffi.ledger_core;

namespace Ledger;

/// Stock ContentDialogs for messages, confirmations, simple input and core errors.
static class Dialogs
{
    public static async Task Message(XamlRoot root, string title, string text) =>
        await Make(root, title, text, "OK").ShowAsync();

    /// True when the user picks `yes`.
    public static async Task<bool> Confirm(XamlRoot root, string title, string text, string yes, string no = "Cancel")
    {
        var d = Make(root, title, text, no);
        d.PrimaryButtonText = yes;
        d.DefaultButton = ContentDialogButton.Primary;
        return await d.ShowAsync() == ContentDialogResult.Primary;
    }

    /// Core errors carry a message meant for the user; anything else is unexpected.
    public static Task Error(XamlRoot root, Exception e) => e switch
    {
        LedgerException.TooNew => Message(root, "Can't open this file", "This file was made by a newer version of Ledger. Update Ledger, then open it again."),
        LedgerException.Db or LedgerException.Io => Message(root, "Something went wrong", e.Message),
        LedgerException => Message(root, "Ledger", e.Message),
        _ => Message(root, "Something went wrong", e.Message),
    };

    /// Shows `content` with OK/Cancel; returns true on OK.
    public static async Task<bool> Ask(XamlRoot root, string title, UIElement content, string ok)
    {
        var d = Make(root, title, null, "Cancel");
        d.Content = content;
        d.PrimaryButtonText = ok;
        d.DefaultButton = ContentDialogButton.Primary;
        return await d.ShowAsync() == ContentDialogResult.Primary;
    }

    /// Fields under a title. `save` returns a problem to show (the dialog stays open) or null when it worked; a core error is
    /// shown the same way. Returns true after a save.
    public static async Task<bool> Form(XamlRoot root, string title, string ok, Func<string?> save, params UIElement[] fields)
    {
        var d = Make(root, title, null, "Cancel");
        d.PrimaryButtonText = ok;
        d.DefaultButton = ContentDialogButton.Primary;
        var problem = new TextBlock { Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"], TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Spacing = 12, Width = 400 };
        foreach (var f in fields.Append(problem)) panel.Children.Add(f);
        d.Content = panel;
        d.PrimaryButtonClick += (_, e) =>
        {
            try { problem.Text = save() ?? ""; }
            catch (LedgerException ex) { problem.Text = ex.Message; }
            e.Cancel = problem.Text.Length > 0;
        };
        return await d.ShowAsync() == ContentDialogResult.Primary;
    }

    static ContentDialog Make(XamlRoot root, string title, string? text, string close) => new()
    {
        XamlRoot = root,
        Title = title,
        Content = text is null ? null : new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
        CloseButtonText = close,
    };
}
