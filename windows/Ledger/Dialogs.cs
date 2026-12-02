using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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

    static ContentDialog Make(XamlRoot root, string title, string? text, string close) => new()
    {
        XamlRoot = root,
        Title = title,
        Content = text is null ? null : new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
        CloseButtonText = close,
    };
}
