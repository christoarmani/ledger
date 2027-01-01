using System.Diagnostics;
using LedgerKit;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using uniffi.ledger_core;

namespace Ledger;

/// A stock ContentDialog with the main button on the right and Cancel on the left; Windows puts them the other way round
/// (Chris, 2026-12-02). Every dialog in the app is one of these.
partial class Dialog : ContentDialog
{
    static Dialog? _open;
    internal static bool IsOpen => _open is not null;
    /// Where the open one is, so a click refused because of it can bring its window forward.
    internal static XamlRoot? OpenIn { get; private set; }

    public Dialog() { }

    /// What every dialog with a choice sets: the main button `ok` is the default and the other one is Cancel.
    internal Dialog(XamlRoot root, string title, string ok)
    {
        XamlRoot = root;
        Title = title;
        PrimaryButtonText = ok;
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;
    }

    /// The red line under a dialog's fields that says what is wrong. It takes no room until there is something to say;
    /// setting the text to "" hides it again. The dialog places it.
    internal TextBlock Error => _error ??= ErrorLine();
    TextBlock? _error;

    static TextBlock ErrorLine()
    {
        var line = new TextBlock { Style = TextStyles.Negative, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        line.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => line.Visibility = line.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed);
        return line;
    }

    /// WinUI throws, and the app closes, when a second dialog is asked for while one is open (a double-click on a button that
    /// opens one is enough). The second request counts as Cancel.
    public new async Task<ContentDialogResult> ShowAsync()
    {
        if (IsOpen) return ContentDialogResult.None;
        _open = this;
        OpenIn = XamlRoot;
        RequestedTheme = Look.Theme; // a dialog doesn't take its window's
        try { return await base.ShowAsync(); }
        finally { if (_open == this) (_open, OpenIn) = (null, null); }
    }

    /// Settings > Appearance changed while a dialog is open in another window.
    internal static void FollowLook() { if (_open is { } d) d.RequestedTheme = Look.Theme; }

