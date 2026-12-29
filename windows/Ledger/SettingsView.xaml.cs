using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using uniffi.ledger_core;

namespace Ledger;

/// Display is kept per computer; text size is also in the View menu. Backup is wireframe 15, like BackupSettings in
/// mac/Ledger/Backup.swift, and is kept in the .ldg file. The core backs up daily whenever a folder is set, so switching it
/// off clears the folder. This file and About do the same as the File and Help menus.
public sealed partial class SettingsView : UserControl, IFilePage
{
    readonly LedgerFile _file;
    readonly MainWindow _window;
    /// The folder used before the switch was turned off here.
    string? _lastFolder;
    bool _loading;

    LedgerFile IFilePage.File => _file;

    static string Today => Format.Iso(Format.Today);

    internal SettingsView(LedgerFile file, MainWindow window)
    {
        InitializeComponent();
        _file = file;
        _window = window;
        FileRow.Title = Path.GetFileName(file.Path());
        FileRow.Description = Path.GetDirectoryName(file.Path()) ?? "";
        VersionRow.Description = MainWindow.Versions;
        AutomationProperties.SetLiveSetting(UpdateRow.DescriptionText, AutomationLiveSetting.Polite);
        ShowPrefs();
        ShowUpdate();
        Loaded += (_, _) => Reload();
    }

    public string OnOff(bool on) => on ? "On" : "Off";

    // ---- Display ----

    /// Shows what the preferences are now; the View menu changes the text size too.
    internal void ShowPrefs()
    {
        var prefs = App.Current!.Prefs;
        _loading = true;
        AppearanceBox.SelectedIndex = (int)prefs.Appearance;
        SizeBox.SelectedIndex = (int)prefs.TextSize;
        DateBox.SelectedIndex = (int)prefs.DateStyle;
        SidebarBox.SelectedIndex = (int)prefs.SidebarWidth;
        BalanceSwitch.IsOn = prefs.ShowEndingBalance;
        GreenSwitch.IsOn = prefs.GreenDeposits;
        CalendarSwitch.IsOn = prefs.CalendarButtons;
        ReconciledSwitch.IsOn = prefs.ShowReconciledDates;
        ClosedSwitch.IsOn = prefs.ShowClosedAccounts;
        AutoUpdateSwitch.IsOn = prefs.CheckForUpdates;
        _loading = false;
    }

