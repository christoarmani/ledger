using System.Text.Json;

namespace LedgerKit;

public enum TextSize { Small, Medium, Large }

/// 1/4/2027, 01/04/2027 or 2027/01/04.
public enum DateStyle { Short, Padded, YearFirst }

/// Follow Windows, or always light or dark (as on the Mac).
public enum Appearance { System, Light, Dark }

/// The sidebar is 220, 260 or 290 pixels wide. Wide fits Dad's longest account name, 3 characters past Normal (Chris, 2026-12-16).
public enum SidebarWidth { Narrow, Normal, Wide }

/// Where the window was, in physical pixels, when it was last closed. The size and place are the window's normal ones,
/// also when it was closed maximized.
public sealed record WindowPlace(int X, int Y, int Width, int Height, bool Maximized);

/// Per-computer preferences, kept outside the .ldg file in %LOCALAPPDATA%\Ledger\settings.json.
public sealed class Prefs
{
    public string? LastFile { get; set; }
    public Appearance Appearance { get; set; } = Appearance.System;
    public TextSize TextSize { get; set; } = TextSize.Medium;
    public DateStyle DateStyle { get; set; } = DateStyle.Short;
    public bool ShowClosedAccounts { get; set; }
    public bool ShowEndingBalance { get; set; } = true;
    public bool ShowReconciledDates { get; set; } = true;
    /// Deposits in green, as in Quicken and on the Mac (Chris, 2026-12-04).
    public bool GreenDeposits { get; set; } = true;
    /// Look for an update at each launch (as on the Mac). Off, Ledger asks only when told to.
    public bool CheckForUpdates { get; set; } = true;
    /// A calendar button beside each date box (Dad, 2026-12-15).
    public bool CalendarButtons { get; set; } = true;
    public SidebarWidth SidebarWidth { get; set; } = SidebarWidth.Normal;
    public WindowPlace? Window { get; set; }
    /// The Manage window (Scheduled, Payees, Categories).
    public WindowPlace? ManageWindow { get; set; }
    /// The last Reconcile window closed, for the next one (Chris, 2026-12-06).
    public WindowPlace? ReconcileWindow { get; set; }
    public WindowPlace? StatementWindow { get; set; }
    /// The Reports window, and Itemized Categories' last category (0 = none), kept so it reopens on it, as on the Mac.
    public WindowPlace? ReportsWindow { get; set; }
    public long ReportsCategory { get; set; }
    /// Each report's own menus by "report.menu" ("transactions.dates": "LastYear"), and the days of the Dates menu's Custom,
    /// which all reports share (YYYY-MM-DD; none until one is typed). The accounts picked aren't kept.
    public Dictionary<string, string> ReportMenus { get; set; } = [];
    public string? ReportsFrom { get; set; }
    public string? ReportsTo { get; set; }
    /// Manage: the Hidden section of Categories and the Paused section of Scheduled are open (Chris, 2026-12-04).
    public bool HiddenCategoriesOpen { get; set; } = true;
    public bool PausedSchedulesOpen { get; set; } = true;
    /// The Dashboard: each card's period by its key ("category": "Last12Months"), the cards' order, and the hidden ones.
    /// Per computer, as on the Mac; the accounts a card follows are in the file.
    public Dictionary<string, Period> DashboardPeriods { get; set; } = [];
    public List<string> DashboardOrder { get; set; } = [];
    public List<string> DashboardHidden { get; set; } = [];

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ledger", "settings.json");

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// Missing or unreadable settings fall back to defaults; they're only conveniences.
    public static Prefs Load(string? path = null)
    {
        try { return JsonSerializer.Deserialize<Prefs>(File.ReadAllText(path ?? DefaultPath)) ?? new Prefs(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new Prefs(); }
    }

    /// Written beside the old file and moved over it, so a crash mid-write can't leave half a file. A save that fails (a
    /// read-only file, a full disk) is skipped: preferences are conveniences and must never stop a file opening (R2-W5).
    /// False when it failed.
    public bool Save(string? path = null)
    {
        path ??= DefaultPath;
        var tmp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(tmp); } catch (Exception) { } // only tidying up
            return false;
        }
    }
}
