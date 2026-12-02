using System.Text.Json;

namespace LedgerKit;

public enum TextSize { Small, Medium, Large }

/// Per-computer preferences, kept outside the .ldg file in %LOCALAPPDATA%\Ledger\settings.json.
public sealed class Prefs
{
    public string? LastFile { get; set; }
    public TextSize TextSize { get; set; } = TextSize.Medium;
    public bool ShowClosedAccounts { get; set; }
    public bool ShowEndingBalance { get; set; } = true;

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ledger", "settings.json");

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// Missing or unreadable settings fall back to defaults; they're only conveniences.
    public static Prefs Load(string? path = null)
    {
        try { return JsonSerializer.Deserialize<Prefs>(File.ReadAllText(path ?? DefaultPath)) ?? new Prefs(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new Prefs(); }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }
}
