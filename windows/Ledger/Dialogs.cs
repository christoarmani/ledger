using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using uniffi.ledger_core;

namespace Ledger;

/// A stock ContentDialog with the main button on the right and Cancel on the left; Windows puts them the other way round
/// (Chris, 2026-12-02). Every dialog in the app is one of these.
partial class Dialog : ContentDialog
{
    internal static bool IsOpen { get; private set; }

    /// WinUI throws, and the app closes, when a second dialog is asked for while one is open (a double-click on a button that
    /// opens one is enough). The second request counts as Cancel.
    public new async Task<ContentDialogResult> ShowAsync()
    {
        if (IsOpen) return ContentDialogResult.None;
        IsOpen = true;
        try { return await base.ShowAsync(); }
        finally { IsOpen = false; }
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        // A lone OK is on the right already.
        if (PrimaryButtonText.Length == 0 || GetTemplateChild("CommandSpace") is not Grid row) return;
        // Mirroring the row keeps the stock layout for any set of buttons. Tab goes left to right, after the content.
        row.FlowDirection = FlowDirection.RightToLeft;
        row.TabFocusNavigation = KeyboardNavigationMode.Local;
        var tab = 0;
        foreach (var name in new[] { "CloseButton", "SecondaryButton", "PrimaryButton" })
            if (GetTemplateChild(name) is Button b) { b.FlowDirection = FlowDirection.LeftToRight; b.TabIndex = tab++; }
    }
}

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

    /// Shows `content` with `ok` and `no`; returns true on `ok`.
    public static async Task<bool> Ask(XamlRoot root, string title, UIElement content, string ok, string no = "Cancel")
    {
        var d = Make(root, title, null, no);
        d.Content = content;
        d.PrimaryButtonText = ok;
        d.DefaultButton = ContentDialogButton.Primary;
        return await d.ShowAsync() == ContentDialogResult.Primary;
    }

    /// Fields under a title. `save` returns a problem to show (the dialog stays open) or null when it worked; a core error is
    /// shown the same way. Returns true after a save.
    public static async Task<bool> Form(XamlRoot root, string title, string ok, Func<string?> save, params UIElement[] fields) =>
        await FormDialog(root, title, ok, save, fields).ShowAsync() == ContentDialogResult.Primary;

    /// Runs `work` off the UI thread behind a dialog that can't be dismissed.
    public static async Task<T> Wait<T>(XamlRoot root, string title, Func<T> work)
    {
        var d = new Dialog { XamlRoot = root, Title = title, Content = new ProgressBar { IsIndeterminate = true, Width = 400 } };
        var done = false;
        d.Closing += (_, e) => e.Cancel = !done;
        // Hiding a dialog that is still opening does nothing, so wait until it is up.
        var opened = new TaskCompletionSource();
        d.Opened += (_, _) => opened.TrySetResult();
        var shown = d.ShowAsync();
        try { return await Task.Run(work); }
        finally
        {
            done = true;
            await Task.WhenAny(opened.Task, shown);
            d.Hide();
            await shown;
        }
    }

    /// The same form, not yet shown, for a caller that changes its button while it is open.
    public static Dialog FormDialog(XamlRoot root, string title, string ok, Func<string?> save, params UIElement[] fields)
    {
        var d = Make(root, title, null, "Cancel");
        d.PrimaryButtonText = ok;
        d.DefaultButton = ContentDialogButton.Primary;
        var problem = new TextBlock { Style = TextStyles.Negative, TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Spacing = 12, Width = 400 };
        foreach (var f in fields.Append(problem)) panel.Children.Add(f);
        d.Content = panel;
        d.PrimaryButtonClick += (_, e) =>
        {
            try { problem.Text = save() ?? ""; }
            catch (LedgerException ex) { problem.Text = ex.Message; }
            e.Cancel = problem.Text.Length > 0;
        };
        return d;
    }

    static Dialog Make(XamlRoot root, string title, string? text, string close) => new()
    {
        XamlRoot = root,
        Title = title,
        Content = text is null ? null : new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
        CloseButtonText = close,
    };
}
