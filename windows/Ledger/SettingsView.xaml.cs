using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using uniffi.ledger_core;

namespace Ledger;

/// Wireframe 15, like BackupSettings in mac/Ledger/Backup.swift. The settings are kept in the .ldg file. The core backs up
/// daily whenever a folder is set, so switching it off clears the folder.
public sealed partial class SettingsView : UserControl, IFilePage
{
    readonly LedgerFile _file;
    readonly Action _changed;
    /// The folder used before the switch was turned off here.
    string? _lastFolder;
    bool _loading;

    LedgerFile IFilePage.File => _file;

    static string Today => Format.Iso(DateOnly.FromDateTime(DateTime.Today));

    /// `changed` updates the sidebar's backup line.
    internal SettingsView(LedgerFile file, Action changed, Action backUpNow, Action restore)
    {
        InitializeComponent();
        _file = file;
        _changed = changed;
        BackUpButton.Click += (_, _) => backUpNow();
        RestoreButton.Click += (_, _) => restore();
        Loaded += (_, _) => Reload();
    }

    public void Reload()
    {
        try
        {
            var status = _file.BackupStatus(Today);
            var folder = _file.Setting("backup.folder");
            LastText.Text = (status.LastSuccess is { } d ? $"Last automatic backup {Format.Date(d)}" : "No automatic backup yet") + ". The last 30 are kept.";
            FolderText.Text = folder ?? "Not chosen";
            _loading = true;
            Daily.IsOn = folder is not null;
            DailyText.Text = Daily.IsOn ? "On" : "Off";
            _loading = false;
            var problem = folder is null ? null
                : status.LastError ?? (status.Warning ? status.DaysSince is { } n ? $"No backup for {n} days" : "Not backed up yet" : null);
            Problem.Message = problem ?? "";
            Problem.IsOpen = problem is not null;
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, e); }
    }

    async void Daily_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (!Daily.IsOn)
        {
            _lastFolder = _file.Setting("backup.folder");
            SetFolder(null);
        }
        else if (_lastFolder is not null) SetFolder(_lastFolder);
        else await ChooseFolder();
    }

    async void Choose_Click(object sender, RoutedEventArgs e) => await ChooseFolder();

    /// Cancel leaves everything as it was, the switch too.
    async Task ChooseFolder()
    {
        var picker = new FolderPicker(XamlRoot.ContentIslandEnvironment.AppWindowId) { CommitButtonText = "Choose" };
        if (await picker.PickSingleFolderAsync() is { } result) SetFolder(result.Path);
        else Reload();
    }

    /// A newly set folder gets today's backup at once, even if another folder had it already, so a problem shows now.
    void SetFolder(string? folder)
    {
        try
        {
            _file.SetSetting("backup.folder", folder);
            _file.SetSetting("backup.last_auto_date", null);
            try { _file.DailyBackupIfDue(Today); } catch (LedgerException) { } // kept in the file and shown by Reload
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, e); }
        _changed();
        Reload();
    }
}
