using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using uniffi.ledger_core;
using Windows.UI.Core;
using VirtualKey = Windows.System.VirtualKey;

namespace Ledger;

/// The same for every box that suggests from a list while typing.
static class Typeahead
{
    /// Lists `suggest` of the text while typing. With `complete` it works like Quicken (Chris, 2026-12-02): the first name that
    /// starts with the text is filled in with the added part selected, so typing goes on over it and leaving the box in any way
    /// takes it. Backspace, Delete and Esc go back to what was typed.
    /// `parts` is for categories: leaving also takes a subcategory or account that starts with the text.
    /// `leaving` is called with the final text on Tab, before focus leaves, for a box that does more with the name.
    /// Returns what leaving the box does to its text, for a row that takes Enter before the box gets it.
    internal static Action Add(AutoSuggestBox box, Func<string, List<string>?> ask, bool complete = true, bool parts = false, Action<string>? leaving = null)
    {
        // Filling in and the list want the same answer for each key, so the core is asked once (review step 34). Asked
        // afresh each time the box is entered: the names may have changed since.
        string? lastQ = null;
        List<string>? last = null;
        List<string>? suggest(string q)
        {
            if (q != lastQ) (lastQ, last) = (q, ask(q));
            return last;
        }
        TextBox? inner = null;
        // `typed` is what the user typed; `filled` is what the box was given instead, or null.
        string entered = "", typed = "";
        string? filled = null;
        var escaped = false;
        var key = VirtualKey.None;

        static bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);
        string Final(string text) => !complete || escaped || text == entered ? text : LedgerCoreMethods.CompleteName([.. suggest(text) ?? []], text, parts) ?? text;

        void Changing(TextBox t, TextBoxTextChangingEventArgs e)
        {
            if (!e.IsContentChanging || t.Text == filled) return;
            var text = t.Text;
            var was = filled;
            filled = null;
            // Text from the list, the clear button, Undo, Paste or the program is taken as it is.
            if (!complete || t.FocusState == FocusState.Unfocused || Down(VirtualKey.Control)
                || key is VirtualKey.None or VirtualKey.Up or VirtualKey.Down or VirtualKey.PageUp or VirtualKey.PageDown or VirtualKey.Enter or VirtualKey.Tab or VirtualKey.Escape)
            {
                typed = text;
                return;
            }
            // The capitals the user typed come back when the name they were changed for no longer fits.
            if (was is not null && text.Length >= typed.Length && text.StartsWith(was[..typed.Length], StringComparison.Ordinal)) text = typed + text[typed.Length..];
            typed = text;
            var caret = t.SelectionStart;
            var full = key is VirtualKey.Back or VirtualKey.Delete || caret < text.Length ? null
                : suggest(text)?.Find(n => n.StartsWith(text, StringComparison.OrdinalIgnoreCase));
            if ((full ?? text) == t.Text) return;
            filled = full ?? text;
            t.Text = filled;
            if (full is null) t.Select(caret, 0);
            else t.Select(text.Length, full.Length - text.Length);
        }

        box.Loaded += (_, _) =>
        {
            if (inner is not null || (inner = InnerBox(box)) is null) return;
            inner.TextChanging += Changing;
        };
        box.TextChanged += (_, e) =>
        {
            if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput) box.ItemsSource = suggest(box.Text == filled ? typed : box.Text);
        };
        box.GotFocus += (_, _) => (entered, escaped, key, lastQ) = (box.Text, false, VirtualKey.None, null);
        void Finish()
        {
            if (Final(box.Text) is var name && name != box.Text) box.Text = name;
        }
        box.LostFocus += (_, _) => Finish();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Shift or VirtualKey.Control) return;
            key = e.Key;
            escaped = key == VirtualKey.Escape || escaped && key == VirtualKey.Tab;
            if (key == VirtualKey.Enter) Finish(); // before a dialog's main button reads it
            if (key is not (VirtualKey.Escape or VirtualKey.Tab)) return;
            var text = inner?.Text ?? box.Text;
            if (key == VirtualKey.Escape)
            {
                if (filled is null || text != filled) return;
                text = typed;
            }
            else
            {
                text = Final(text);
                if (text != entered) leaving?.Invoke(text);
            }
            // The box itself goes back to its own idea of what was typed on these keys, so the text is put in once it has.
            box.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => box.Text = text);
        };
        return Finish;
    }

    /// Returns a call that runs `act` once typing stops for a moment, so a long list isn't searched again on every key
    /// (review step 34). Each call starts the wait again.
    internal static Action AfterPause(DispatcherQueue queue, Action act)
    {
        var timer = queue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(250);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => act();
        return () => { timer.Stop(); timer.Start(); };
    }

    /// The core's list for a box (the same as the Mac's), or null with nothing typed.
    internal static List<string>? Suggest(IEnumerable<string> names, string q) =>
        q.Trim().Length == 0 ? null : [.. LedgerCoreMethods.Suggestions([.. names], q)];

    internal static TextBox? InnerBox(DependencyObject o)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if ((c as TextBox ?? InnerBox(c)) is { } box) return box;
        }
        return null;
    }
}
