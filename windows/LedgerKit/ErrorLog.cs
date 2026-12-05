using System.Text;
using System.Text.RegularExpressions;
using uniffi.ledger_core;

namespace LedgerKit;

/// Unexpected errors, in %LOCALAPPDATA%\Ledger\errors.log: the type, message and stack, and nothing from the file.
public static partial class ErrorLog
{
    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(Prefs.DefaultPath)!, "errors.log");

    const long MaxSize = 1_000_000;

    /// Never throws: it runs while another error is being handled. A log that has grown too big starts again.
    public static void Write(Exception error, string version, string? path = null)
    {
        try
        {
            path ??= DefaultPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Ledger {version}\n{Describe(error)}\n";
            if (File.Exists(path) && new FileInfo(path).Length > MaxSize) File.WriteAllText(path, text);
            else File.AppendAllText(path, text);
        }
        catch (Exception) { }
    }

    public static string Describe(Exception error)
    {
        var text = new StringBuilder();
        for (var e = error; e is not null; e = e.InnerException)
            text.Append($"{e.GetType().FullName} (0x{e.HResult:X8}): {Message(e)}\n{e.StackTrace}\n");
        return text.ToString();
    }

    /// Messages can quote what was typed or a file's name ("The input string 'x' was not…"), so anything quoted and every
    /// number is left out. The core's own messages name accounts and payees without quotes, so they are left out whole.
    static string Message(Exception e) => e is LedgerException ? "(core message left out)" : Private().Replace(e.Message, "…");

    // An apostrophe inside a word (wasn't) doesn't open a quote. A quote runs to the last closing one, so a name with an apostrophe
    // in it (Joe's) goes whole. A path, on a drive or a network share (\\nas\share), runs to the end, as names have spaces. A Rust
    // panic's own text can hold anything, so all of it after "panicked at" goes (R2-W9).
    [GeneratedRegex("""(?<!\w)'.*'|".*"|“.*”|‘.*’|[A-Za-z]:\\.*|\\\\.*|(?<=panicked at).*|\d[\d.,/]*""", RegexOptions.Singleline)]
    private static partial Regex Private();
}

/// Lets one message through at a time, and none for a while after it is closed, so an error that keeps happening can't bury the
/// app in dialogs.
public sealed class ErrorGate
{
    public static readonly TimeSpan Pause = TimeSpan.FromSeconds(10);
    bool _open;
    DateTime _quietUntil = DateTime.MinValue;

    /// True if the caller may show a message now; it then calls Leave once that is closed.
    public bool TryEnter(DateTime now)
    {
        if (_open || now < _quietUntil) return false;
        return _open = true;
    }

    public void Leave(DateTime now)
    {
        _open = false;
        _quietUntil = now + Pause;
    }
}