    /// The window at `root` has closed. A dialog still open in it never answers, so without this every later dialog would be
    /// refused and the main window couldn't be closed.
    internal static void WindowClosed(XamlRoot? root)
    {
        if (root is not null && OpenIn == root) (_open, OpenIn) = (null, null);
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

/// The bar above the page: what just worked, with one button. It closes by itself, but not while the mouse or the keyboard
/// is in it. For anything Undo can reverse and for success messages; dialogs are for real choices and errors (Chris, 2026-12-03).
static class Notice
{
    /// Each window has its own bar (the main window and Manage); a notice shows in the one last active.
    static InfoBar _bar = null!;
    static Action _undo = null!;
    /// Opens or closes the bar without moving the register's new row out of view.
    static Action<Action> _resize = null!;
    static readonly Dictionary<InfoBar, Action<Action>> _bars = [];
    static InfoBar? _active;
    static DispatcherQueueTimer _timer = null!;
    static Action? _click;
    static bool _mouseIn;

    /// The main window's bar, and what its Undo button does.
    internal static void Attach(Window window, InfoBar bar, Action undo, Action<Action> resize)
    {
        _undo = undo;
        (_bar, _resize) = (bar, resize);
        _timer = bar.DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(10);
        _timer.Tick += (_, _) => { if (!_mouseIn && !HasFocus()) Close(); };
        Attach(window, bar, resize);
    }

    /// Another window's bar.
    internal static void Attach(Window window, InfoBar bar, Action<Action> resize)
    {
        _bars[bar] = resize;
        window.WhenActivated(active => { if (active) _active = bar; });
        // The last window to close leaves no bar to move to; the app is closing then.
        window.WhenClosed(() =>
        {
            _bars.Remove(bar);
            if (_active == bar) _active = null;
            if (_bar != bar) return;
            _timer.Stop();
            if (_bars.Keys.FirstOrDefault() is { } left) (_bar, _resize) = (left, _bars[left]);
        });
        bar.PointerEntered += (_, _) => _mouseIn = true;
        bar.PointerExited += (_, _) => _mouseIn = false;
        bar.Closed += (_, _) => { if (bar == _bar) { _timer.Stop(); _mouseIn = false; } };
        ((Button)bar.ActionButton).Click += (_, _) => { var click = _click; Close(); click?.Invoke(); };
    }

    static bool HasFocus()
    {
        var e = _bar.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
        for (; e is not null; e = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(e)) if (e == _bar) return true;
        return false;
    }

    internal static void Show(string title, string message = "", string? button = null, Action? click = null)
    {
        _timer.Stop();
        Close();
        if (_active is { } active && _bars.TryGetValue(active, out var resize)) (_bar, _resize) = (active, resize);
        _bar.IsOpen = false; // opening is what a screen reader announces
        _bar.Title = title;
        _bar.Message = message;
        _click = click;
        _bar.ActionButton.Content = button;
        _bar.ActionButton.Visibility = button is null ? Visibility.Collapsed : Visibility.Visible;
        _resize(() => _bar.IsOpen = true);
        _timer.Start();
    }

    static void Close()
    {
        if (_bar.IsOpen) _resize(() => _bar.IsOpen = false);
    }

    /// For a file that was just written.
    internal static void Saved(string title, string message, string path) => Show(title, message, "Show in Folder", () => ShowInFolder(path));

    internal static void ShowInFolder(string path) => Process.Start("explorer.exe", $"/select,\"{Path.GetFullPath(path)}\"")?.Dispose();

    /// Call after the page has been refreshed: any later change closes the bar, because Undo reverses only the latest one.
    internal static void Deleted(string what, string message = "") => Show($"Deleted {what}", message, "Undo", _undo);

    /// The file changed, so an Undo on offer would now reverse something else.
    internal static void FileChanged()
    {
        if (_click == _undo) Close();
    }
}

/// Stock ContentDialogs for messages, confirmations, simple input and core errors.
static class Dialogs
{
    public static async Task Message(XamlRoot root, string title, string text) =>
        await new Dialog { XamlRoot = root, Title = title, Content = Text(text), CloseButtonText = "OK" }.ShowAsync();

    /// True when the user picks `yes`.
    public static async Task<bool> Confirm(XamlRoot root, string title, string text, string yes, string no = "Cancel")
    {
        var d = new Dialog(root, title, yes) { Content = Text(text), CloseButtonText = no };
        return await d.ShowAsync() == ContentDialogResult.Primary;
    }

    /// The question before changing a reconciled entry. Cancel is the default, so Enter doesn't change it.
    public static async Task<bool> Reconciled(XamlRoot root)
    {
        var d = new Dialog(root, "This entry is reconciled.", "Change It Anyway")
        {
            Content = Text("Changing it will change your reconciled balance."),
            DefaultButton = ContentDialogButton.Close,
        };
        return await d.ShowAsync() == ContentDialogResult.Primary;
    }

    /// Enters every schedule due up to `today`. Going back more than a year it asks first, unless that many were already
    /// `confirmed` (W6-16; the Mac's `runDueSchedules`). `asking` runs before the question. Not Now, or a dialog already
    /// open, enters nothing; the next launch or day asks again.
    public static async Task EnterDueSchedules(XamlRoot root, LedgerFile file, DateOnly today, ulong confirmed = 0, Action? asking = null)
    {
        try
        {
            if (file.LongCatchUp(Format.Iso(today)) is var n && n > confirmed)
            {
                asking?.Invoke();
                var (title, text) = Entries.LongCatchUpQuestion(n, today);
                var d = new Dialog(root, title, "Enter Them") { Content = Text(text), CloseButtonText = "Not Now", DefaultButton = ContentDialogButton.Close };
                if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            }
            file.RunDueSchedules(Format.Iso(today));
        }
        catch (LedgerException e) { await Error(root, "Couldn't enter the due schedules", e); }
    }

    /// `failed` says what didn't work ("Couldn't restore"); the text is the core's own message.
    public static Task Error(XamlRoot root, string failed, Exception e) => Message(root, failed,
        e is LedgerException.TooNew ? "This file was made by a newer version of Ledger. Update Ledger, then open it again." : Format.Message(e));

    /// Shows `content` with `ok` and `no`; returns true on `ok`.
    public static async Task<bool> Ask(XamlRoot root, string title, UIElement content, string ok, string no = "Cancel")
    {
        var d = new Dialog(root, title, ok) { Content = content, CloseButtonText = no };
        return await d.ShowAsync() == ContentDialogResult.Primary;
    }

    /// Fields under a title. `save` returns a problem to show (the dialog stays open) or null when it worked; a core error is
    /// shown the same way. Returns true after a save.
    public static async Task<bool> Form(XamlRoot root, string title, string ok, Func<string?> save, params UIElement[] fields) =>
        await FormDialog(root, title, ok, save, fields).ShowAsync() == ContentDialogResult.Primary;

    /// Runs `work` off the UI thread behind a dialog that can't be dismissed. Work done in a moment shows no dialog, so
    /// nothing flashes.
    public static async Task<T> Wait<T>(XamlRoot root, string title, Func<T> work)
    {
        var task = Task.Run(work);
        if (await Task.WhenAny(task, Task.Delay(300)) == task) return await task;
        var d = new Dialog { XamlRoot = root, Title = title, Content = new ProgressBar { IsIndeterminate = true, Width = 400 } };
        var done = false;
        d.Closing += (_, e) => e.Cancel = !done;
        // Hiding a dialog that is still opening does nothing, so wait until it is up.
        var opened = new TaskCompletionSource();
        d.Opened += (_, _) => opened.TrySetResult();
        var shown = d.ShowAsync();
        try { return await task; }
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
        var d = new Dialog(root, title, ok);
        var panel = new StackPanel { Spacing = 12, Width = 400 };
        foreach (var f in fields.Append(d.Error)) panel.Children.Add(f);
        d.Content = panel;
        d.PrimaryButtonClick += (_, e) =>
        {
            try { d.Error.Text = save() ?? ""; }
            catch (LedgerException ex) { d.Error.Text = Format.Message(ex); }
            e.Cancel = d.Error.Text.Length > 0;
        };
        return d;
    }

    static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}

static class MoneyBox
{
    /// An amount field: leaving it shows what was typed as money, "0" as 0.00 and "1234.5" as 1,234.50, as the import
    /// check does (like the Mac, Chris 2026-12-04). Text that isn't an amount is left for the dialog's own error.
    public static TextBox Tidy(this TextBox box)
    {
        box.LostFocus += (_, _) =>
        {
            if (LedgerCoreMethods.ParseMoney(box.Text) is { } c && Format.Money(c) is var shown && shown != box.Text) box.Text = shown;
        };
        return box;
    }
}
