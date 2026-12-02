using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.Core;
using VirtualKey = Windows.System.VirtualKey;

namespace Ledger;

/// The same for every box that suggests from a list while typing.
static class Typeahead
{
    /// Lists `suggest` of the text while typing. Tab takes the first (Chris, 2026-12-02), or the one the arrow keys chose; not
    /// after Esc, or when the text is what it was on entering the box. `picking` is called before focus leaves, for a box that
    /// does more with the name.
    internal static void Add(AutoSuggestBox box, Func<string, List<string>?> suggest, Action<string>? picking = null)
    {
        var entered = "";
        var dismissed = false;
        box.TextChanged += (_, e) => { if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput) box.ItemsSource = suggest(box.Text); };
        box.GotFocus += (_, _) => (entered, dismissed) = (box.Text, false);
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Shift) return;
            if (e.Key != VirtualKey.Tab) { dismissed = e.Key == VirtualKey.Escape; return; }
            if (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down)) return;
            // Asked again, because the list opens a moment after typing and Tab can come first.
            if (dismissed || box.Text == entered || suggest(box.Text) is not { Count: > 0 } names) return;
            var pick = names.Find(n => n == box.Text) ?? names[0];
            picking?.Invoke(pick);
            // On Tab the box goes back to what was typed, even after the arrow keys, so the name is put in once it has done that.
            box.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => box.Text = pick);
        };
    }
}