    void Appearance_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) _window.SetAppearance((Appearance)AppearanceBox.SelectedIndex); }
    void Size_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) _window.SetTextSize((TextSize)SizeBox.SelectedIndex); }
    void Date_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) _window.SetDateStyle((DateStyle)DateBox.SelectedIndex); }
    void Sidebar_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) _window.SetSidebarWidth((SidebarWidth)SidebarBox.SelectedIndex); }
    void Balance_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _window.SetShowBalance(BalanceSwitch.IsOn); }
    void Green_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _window.SetRegisterLook(green: GreenSwitch.IsOn); }
    void Calendar_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _window.SetCalendarButtons(CalendarSwitch.IsOn); }
    void Reconciled_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _window.SetShowReconciled(ReconciledSwitch.IsOn); }
    void Closed_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _window.SetShowClosed(ClosedSwitch.IsOn); }

    // ---- Payees, This file and About ----

    /// Opens Manage > Payees (Chris, 2026-12-04: Payees comes back here; Categories doesn't).
    void Payees_Click(object sender, RoutedEventArgs e) => _window.OpenManage(ManageWindow.Payees);
    void BackUp_Click(object sender, RoutedEventArgs e) => _window.BackUp_Click(sender, e);
    void Restore_Click(object sender, RoutedEventArgs e) => _window.Restore_Click(sender, e);
    void Show_Click(object sender, RoutedEventArgs e) => Notice.ShowInFolder(_file.Path());
    void Export_Click(object sender, RoutedEventArgs e) => _window.Export_Click(sender, e);
    void Import_Click(object sender, RoutedEventArgs e) => _window.Import_Click(sender, e);

    /// Asks which period, then deletes once, as one Undo step (Chris, 2026-12-04). Runs only from here; nothing deletes payees
    /// in the background. In Settings > Payees, as on the Mac.
    async void DeleteUnused_Click(object sender, RoutedEventArgs e)
    {
        uint[] periods = [12, 18, 24];
        var period = new RadioButtons { Header = "Delete payees you haven't used in", ItemsSource = periods.Select(m => $"{m} months").ToList(), SelectedIndex = 0 };
        var note = new TextBlock
        {
            Text = "Payees with no entries in that time are removed from the autofill list. Register entries keep their payee. Undo brings them back.",
            TextWrapping = TextWrapping.Wrap,
        };
        var content = new StackPanel { Spacing = 12, Width = 400, Children = { period, note } };
        if (!await Dialogs.Ask(XamlRoot, "Delete Unused Payees", content, "Delete")) return;
        uint deleted;
        try { deleted = _file.DeleteUnusedPayees(periods[Math.Max(0, period.SelectedIndex)], Format.Iso(Format.Today)); }
        catch (LedgerException ex) { await Dialogs.Error(XamlRoot, "Couldn't delete the unused payees", ex); return; }
        _window.FileChanged();
        Reload();
        if (deleted > 0) Notice.Deleted(Format.Count(deleted, "unused payee", "unused payees"), "Register entries keep them.");
    }

    /// The result of a check for updates, or that one is running.
    internal void ShowUpdate()
    {
        var (text, checking, ready) = _window.UpdateState;
        UpdateButton.IsEnabled = !checking;
        UpdateButton.Content = ready ? "Restart Now" : "Check for Updates";
        if (UpdateRow.Description == text) return;
        UpdateRow.Description = text;
        if (text.Length == 0) return; // the line is hidden, so there is nothing to announce
        FrameworkElementAutomationPeer.CreatePeerForElement(UpdateRow.DescriptionText).RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    void AutoUpdate_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _window.SetCheckForUpdates(AutoUpdateSwitch.IsOn); }

    async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_window.UpdateState.Ready) _window.RestartToUpdate_Click(sender, e);
        else await _window.CheckForUpdate(asked: true);
    }

    /// Scrolls to Backup (the sidebar's warning) or About (the Help menu).
    internal void ShowGroup(string group)
    {
        var heading = group == "About" ? AboutHeading : BackupHeading;
        void Scroll() => heading.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0 });
        if (IsLoaded) Scroll();
        else Loaded += (_, _) => DispatcherQueue.TryEnqueue(Scroll); // once it is laid out
    }

    // ---- Backup ----

    public void Reload()
    {
        try
        {
            var status = _file.BackupStatus(Today);
            var folder = _file.Setting("backup.folder");
            var last = status.LastSuccess is { } d ? $"Last automatic backup {Format.Date(d)}{(status.LastSuccessTimeText is { } t ? $" at {t}" : "")}" : "No automatic backup yet";
            BackupRow.Description = $"{last}. {status.KeptNote}.";
            FolderRow.Description = folder ?? "None chosen";
            PayeesText.Text = $"{Format.Count(_file.Payees("").Length, "payee", "payees")} remembered for autofill";
            _loading = true;
            Daily.IsOn = folder is not null;
            _loading = false;
            // The core's one sentence, the same as the sidebar's (N9).
            Problem.Message = status.Problem ?? "";
            Problem.IsOpen = status.Problem is not null;
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, "Couldn't read the settings", e); }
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

    /// A folder that already has another ledger's backups under this file's name is refused (Chris, 2026-12-22): the two would
    /// replace each other. Asked off the screen thread, since a network drive can be slow to answer.
    /// A newly set folder gets today's backup at once, even if another folder had it already, so a problem shows now.
    async void SetFolder(string? folder)
    {
        if (folder is not null)
        {
            var (asked, taken) = (_file, false);
            try { taken = await Dialogs.Wait(XamlRoot, "Checking the folder…", () => asked.OtherLedgerIn(folder)); }
            catch (LedgerException) { } // the backup below meets the same trouble, and Reload shows it
            if (taken)
            {
                if (await Dialogs.Confirm(XamlRoot, $"This folder already has backups of another ledger called “{Path.GetFileNameWithoutExtension(_file.Path())}”.",
                        "Choose a different folder so they don’t replace each other.", "Choose Another Folder…")) await ChooseFolder();
                else Reload(); // the switch goes back too
                return;
            }
        }
        try
        {
            _file.SetSetting("backup.folder", folder);
            _file.SetSetting("backup.last_auto_date", null);
            // Off the screen thread, behind the busy dialog if it takes more than a moment (review step 15).
            var (file, today) = (_file, Today);
            if (folder is not null)
                try { await Dialogs.Wait(XamlRoot, "Backing up…", () => file.DailyBackupIfDue(today)); } catch (LedgerException) { } // kept in the file and shown by Reload
        }
        catch (LedgerException e) { _ = Dialogs.Error(XamlRoot, "Couldn't change the backup folder", e); }
        _window.RefreshSidebar();
        Reload();
    }
}
