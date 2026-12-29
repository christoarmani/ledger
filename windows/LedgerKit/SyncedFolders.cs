using System.Text.Json;

namespace LedgerKit;

/// The name Create New File suggests.
public static class NewFile
{
    /// The first of "Sam", "Sam 2", "Sam 3" that no ledger in `folder` has (the Mac's `AppModel.freeName`).
    public static string FreeName(string name, string folder)
    {
        var free = name;
        for (var n = 2; File.Exists(Path.Combine(folder, $"{free}.ldg")); n++) free = $"{name} {n}";
        return free;
    }
}

/// Finds whether a path is inside a folder that a sync service manages (syncing can damage an open SQLite file).
public static class SyncedFolders
{
    /// The service name ("OneDrive", "iCloud Drive", "Dropbox", "Google Drive", "Box") if `path` is inside one of `roots`, else null.
    public static string? ServiceFor(string path, IEnumerable<(string Service, string Root)>? roots = null)
    {
        if (Normalize(path) is not { } full) return null;
        foreach (var (service, root) in roots ?? Roots())
            if (Normalize(root) is { } r && full.StartsWith(r, StringComparison.OrdinalIgnoreCase)) return service;
        return null;
    }

    /// Null for a path Windows can't read (a bad one from Dropbox's info.json): it is skipped, not thrown (R2-W6).
    static string? Normalize(string p)
    {
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)) + Path.DirectorySeparatorChar; }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) { return null; }
    }

    /// This user's sync roots. Only roots that are set are returned.
    public static IEnumerable<(string, string)> Roots()
    {
        foreach (var v in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            if (Environment.GetEnvironmentVariable(v) is { Length: > 0 } od) yield return ("OneDrive", od);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return ("iCloud Drive", Path.Combine(home, "iCloudDrive"));
        yield return ("Dropbox", Path.Combine(home, "Dropbox"));
        yield return ("Google Drive", Path.Combine(home, "Google Drive"));
        yield return ("Google Drive", Path.Combine(home, "My Drive"));
        yield return ("Google Drive", @"G:\My Drive"); // Drive for desktop's own drive letter
        yield return ("Box", Path.Combine(home, "Box"));
        // Dropbox can live elsewhere; its info.json says where.
        foreach (var dir in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData })
            foreach (var p in DropboxPaths(Path.Combine(Environment.GetFolderPath(dir), "Dropbox", "info.json")))
                yield return ("Dropbox", p);
    }

    /// The folders in Dropbox's info.json. A file that isn't laid out as expected (not an object, a path that isn't text)
    /// gives what it can and never throws: New and Open ask this every time (review step 47).
    internal static List<string> DropboxPaths(string infoJson)
    {
        var found = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(infoJson));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return found;
            foreach (var account in doc.RootElement.EnumerateObject())
                if (account.Value.ValueKind == JsonValueKind.Object && account.Value.TryGetProperty("path", out var p)
                    && p.ValueKind == JsonValueKind.String && p.GetString() is { Length: > 0 } s)
                    found.Add(s);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return found;
    }
}
