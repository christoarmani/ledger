using System.Runtime.InteropServices;
using LedgerKit;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using uniffi.ledger_core;
using Windows.ApplicationModel.DataTransfer;

namespace Ledger;

/// A page of the open file that can read itself again in place.
interface IFilePage
{
    LedgerFile File { get; }
    void Reload();
}

/// The shell (wireframe 2): menu bar, sidebar, main area. Owns the open file.
public sealed partial class MainWindow : Window
{
    LedgerFile? _file;
    DateOnly _today = Format.Today;
    readonly DispatcherQueueTimer _dateTimer;
    long? _dragId;
    /// The date changed, and the page on screen hasn't been read again since.
    bool _pageIsOld;
    /// This window is the one in front.
    bool _isActive;
    /// Reconcile changed the file: the page is read again when this window is next in front, not on every tick (R3-W8).
    bool _readOnActivate;
    Prefs Prefs => App.Current!.Prefs;
    XamlRoot Root => Content.XamlRoot;

    public MainWindow()
    {
        InitializeComponent();
        Nav.PreviewKeyDown += Nav_PreviewKeyDown;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Bar);
        Look.Apply(this);
        AppWindow.SetIcon(ExtraWindow.Icon);
        const uint getIcon = 0x7F; // WM_GETICON
        const nint big = 1; // ICON_BIG
        ExtraWindow.SharedIcon = Microsoft.UI.Win32Interop.GetIconIdFromIcon(SendMessage(WinRT.Interop.WindowNative.GetWindowHandle(this), getIcon, big, 0));
        Bar.IconSource = ExtraWindow.IconSource();
        PlaceWindow();
        Cols.Use(Prefs.TextSize);
        Format.DateStyle = Prefs.DateStyle;
        Nav.OpenPaneLength = PaneLength(Prefs.SidebarWidth);
        ShowPrefs();
        Notice.Attach(this, NoticeBar, () => Undo_Click(this, new RoutedEventArgs()), resize =>
        {
            if (Main.Content is AccountView view) view.KeepEnd(resize);
            else resize();
        });

        ((FrameworkElement)Content).Loaded += (_, _) =>
        {
            SetMinimumSize();
            var scale = Root.RasterizationScale;
            Root.Changed += (root, _) =>
            {
                if (root.RasterizationScale == scale) return;
                scale = root.RasterizationScale;
                SetMinimumSize();
            };
        };

        // NavigationView adds its own line above the footer when the accounts scroll. The footer already starts with one.
        // Squashed, not collapsed: the control sets Visibility itself.
        Nav.Loaded += (_, _) =>
        {
            if (Named(Nav, "VisualItemsSeparator") is { } line) { line.MaxHeight = 0; line.Margin = new Thickness(0); }
            // Scrolled to the end, the last account keeps clear of the footer's line (Chris, 2026-12-04).
            if (Named(Nav, "MenuItemsHost") is { } items) items.Margin = new Thickness(0, 0, 0, 8);
        };

        foreach (var p in ReportsWindow.Pages) ReportsMenu.Items.Add(MenuItem(p.Title, () => OpenReports(p.Key)));

        // Schedules and the daily backup also run when the date changes while the app is open.
        _dateTimer = DispatcherQueue.CreateTimer();
        _dateTimer.Interval = TimeSpan.FromMinutes(1);
        _dateTimer.Tick += async (_, _) =>
        {
            var now = Format.Today;
            if (_file is null) return;
            if (now != _today)
            {
                _today = now;
                await RunDailyTasks();
                _pageIsOld = true;
                Refresh(reloadView: false);
            }
            // Nobody asked to leave the page, so a half-typed entry or an open dialog isn't disturbed: the page is read again after it.
            // Without the cursor unless this window is in front: taking it would bring the window over Manage (R2-W4).
            // After Reconcile's ticks it waits until this window is in front again (R3-W8).
            if (_pageIsOld && (_isActive || !_readOnActivate) && !Dialog.IsOpen && Main.Content is not AccountView { IsChanged: true }) Refresh(focus: _isActive);
        };
        _dateTimer.Start();
        Activated += (_, e) =>
        {
            _isActive = e.WindowActivationState != WindowActivationState.Deactivated;
            if (_isActive) UpdateMenus(); // Account and Manage follow what is open and selected in the other windows
            if (!_isActive || !_readOnActivate) return;
            _readOnActivate = false;
            if (_pageIsOld && !Dialog.IsOpen && Main.Content is not AccountView { IsChanged: true }) Refresh();
        };
        // The X, Alt+F4 and the taskbar. Close() itself doesn't come here.
        AppWindow.Closing += (_, e) => e.Cancel = !MayCloseNow();
        Closed += (_, _) => { _dateTimer.Stop(); CloseManage(); _file?.Dispose(); _file = null; SavePlace(); };
    }

    WindowPlacer _place = null!;

    /// Where the window was last closed; 1200 × 800 the first time.
    void PlaceWindow() => _place = new WindowPlacer(AppWindow, Prefs.Window, new Windows.Graphics.SizeInt32(1200, 800));

    void SavePlace()
    {
        Prefs.Window = _place.Place;
        Prefs.Save();
    }

    /// The part of a control's template with this name.
    static FrameworkElement? Named(DependencyObject o, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c is FrameworkElement e && e.Name == name) return e;
            if (Named(c, name) is { } found) return found;
        }
        return null;
    }

    /// Reopens the last file, or shows the first-run screen.
    public async void Start()
    {
        // Dialogs need a XamlRoot; wait until the window's content has loaded.
        if (Content is FrameworkElement { IsLoaded: false } root)
        {
            var loaded = new TaskCompletionSource();
            root.Loaded += (_, _) => loaded.TrySetResult();
            await loaded.Task;
        }
        if (Prefs.CheckForUpdates) _ = CheckForUpdate(asked: false);
        if (Prefs.LastFile is not { } last) { ShowWelcome(null); return; }
        UpdateMenus(); // no file yet
        _opening = true;
        try
        {
            // Off the screen thread, as Import is: a sleeping network drive can take a minute to answer. Nothing else has the
            // file until it is open.
            var file = await Dialogs.Wait(Root, $"Opening {Path.GetFileName(last)}…", () => File.Exists(last) ? LedgerFile.Open(last) : null);
            _opening = false;
            if (file is null) ShowWelcome($"Couldn't find {last}. Open it from its new place, or create a new file.");
            else await Use(file);
        }
        catch (LedgerException e) { ShowWelcome($"{Path.GetFileName(last)}: {e.Message}"); }
        finally { _opening = false; }
    }

    /// The last file is being opened at launch. The window can't be closed meanwhile.
    bool _opening;

    /// Keeps the window big enough for the sidebar and every page at the current text size. AppWindow sizes are in
    /// physical pixels and include the frame. Never more than the screen has room for.
    void SetMinimumSize()
    {
        if (AppWindow.Presenter is not OverlappedPresenter p) return;
        var scale = Root.RasterizationScale;
        var screen = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var frame = AppWindow.Size.Width - AppWindow.ClientSize.Width;
        var width = Math.Min(screen.Width, (int)Math.Ceiling((Nav.OpenPaneLength + Cols.MinWidth) * scale) + frame);
        var height = Math.Min(screen.Height, (int)Math.Ceiling(640 * scale));
        p.PreferredMinimumWidth = width;
        p.PreferredMinimumHeight = height;
        // The minimum only limits later resizing, so a window that is already too small is grown here.
        var size = AppWindow.Size;
        if (p.State == OverlappedPresenterState.Restored && (size.Width < width || size.Height < height))
            AppWindow.Resize(new Windows.Graphics.SizeInt32(Math.Max(size.Width, width), Math.Max(size.Height, height)));
    }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
        SetForegroundWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id));
    }

    /// The window's own title too: the taskbar and Alt+Tab show it.
    void SetTitle(string title) => AppWindow.Title = Bar.Title = title;

    // ---- Files ----

    void ShowWelcome(string? note)
    {
        CloseManage();
        _file?.Dispose();
        _file = null;
        _shown = null;
        SetTitle("Ledger");
        Nav.IsPaneVisible = false;
        Nav.MenuItems.Clear();
        Main.Content = new WelcomeView(note, () => Import_Click(this, new RoutedEventArgs()), () => NewFile_Click(this, new RoutedEventArgs()), () => OpenFile_Click(this, new RoutedEventArgs()));
        UpdateMenus();
    }

    async Task Use(LedgerFile file)
    {
        CloseManage();
        _file?.Dispose();
        _file = file;
        _shown = null;
        _jumpedTo = null;
        // Transfer Money's last From, To and date, and a new entry's date, were the other file's (the Mac since R3-15).
        TransferMoneyDialog.Forget();
        AccountView.LastNewDate = null;
        Nav.SelectedItem = null;
        Prefs.LastFile = file.Path();
        Prefs.Save();
        SetTitle($"Ledger — {Path.GetFileName(file.Path())}");
        Nav.IsPaneVisible = true;
        _today = Format.Today;
        await RunDailyTasks();
        Refresh(); // nothing is selected yet, so it shows the Dashboard
    }

    /// The page a file opens on, and where the app goes when the page on screen is gone (Chris, 2026-12-05, as on the Mac).
    void SelectDashboard() => Nav.SelectedItem = Nav.MenuItems.OfType<NavigationViewItem>().First(i => Equals(i.Tag, DashboardTag));

    const string DashboardTag = "dashboard";

    /// The Dashboard's Add transaction and Ctrl+N: the first account's new row, or a new account when there is none.
    internal void AddTransaction()
    {
        if (Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => i.Tag is long) is { } first) Nav.SelectedItem = first;
        else NewAccount();
    }

    internal void NewAccount() => NewAccount_Click(this, new RoutedEventArgs());

    /// A Dashboard row: the entry in its register.
    internal void GoToEntry(long accountId, long txnId) => GoTo(accountId, txnId);

    async void NewFile_Click(object sender, RoutedEventArgs e)
    {
        // A dialog open in Manage would be cancelled by this one's (Dialog.ShowAsync), so nothing happens until it's closed.
        if (QuestionOpen() || !await MayCloseFile() || await PickNewFile("Create New File", "Create") is not { } path) return;
        try { await Use(LedgerFile.Create(path)); }
        catch (LedgerException ex) { await Dialogs.Error(Root, "Couldn't create the file", ex); }
    }

    /// Where to put a new file, after the synced-folder warning. Never an existing file.
    async Task<string?> PickNewFile(string title, string button)
    {
        // The picker starts in the Ledger folder, which is made for it if need be, and taken away again if nothing went in it.
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Ledger");
        var made = !Directory.Exists(folder);
        Directory.CreateDirectory(folder);
        var picker = new FileSavePicker(AppWindow.Id)
        {
            SuggestedFolder = folder,
            SuggestedFileName = NewFile.FreeName(Environment.UserName, folder),
            DefaultFileExtension = ".ldg",
            Title = title,
            CommitButtonText = button,
            // An existing file is never replaced, so the picker mustn't offer to (review step 42); the message below says so.
            ShowOverwritePrompt = false,
        };
        picker.FileTypeChoices.Add("Ledger file", [".ldg"]);
        var result = await picker.PickSaveFileAsync();
        var usedFolder = result is not null && string.Equals(Path.GetDirectoryName(result.Path), folder, StringComparison.OrdinalIgnoreCase);
        if (made && !usedFolder && !Directory.EnumerateFileSystemEntries(folder).Any())
        {
            try { Directory.Delete(folder); }
            catch (IOException) { } // only tidying up
        }
        if (result is null || QuestionOpen()) return null; // opened in another window while the picker was up
        if (!await SyncedFolderOk(result.Path, $"{button} Anyway")) return null;
        if (File.Exists(result.Path))
        {
            await Dialogs.Message(Root, "File already exists", $"{Path.GetFileName(result.Path)} already exists. Use File → Open File to open it, or pick another name.");
            return null;
        }
        return result.Path;
    }

    /// From picking the export to the new file being opened or thrown away. The window can't be closed meanwhile.
    bool _importing;

    /// The new file replaces the open one only after the balance check. Cancel deletes it.
    internal async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_importing || QuestionOpen() || !await MayCloseFile()) return;
        _importing = true;
        try { await Import(); }
        finally { _importing = false; }
    }

    async Task Import()
    {
        var picker = new FileOpenPicker(AppWindow.Id) { Title = "Choose the Quicken Export (QIF)", CommitButtonText = "Choose" };
        picker.FileTypeFilter.Add(".qif");
        if (await picker.PickSingleFileAsync() is not { } qif || QuestionOpen()) return;
        if (await PickNewFile("Save Your New Ledger File", "Save") is not { } path) return;
        ImportResult imported;
        try { imported = await Dialogs.Wait(Root, "Importing…", () => LedgerCoreMethods.ImportQif(qif.Path, path, null, Format.Iso(Format.Today))); }
        catch (Exception ex) { await Dialogs.Error(Root, "Couldn't import this export", ex); return; } // any kind: the export can hold anything

        var check = new ImportCheckDialog(Root, imported.Report);
        while (await check.ShowAsync() != ContentDialogResult.Primary)
        {
            if (check.AnythingTyped && !await Dialogs.Confirm(Root, "Stop importing?", $"The new file {Path.GetFileName(path)} will be deleted. Your Quicken export isn't changed.", "Stop Importing", "Keep Checking")) continue;
            imported.File.Dispose(); // closes it, so it can be deleted
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Dialogs.Error(Root, "Couldn't delete the new file", ex); }
            return;
        }
        try { foreach (var id in check.ClosedAccounts) imported.File.SetAccountClosed(id, true); }
        catch (LedgerException ex) { await Dialogs.Error(Root, "Couldn't close the accounts", ex); }
        try { foreach (var (kind, ids) in check.Regrouped) imported.File.SetAccountKind(ids, kind); }
        catch (LedgerException ex) { await Dialogs.Error(Root, "Couldn't move the accounts", ex); }
        await Use(imported.File);
    }

    async void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (QuestionOpen()) return;
        var picker = new FileOpenPicker(AppWindow.Id) { CommitButtonText = "Open" };
        picker.FileTypeFilter.Add(".ldg");
        if (await picker.PickSingleFileAsync() is not { } result) return;
        // Asked again: the picker holds only this window, so a dialog may have been opened in Manage meanwhile. Opening the file
        // would close Manage, and what was typed in it, without asking.
        if (QuestionOpen() || IsOpenFile(result.Path)) return;
        if (!await SyncedFolderOk(result.Path, "Open Anyway")) return;
        // Asked once a file is picked, so cancelling the picker leaves a half-typed entry and Import Statement windows alone.
        if (!await MayCloseFile()) return;
        try { await Use(LedgerFile.Open(result.Path)); }
        catch (LedgerException ex) { await Dialogs.Error(Root, "Couldn't open this file", ex); }
    }

    /// Back to the welcome screen, which the next launch shows too (as on the Mac). A half-typed entry and Import Statement
    /// lines are asked about first; Manage, Reports, Reconcile and Import Statement close with the file.
    async void CloseFile_Click(object sender, RoutedEventArgs e)
    {
        if (_file is null || QuestionOpen() || !await MayCloseFile()) return;
        Prefs.LastFile = null;
        Prefs.Save();
        ShowWelcome(null);
        Notice.FileChanged(); // no Undo without a file
    }

    internal async void BackUp_Click(object sender, RoutedEventArgs e)
    {
        if (_file is null) return;
        var picker = new FileSavePicker(AppWindow.Id)
        {
            // Not the automatic backup's name: those are cleaned up after 30.
            SuggestedFileName = $"Backup {Format.Iso(Format.Today)}",
            DefaultFileExtension = ".ldg",
            CommitButtonText = "Back Up",
        };
        picker.FileTypeChoices.Add("Ledger file", [".ldg"]);
        if (await picker.PickSaveFileAsync() is not { } result) return;
        if (IsOpenFile(result.Path))
        {
            await Dialogs.Message(Root, "Pick another name", "That's the file you have open. A backup needs its own name or folder.");
            return;
        }
        var file = _file;
        try { await Dialogs.Wait(Root, "Backing up…", () => { file.BackupTo(result.Path); return true; }); }
        catch (LedgerException ex) { await Dialogs.Error(Root, "Couldn't back up", ex); return; }
        Notice.Saved("Backed up", $"Saved as {result.Path}.", result.Path);
    }

    /// Wireframe 16: one row per split line. The form comes back when the save dialog is cancelled, and says why when the export fails.
    internal async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_file is not { } file) return;
        var today = Format.Today;
        var accounts = file.Accounts();
        var account = new ComboBox { Header = "Account", HorizontalAlignment = HorizontalAlignment.Stretch };
        account.Items.Add("All accounts");
        foreach (var a in accounts) account.Items.Add(Format.AccountName(a.Name, a.Closed));
        account.SelectedIndex = 0;
        var from = new TextBox { Header = "From", Text = Format.Date(new DateOnly(today.Year, 1, 1)) };
        var to = new TextBox { Header = "To", Text = Format.Date(new DateOnly(today.Year, 12, 31)) };
        DateOnly first = default, last = default;
        var form = Dialogs.FormDialog(Root, "Export CSV", "Export…", () =>
        {
            if (Format.ParseDate(from.Text, today) is not { } f || Format.ParseDate(to.Text, today) is not { } t) return $"Enter the dates as {Format.DateHint}.";
            (first, last) = (f, t);
            return f > t ? "The From date is after the To date." : null;
        }, account, DateButton.Beside(from), DateButton.Beside(to));
        while (await form.ShowAsync() == ContentDialogResult.Primary)
        {
            var one = account.SelectedIndex > 0 ? accounts[account.SelectedIndex - 1] : null;
            var name = one?.Name ?? Path.GetFileNameWithoutExtension(file.Path());
            var picker = new FileSavePicker(AppWindow.Id)
            {
                SuggestedFileName = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)),
                DefaultFileExtension = ".csv",
                CommitButtonText = "Export",
            };
            picker.FileTypeChoices.Add("CSV file", [".csv"]);
            if (await picker.PickSaveFileAsync() is not { } result) continue;
            if (IsOpenFile(result.Path)) { form.Error.Text = "That's the file you have open. Pick another name."; continue; }
            try
            {
                var rows = file.ExportCsv(result.Path, one?.Id, Format.Iso(first), Format.Iso(last));
                Notice.Saved("Exported", $"{Format.Count(rows, "row", "rows")} saved as {result.Path}.", result.Path);
                return;
            }
            catch (LedgerException ex) { form.Error.Text = $"Couldn't export. {ex.Message}"; }
        }
    }

    /// The core copies the current file aside first. Entries due since the backup are then made again.
    internal async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (_file is null) return;
        var picker = new FileOpenPicker(AppWindow.Id) { CommitButtonText = "Restore" };
        // A sleeping network drive isn't waited for: the picker then starts where it last was.
        if (_file.Setting("backup.folder") is { } folder)
        {
            var there = Task.Run(() => Directory.Exists(folder));
            if (await Task.WhenAny(there, Task.Delay(1000)) == there && there.Result) picker.SuggestedFolder = folder;
        }
        picker.FileTypeFilter.Add(".ldg");
        if (await picker.PickSingleFileAsync() is not { } result) return;
        if (IsOpenFile(result.Path))
        {
            await Dialogs.Message(Root, "Pick a backup", "That's the file you have open.");
            return;
        }
        // Asked once a backup is picked, so cancelling the picker leaves a half-typed entry and Import Statement windows alone.
        if (!await MayCloseFile() || _file is null) return;
        var name = Path.GetFileNameWithoutExtension(_file.Path());
        if (!await Dialogs.Confirm(Root, $"Restore from “{Path.GetFileName(result.Path)}”?",
            $"This replaces everything in {name}. Your current file is copied beside it first (“{name} before-restore …”), so you can go back to it.", "Restore")) return;
        var file = _file;
        try { await Dialogs.Wait(Root, "Restoring…", () => { file.Restore(result.Path); return true; }); }
        catch (LedgerException ex) { await Dialogs.Error(Root, "Couldn't restore", ex); Refresh(); return; }
        _jumpedTo = null;
        Main.Content = null; // nothing on screen is from this file any more
        foreach (var w in _statements.Values.ToList()) w.Close(); // its lines were checked against the file before the restore
        _statements.Clear();
        await RunDailyTasks();
        Refresh();
    }

    internal bool IsOpenFile(string path) => string.Equals(path, _file?.Path(), StringComparison.OrdinalIgnoreCase);

    /// Warns when the file is in a synced folder. True to go ahead.
    async Task<bool> SyncedFolderOk(string path, string goAhead) =>
        SyncedFolders.ServiceFor(path) is not { } service || await Dialogs.Confirm(Root, $"This folder is synced by {service}",
            $"Syncing can damage a Ledger file while it is open. Keep your file in a folder that isn't synced, such as the Ledger folder in your user folder. Backups can still go to any folder.",
            goAhead, "Choose Another Folder");

    /// Launch and date-change jobs: scheduled entries and the daily backup. Delete Unused Payees runs only from Settings > Payees.
    async Task RunDailyTasks()
    {
        if (_file is null) return;
        // Before the question the sidebar and Dashboard are this file's, not the last one's.
        await Dialogs.EnterDueSchedules(Root, _file, _today, asking: () => Refresh(reloadView: false));
        BackUpIfDue();
    }

    /// The daily backup, after the page is up and off the screen thread: a sleeping network drive can take a minute to answer
    /// (review step 15). It is woken first without the file's lock, so the window can use the file meanwhile, as on the Mac.
    /// A failure is recorded by the core and shown in the sidebar.
    async void BackUpIfDue()
    {
        if (_file is not { } file) return;
        var today = Format.Iso(_today);
        string? folder;
        try
        {
            // Whether today's backup is done is the core's to say; this only needs the folder to wake.
            folder = file.Setting("backup.folder");
            if (folder is null) return;
        }
        catch (LedgerException) { return; }
        await Task.Run(() => Directory.Exists(folder));
        if (_file != file) return; // another file was opened meanwhile
        try { await Task.Run(() => file.DailyBackupIfDue(today)); }
        catch (LedgerException) { }
        catch (ObjectDisposedException) { return; } // closed just now
        if (_file == file) ShowBackupStatus();
    }

    // ---- Sidebar ----

    /// Rebuilds the sidebar from the file and keeps the current selection. `reloadView` also rebuilds the main
    /// area; the register passes false after its own changes, since it reloads itself and keeps its place.
    /// A change made from Settings: menus, sidebar and the page itself.
    internal void FileChanged() => Refresh(reloadView: false);

    /// `focus` false: the page on screen reloads without taking the cursor (a change made in Manage).
    void Refresh(bool reloadView = true, bool reloadManage = true, bool focus = true, ReconcileWindow? from = null)
    {
        Notice.FileChanged();
        UpdateMenus();
        if (_file is null) return;
        if (Main.Content is AccountView register && register.OpenFile == _file) register.FollowClr();
        if (reloadManage) _manage?.Reload();
        _reports?.Reload();
        // Reconcile windows read the reconcile again (Undo, an edit in the register), except the one the change came from,
        // which keeps its scroll place and selection.
        foreach (var w in _reconciles.Values.ToList()) if (w != from) w.Reload(_file.Accounts().FirstOrDefault(a => a.Id == w.AccountId)?.Name);
        // Import Statement reads the payee and category names again, keeping what was filled in: when it is next in front,
        // so a Reconcile tick doesn't pay for it.
        foreach (var w in _statements.Values) w.NamesChanged();
        var selected = (Nav.SelectedItem as NavigationViewItem)?.Tag;
        var accounts = _file.Accounts().Where(a => Prefs.ShowClosedAccounts || !a.Closed || a.Id == _jumpedTo).ToList();
        // Only balances changed (a save, a tick, a Clr click): the items stay and only their numbers change (review step 33).
        var shape = string.Join("\n", accounts.Select(a => $"{a.Id}|{a.Name}|{a.Kind}|{a.Closed}|{a.LastReconciledOn}").Prepend($"{Prefs.ShowReconciledDates}|{Format.DateStyle}"));
        if (shape == _sidebarShape && _file == _sidebarFile)
        {
            foreach (var a in accounts) if (_balances.TryGetValue(a.Id, out var shown)) ShowBalance(shown, a, _file.EndingBalance(a.Id));
            ShowNetWorth();
            ShowBackupStatus(settings: false);
            if (reloadView && (Nav.SelectedItem as NavigationViewItem)?.Tag is { } tag) ShowPage(tag, force: true, focus: focus);
            return;
        }
        _sidebarShape = shape;
        _sidebarFile = _file;
        _balances.Clear();
        Nav.MenuItems.Clear();
        Nav.MenuItems.Add(new NavigationViewItem { Content = "Dashboard", Tag = DashboardTag, Icon = new FontIcon { Glyph = "\uF0E2" } });
        foreach (var (title, kinds) in new[] { ("Spending", new[] { AccountKind.Checking, AccountKind.Cash }), ("Savings", [AccountKind.Savings]), ("Credit", [AccountKind.Credit]) })
        {
            var group = accounts.Where(a => kinds.Contains(a.Kind)).ToList();
            if (group.Count == 0) continue;
            if (Nav.MenuItems.Count > 0) Nav.MenuItems.Add(new NavigationViewItemSeparator());
            Nav.MenuItems.Add(new NavigationViewItemHeader { Content = title });
            foreach (var a in group) Nav.MenuItems.Add(AccountItem(a));
        }

        ShowNetWorth();
        ShowBackupStatus(settings: false);

        // The backup line has no tag, so nothing selected mustn't match it.
        var keep = selected is null ? null : Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => Equals(i.Tag, selected));
        _reselecting = true;
        if (keep is not null) Nav.SelectedItem = keep;
        _reselecting = false;
        // The page on screen is gone (its account was closed or deleted) or nothing was shown yet.
        if (keep is null) { Main.Content = null; _shown = null; _pageIsOld = false; SelectDashboard(); }
        else if (reloadView) ShowPage(keep.Tag, force: true, focus: focus);
    }

    /// What the sidebar's account items were made from, and their balance text by account.
    string? _sidebarShape;
    LedgerFile? _sidebarFile;
    readonly Dictionary<long, (TextBlock Text, NavigationViewItem Item)> _balances = [];

    /// Also what a screen reader says for the item, which otherwise reads its class name: "Checking, balance 1,234.56,
    /// reconciled 12/1/2026".
    void ShowBalance((TextBlock Text, NavigationViewItem Item) shown, Account a, long cents)
    {
        shown.Text.Text = Format.Money(cents);
        shown.Text.Style = cents < 0 ? TextStyles.Negative : null;
        var reconciled = Prefs.ShowReconciledDates && a.LastReconciledOn is { } r ? $", reconciled {Format.Date(r)}" : "";
        AutomationProperties.SetName(shown.Item, $"{Format.AccountName(a.Name, a.Closed)}, balance {shown.Text.Text}{reconciled}");
    }

    /// The bottom of the sidebar: the core's net worth, every open account's ending balance (so credit cards count against
    /// it). Closed accounts never count, shown or not (N6).
    void ShowNetWorth()
    {
        var cents = _file!.NetWorth();
        NetWorthText.Text = Format.Money(cents);
        NetWorthText.Style = cents < 0 ? TextStyles.Negative : null;
        AutomationProperties.SetName(NetWorthText, $"Net worth {NetWorthText.Text}");
    }

    /// The sidebar's backup line, only there when something needs doing. `settings` also reads the Settings page again.
    void ShowBackupStatus(bool settings = true)
    {
        if (_file is null) return;
        // The core's one sentence, the same as Settings' (N9).
        var problem = _file.BackupStatus(Format.Iso(_today)).Problem;
        BackupItem.Visibility = problem is not null ? Visibility.Visible : Visibility.Collapsed;
        BackupText.Text = problem ?? "";
        AutomationProperties.SetName(BackupItem, BackupText.Text);
        if (settings && Main.Content is SettingsView page) page.Reload();
    }

    NavigationViewItem AccountItem(Account a)
    {
        // Indented under the group name. The -14 cancels the space NavigationViewItem reserves on the right.
        var grid = new Grid { ColumnSpacing = 8, Margin = new Thickness(12, 0, -14, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        grid.Children.Add(new TextBlock { Text = Format.AccountName(a.Name, a.Closed), TextTrimming = TextTrimming.CharacterEllipsis });
        var balance = new TextBlock();
        Grid.SetColumn(balance, 1);
        grid.Children.Add(balance);
        if (Prefs.ShowReconciledDates && a.LastReconciledOn is { } r)
        {
            var rec = new TextBlock { Text = $"Reconciled {Format.Date(r)}", Style = TextStyles.SecondaryCaption };
            Grid.SetRow(rec, 1);
            Grid.SetColumnSpan(rec, 2);
            grid.Children.Add(rec);
        }
        var item = new NavigationViewItem { Content = grid, Tag = a.Id, CanDrag = true, AllowDrop = true, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        _balances[a.Id] = (balance, item);
        ShowBalance(_balances[a.Id], a, _file!.EndingBalance(a.Id));
        if (a.Closed) item.Opacity = 0.6;
        item.DragStarting += (_, e) => { _dragId = a.Id; e.Data.SetText(a.Name); e.Data.RequestedOperation = DataPackageOperation.Move; };
        item.DragOver += (_, e) => e.AcceptedOperation = _dragId is { } d && d != a.Id ? DataPackageOperation.Move : DataPackageOperation.None;
        item.Drop += (_, _) => MoveAccount(a.Id);

        // Made when it is opened, not with every sidebar item.
        var menu = new MenuFlyout();
        menu.Opening += (_, _) => { if (menu.Items.Count == 0) FillAccountMenu(menu, a); };
        item.ContextFlyout = menu;
        return item;
    }

    void FillAccountMenu(MenuFlyout menu, Account a)
    {
        menu.Items.Add(MenuItem("Edit Account…", () => EditAccount(a)));
        if (a.Kind == AccountKind.Credit && !a.Closed) menu.Items.Add(MenuItem("Import Statement…", () => ImportStatement(a.Id)));
        menu.Items.Add(MenuItem("Move Accounts…", MoveAccounts));
        menu.Items.Add(MenuItem(a.Closed ? "Reopen Account" : "Close Account", () => ToggleClosed(a)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MenuItem("New Account…", () => NewAccount_Click(this, new RoutedEventArgs())));
    }

    void ToggleClosed(Account a) => Mutate(a.Closed ? "Couldn't reopen the account" : "Couldn't close the account", f => f.SetAccountClosed(a.Id, !a.Closed));

    /// The account whose register is on screen: what the Account menu acts on.
    Account? ShownAccount() => Main.Content is AccountView v ? _file?.Accounts().FirstOrDefault(a => a.Id == v.AccountId) : null;

    void EditShown_Click(object sender, RoutedEventArgs e) { if (!QuestionOpen() && ShownAccount() is { } a) EditAccount(a); }
    void CloseShown_Click(object sender, RoutedEventArgs e) { if (!QuestionOpen() && ShownAccount() is { } a) ToggleClosed(a); }

    /// The Reconcile window of the account on screen comes forward and does what its own button does.
    void Reconcile_Click(object sender, RoutedEventArgs e)
    {
        if (QuestionOpen() || ShownAccount() is not { } a || !_reconciles.TryGetValue(a.Id, out var w)) return;
        w.BringToFront();
        w.Press((string)((FrameworkElement)sender).Tag);
    }

    void MergePayee_Click(object sender, RoutedEventArgs e)
    {
        if (QuestionOpen() || _manage is not { } m) return;
        m.BringToFront();
        m.MergePayee();
    }

    void HideCategory_Click(object sender, RoutedEventArgs e)
    {
        if (QuestionOpen() || _manage is not { } m) return;
        m.BringToFront();
        m.ToggleHidden();
    }

    static MenuFlyoutItem MenuItem(string text, Action click)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => click();
        return item;
    }

    /// Drop: the dragged account goes just before the one it was dropped on.
    void MoveAccount(long targetId)
    {
        if (_dragId is not { } moving || _file is null) return;
        _dragId = null;
        var ids = Entries.MoveBefore(_file.Accounts().Select(a => a.Id), moving, targetId);
        Mutate("Couldn't move the account", f => f.ReorderAccounts(ids));
    }

    // Rebuilding the sidebar clears and restores the selection; that alone must not rebuild the main area.
    bool _reselecting;
    object? _shown;

    async void Nav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer == BackupItem) await OpenSettings("Backup");
    }

    // ---- Manage window ----

    ManageWindow? _manage;

    void Manage_Click(object sender, RoutedEventArgs e) => OpenManage((string)((FrameworkElement)sender).Tag);

    /// From the Manage menu, and Settings > Payees for the Payees page: the one Manage window, at a page.
    internal void OpenManage(string page)
    {
        if (_file is not { } file) return;
        if (_manage is null)
        {
            _manage = new ManageWindow(file, ManageChanged, () => Undo_Click(this, new RoutedEventArgs()), GoToFromManage, Root.RasterizationScale);
            var opened = _manage;
            opened.WhenClosed(() => { if (_manage == opened) _manage = null; });
        }
        _manage.Open(page);
    }

    void CloseManage()
    {
        var m = _manage;
        _manage = null;
        m?.Close();
        var r = _reports;
        _reports = null;
        r?.Close();
        foreach (var w in _reconciles.Values.ToList()) w.Close();
        _reconciles.Clear();
        foreach (var w in _statements.Values.ToList()) w.Close();
        _statements.Clear();
    }

    // ---- Reports window ----

    ReportsWindow? _reports;

    /// From the Reports menu: the one Reports window, at a report. It closes with the file, like Manage.
    /// The one Reports window, at a page.
    void OpenReports(string page)
    {
        if (_file is not { } file) return;
        if (_reports is null)
        {
            _reports = new ReportsWindow(file, () => Undo_Click(this, new RoutedEventArgs()), Root.RasterizationScale);
            var opened = _reports;
            opened.WhenClosed(() => { if (_reports == opened) _reports = null; });
        }
        _reports.Open(page);
    }

    // ---- Import Statement windows ----

    /// One per card, like Reconcile (plans/statement-import-windows-handoff.md, S-1).
    readonly Dictionary<long, StatementWindow> _statements = [];

    /// File > Import Statement…, the card register's button, the sidebar's menu, or a CSV dropped on the register (`path`).
    /// A card's window already open comes forward instead.
    internal async void ImportStatement(long accountId, string? path = null)
    {
        if (_file is not { } file || file.Accounts().FirstOrDefault(a => a.Id == accountId) is not { Kind: AccountKind.Credit, Closed: false } card) return;
        if (_statements.TryGetValue(accountId, out var open))
        {
            open.BringToFront();
            if (path is not null && !string.Equals(path, open.Path, StringComparison.OrdinalIgnoreCase)) open.DroppedAnother(path);
            return;
        }
        if (path is null)
        {
            var picker = new FileOpenPicker(AppWindow.Id) { Title = "Choose the Card Statement (CSV)", CommitButtonText = "Choose" };
            picker.FileTypeFilter.Add(".csv");
            if (await picker.PickSingleFileAsync() is not { } csv) return;
            path = csv.Path;
            if (_file != file || _statements.ContainsKey(accountId)) return; // changed while the picker was up
        }
        StatementWindow? made = null;
        made = new StatementWindow(file, accountId, card.Name, path, () => ReconcileChanged(null), () => Undo_Click(this, new RoutedEventArgs()), Root.RasterizationScale);
        made.WhenClosed(() => { if (_statements.GetValueOrDefault(accountId) == made) _statements.Remove(accountId); });
        _statements[accountId] = made;
        made.BringToFront();
    }

    void ImportStatement_Click(object sender, RoutedEventArgs e)
    {
        if (Main.Content is AccountView view) ImportStatement(view.AccountId);
    }

    // ---- Reconcile windows ----

    /// One per account, open while its reconcile is (Chris, 2026-12-06).
    readonly Dictionary<long, ReconcileWindow> _reconciles = [];

    /// From the register's Reconcile, once the reconcile is started: its window, or the one already open brought forward.
    void OpenReconcile(long accountId, string name)
    {
        if (_file is not { } file) return;
        if (!_reconciles.TryGetValue(accountId, out var w))
        {
            ReconcileWindow? made = null;
            made = new ReconcileWindow(file, accountId, name, () => ReconcileChanged(made), () => Undo_Click(this, new RoutedEventArgs()),
                (id, edit) => ShowFromReconcile(accountId, id, edit), Root.RasterizationScale);
            made.WhenClosed(() => { if (_reconciles.GetValueOrDefault(accountId) == made) _reconciles.Remove(accountId); });
            _reconciles[accountId] = w = made;
        }
        w.BringToFront();
    }

    /// A tick, Mark All, Done…: the sidebar changes at once and the page behind when this window is next in front: reading a
    /// 50,000-entry register or the Dashboard again took 150–180 ms a tick (R3-W8). The Reconcile window stays in front.
    void ReconcileChanged(ReconcileWindow? from)
    {
        _pageIsOld = true;
        _readOnActivate = true;
        Refresh(reloadView: false, focus: false, from: from);
    }

    /// Reconcile's Show in Register and Edit…: the register is in this window, so it comes forward, asking about a
    /// half-typed entry first. The reconcile stays open in its window.
    async void ShowFromReconcile(long accountId, long txnId, bool edit)
    {
        BringToFront();
        if (!await MayLeave()) return;
        GoTo(accountId, txnId);
        if (edit && Main.Content is AccountView v) v.JumpToEdit = true;
    }

    /// A change in the Manage window. The register is read again unless an entry is half-typed; then once it's done (the date timer).
    void ManageChanged()
    {
        _pageIsOld = true;
        // Manage stays in front: the register reloads without taking the cursor, which would bring this window forward.
        Refresh(reloadView: Main.Content is not AccountView { IsChanged: true }, reloadManage: false, focus: false);
    }

    /// Scheduled's Go to Transaction: the register is in this window, so it comes forward, asking about a half-typed entry first.
    async void GoToFromManage(long accountId, long txnId)
    {
        BringToFront();
        if (await MayLeave()) GoTo(accountId, txnId);
    }

    /// Tab and Shift+Tab move down and up the list of pages as the arrow keys do, opening each (W3-11, Chris 2026-12-05).
    /// Past the first or last, Tab leaves the list as usual. Enter goes to the account's register (W6-27).
    void Nav_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.OriginalSource is not NavigationViewItem from) return;
        if (e.Key == Windows.System.VirtualKey.Enter && from.Tag is long account) { e.Handled = true; GoToRegister(account); return; }
        if (e.Key != Windows.System.VirtualKey.Tab) return;
        var items = Nav.MenuItems.OfType<NavigationViewItem>().ToList();
        var at = items.IndexOf(from);
        if (at < 0) return;
        var back = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var next = at + (back ? -1 : 1);
        if (next < 0 || next >= items.Count) return;
        e.Handled = true;
        var item = items[next];
        Nav.SelectedItem = item;
        item.Focus(FocusState.Keyboard);
        // A register puts the cursor in its new row once it loads; the cursor stays here, so Tab can go on.
        if (Main.Content is FrameworkElement { IsLoaded: false } page)
        {
            void Back(object s, RoutedEventArgs a) { page.Loaded -= Back; DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => item.Focus(FocusState.Keyboard)); }
            page.Loaded += Back;
        }
    }

    /// Enter on an account in the list: its register is opened, if it isn't yet, and gets the keyboard.
    async void GoToRegister(long accountId)
    {
        if (!Equals(accountId, _shown))
        {
            if (!await MayLeave()) return;
            _reselecting = true;
            Nav.SelectedItem = Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => Equals(i.Tag, accountId));
            _reselecting = false;
            ShowPage(accountId);
        }
        (Main.Content as AccountView)?.TakeKeyboard();
    }

    async void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_reselecting || (args.SelectedItem as NavigationViewItem)?.Tag is not { } tag || Equals(tag, _shown)) return;
        if (await MayLeave()) { ShowPage(tag); return; }
        _reselecting = true;
        Nav.SelectedItem = Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => Equals(i.Tag, _shown));
        _reselecting = false;
    }

    /// Asks about a half-typed entry before the register is replaced. False to stay, with the cursor back in the entry.
    async Task<bool> MayLeave()
    {
        if (Main.Content is not AccountView view || await view.MayClose()) return true;
        if (!Dialog.IsOpen) view.FocusEdit(); // open: a second X while being asked
        return false;
    }

    void ShowPage(object tag, bool force = false, bool focus = true)
    {
        if (_file is null || (!force && Equals(tag, _shown))) return;
        _shown = tag;
        _pageIsOld = false;
        var file = _file;
        Main.Content = tag switch
        {
            long id when file.Accounts().FirstOrDefault(a => a.Id == id) is { } a => Main.Content is AccountView v && v.AccountId == id && v.OpenFile == file && v.Kind == a.Kind
                ? Kept(v, a.Name, focus)
                : new AccountView(file, a, () => Refresh(reloadView: false), () => Undo_Click(this, new RoutedEventArgs()), GoTo, OpenReconcile, ImportStatement),
            "settings" => Keep(file, () => new SettingsView(file, this)),
            DashboardTag => Keep(file, () => new DashboardView(file, this)),
            _ => null,
        };
        UpdateMenus(); // File > Import Statement follows the page
    }

    /// The register on screen is kept too, so Undo doesn't move it to the bottom, clear its search or leave Reconcile (review step 16).
    static AccountView Kept(AccountView view, string name, bool focus)
    {
        view.Refresh(name, focus);
        return view;
    }

    /// A page already on screen is kept, so Undo doesn't lose its tab, search or selection.
    T Keep<T>(LedgerFile file, Func<T> make) where T : class, IFilePage
    {
        if (Main.Content is not T page || page.File != file) return make();
        page.Reload();
        return page;
    }

    /// The account last jumped to; listed in the sidebar even if it is closed.
    long? _jumpedTo;

    /// Shows an entry in its register.
    void GoTo(long accountId, long txnId)
    {
        _jumpedTo = accountId;
        Refresh(reloadView: false);
        _reselecting = true;
        Nav.SelectedItem = Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => Equals(i.Tag, accountId));
        _reselecting = false;
        Main.Content = null; // a new register, without the search that found the entry
        ShowPage(accountId, force: true);
        if (Main.Content is AccountView v) v.JumpTo = txnId;
    }

    // ---- Accounts ----

    internal static readonly (string Text, AccountKind Kind)[] AccountTypes =
        [("Checking", AccountKind.Checking), ("Savings", AccountKind.Savings), ("Credit Card", AccountKind.Credit), ("Cash", AccountKind.Cash)];

    /// Changes the type of several accounts at once, so a whole import can be sorted into groups.
    void MoveAccounts_Click(object sender, RoutedEventArgs e) => MoveAccounts();

    async void MoveAccounts()
    {
        if (_file is null) return;
        Account[] accounts;
        try { accounts = [.. _file.Accounts().Where(a => Prefs.ShowClosedAccounts || !a.Closed)]; }
        catch (LedgerException ex) { await Dialogs.Error(Root, "Couldn't read the accounts", ex); return; }
        var boxes = new List<CheckBox>();
        var all = new CheckBox { Content = "Select all" };
        all.Click += (_, _) => { var on = all.IsChecked == true; foreach (var b in boxes) b.IsChecked = on; };
        // Under a heading for each type, in the sidebar's order.
        var list = new StackPanel();
        foreach (var kind in new[] { AccountKind.Checking, AccountKind.Cash, AccountKind.Savings, AccountKind.Credit })
        {
            var group = accounts.Where(a => a.Kind == kind).ToList();
            if (group.Count == 0) continue;
            list.Children.Add(new TextBlock
            {
                Text = AccountTypes.First(t => t.Kind == kind).Text,
                Style = TextStyles.Get("BodyStrongTextBlockStyle"),
                Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 12, 0, 4),
            });
            foreach (var a in group)
            {
                var b = new CheckBox { Content = Format.AccountName(a.Name, a.Closed), Tag = a.Id };
                b.Click += (_, _) => all.IsChecked = boxes.All(x => x.IsChecked == true) ? true : boxes.Any(x => x.IsChecked == true) ? null : false;
                boxes.Add(b);
                list.Children.Add(b);
            }
        }
        var to = new ComboBox { Header = "Move to", ItemsSource = AccountTypes.Select(t => t.Text).ToList(), SelectedIndex = 1, HorizontalAlignment = HorizontalAlignment.Stretch };
        long[] Ticked() => [.. boxes.Where(b => b.IsChecked == true).Select(b => (long)b.Tag)];
        if (!await Dialogs.Form(Root, "Move Accounts", "Move", () => Ticked().Length == 0 ? "Tick the accounts to move." : null,
            all, new ScrollViewer { Content = list, MaxHeight = 320 }, to)) return;
        Mutate("Couldn't move the accounts", f => f.SetAccountKind(Ticked(), AccountTypes[to.SelectedIndex].Kind));
    }

    async void NewAccount_Click(object sender, RoutedEventArgs e)
    {
        if (_file is not { } file || !await MayLeave()) return;
        var name = new TextBox { Header = "Name" };
        var kind = new ComboBox { Header = "Type", ItemsSource = AccountTypes.Select(t => t.Text).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (await Dialogs.Form(Root, "New Account", "Create", () =>
        {
            if (name.Text.Trim().Length == 0) return "Enter a name.";
            file.CreateAccount(name.Text, AccountTypes[kind.SelectedIndex].Kind);
            return null;
        }, name, kind)) Refresh();
    }

    /// Name and type together, as on the Mac. The type decides which group the account is listed in.
    async void EditAccount(Account a)
    {
        if (_file is not { } file || !await MayLeave()) return;
        var name = new TextBox { Header = "Name", Text = a.Name };
        name.Loaded += (_, _) => name.SelectAll();
        var kind = new ComboBox { Header = "Type", ItemsSource = AccountTypes.Select(t => t.Text).ToList(), SelectedIndex = Array.FindIndex(AccountTypes, t => t.Kind == a.Kind), HorizontalAlignment = HorizontalAlignment.Stretch };
        if (await Dialogs.Form(Root, "Edit Account", "Save", () =>
        {
            if (name.Text.Trim().Length == 0) return "Enter a name.";
            if (name.Text != a.Name) file.RenameAccount(a.Id, name.Text);
            if (AccountTypes[kind.SelectedIndex].Kind != a.Kind) file.SetAccountKind([a.Id], AccountTypes[kind.SelectedIndex].Kind);
            return null;
        }, name, kind)) Refresh();
    }

    /// Runs one change against the file, shows a core error under `failed` if it fails, then refreshes, which rebuilds the register.
    /// Undo asks its own question about a half-typed entry: saving it would make it the change that is undone.
    async void Mutate(string failed, Action<LedgerFile> change, bool ask = true)
    {
        if (_file is null || ask && !await MayLeave()) return;
        try { change(_file); }
        catch (LedgerException e) { await Dialogs.Error(Root, failed, e); }
        Refresh();
    }

    // ---- Menus ----

    void UpdateMenus()
    {
        ManageScheduledItem.IsEnabled = ManagePayeesItem.IsEnabled = ManageCategoriesItem.IsEnabled = _file is not null;
        foreach (var item in ReportsMenu.Items) item.IsEnabled = _file is not null;
        NewAccountItem.IsEnabled = MoveAccountsItem.IsEnabled = CloseFileItem.IsEnabled = BackUpItem.IsEnabled = RestoreItem.IsEnabled = ExportItem.IsEnabled = _file is not null;
        UndoItem.IsEnabled = _file?.CanUndo() ?? false;
        // Only with a card's register on screen.
        ImportStatementItem.IsEnabled = Main.Content is AccountView { Kind: AccountKind.Credit } view
            && _file?.Accounts().FirstOrDefault(a => a.Id == view.AccountId) is { Closed: false };

        var shown = ShownAccount();
        EditAccountItem.IsEnabled = CloseAccountItem.IsEnabled = shown is not null;
        CloseAccountItem.Text = shown is { Closed: true } ? "Reopen Account" : "Close Account";
        var reconcile = shown is null ? null : _reconciles.GetValueOrDefault(shown.Id);
        MarkAllItem.IsEnabled = StatementDetailsItem.IsEnabled = FinishLaterItem.IsEnabled = CancelReconcileItem.IsEnabled = reconcile is not null;
        MarkAllItem.Text = reconcile?.AllTicked == true ? "Unmark All" : "Mark All";
        MergePayeeItem.IsEnabled = _manage?.HasPayee == true;
        var hidden = _manage?.CategoryHidden;
        HideCategoryItem.IsEnabled = hidden is not null;
        HideCategoryItem.Text = hidden == true ? "Unhide Category" : "Hide Category";
    }

    /// From the menu, Ctrl+Z and the bar. It would throw away a half-typed entry, so it asks first.
    async void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (Dialog.IsOpen || _file?.CanUndo() != true) return;
        if (Main.Content is AccountView { IsChanged: true } view)
        {
            BringToFront(); // Ctrl+Z in Manage: the question is in this window
            if (!await Dialogs.Confirm(Root, "Undo and lose this entry?", "The entry you're typing hasn't been saved.", "Undo")) { view.FocusEdit(); return; }
        }
        Mutate("Couldn't undo", f => f.Undo(), ask: false);
    }

    void Exit_Click(object sender, RoutedEventArgs e)
    {
        if (MayCloseNow()) Close();
    }

    /// False when a half-typed entry has to be asked about first; the window then closes itself unless the answer is Cancel.
    bool MayCloseNow()
    {
        if (_importing || _opening) { BringToFront(); return false; }
        if (QuestionOpen()) return false;
        var leave = MayCloseFile();
        if (leave.IsCompletedSuccessfully) return leave.Result;
        AskThenClose(leave);
        return false;
    }

    async void AskThenClose(Task<bool> leave)
    {
        if (await leave) Close();
    }

    /// Before the file goes (close, Exit, Restart Now, another file, Restore): a half-typed entry, then each Import Statement
    /// window with lines filled in, which comes forward and asks "Discard this import?" as its own close button does.
    /// Closing it from here skipped that question.
    async Task<bool> MayCloseFile()
    {
        if (Main.Content is AccountView { IsChanged: true }) BringToFront(); // the question is here; a minimized window can be closed from the taskbar
        if (!await MayLeave()) return false;
        foreach (var w in _statements.Values.ToList()) if (!await w.MayDiscard()) return false;
        return true;
    }

    /// A question open in another window (Reconcile's adjustment, Manage, Import Statement) would go unanswered, so nothing
    /// happens until it is: its window comes forward, so the click isn't silently ignored when it is behind or minimized.
    bool QuestionOpen()
    {
        if (!Dialog.IsOpen) return false;
        if (ExtraWindows.FirstOrDefault(w => w.Content?.XamlRoot is { } r && r == Dialog.OpenIn) is { } owner) owner.BringToFront();
        else BringToFront();
        return true;
    }

    /// Text size is in the View menu and in Settings; both show what Prefs has.
    void ShowPrefs()
    {
        // All off first: checking one that was checked before, and lost it to another by a click, does nothing.
        foreach (var item in new[] { SizeSmall, SizeMedium, SizeLarge }) item.IsChecked = false;
        (Prefs.TextSize switch { TextSize.Small => SizeSmall, TextSize.Large => SizeLarge, _ => SizeMedium }).IsChecked = true;
        GreenItem.IsChecked = Prefs.GreenDeposits;
        ReconciledItem.IsChecked = Prefs.ShowReconciledDates;
        ClosedItem.IsChecked = Prefs.ShowClosedAccounts;
        (Main.Content as SettingsView)?.ShowPrefs();
    }

    void TextSize_Click(object sender, RoutedEventArgs e) => SetTextSize(Enum.Parse<TextSize>((string)((FrameworkElement)sender).Tag));

    void ShowGreen_Click(object sender, RoutedEventArgs e) => SetGreenDeposits(GreenItem.IsChecked);

    void ShowReconciled_Click(object sender, RoutedEventArgs e) => SetShowReconciled(ReconciledItem.IsChecked);

    /// Hiding closed accounts can take away the register on screen, so a half-typed entry is asked about first.
    async void ShowClosed_Click(object sender, RoutedEventArgs e)
    {
        var show = ClosedItem.IsChecked;
        if (!await MayLeave()) { ShowPrefs(); return; } // the click has already changed the check
        SetShowClosed(show);
    }

    internal void SetShowClosed(bool show)
    {
        Prefs.ShowClosedAccounts = show;
        Prefs.Save();
        ShowPrefs();
        Refresh();
    }

    /// Light, dark or as Windows, at once in every open window and a dialog open in another one.
    internal void SetAppearance(Appearance appearance)
    {
        if (appearance == Prefs.Appearance) return;
        Prefs.Appearance = appearance;
        Prefs.Save();
        foreach (var w in ExtraWindows.Append<Window>(this)) Look.Apply(w);
        Dialog.FollowLook();
    }

    /// Every other window that is open.
    IEnumerable<ExtraWindow> ExtraWindows => ((IEnumerable<ExtraWindow?>)[_manage, _reports, .. _reconciles.Values, .. _statements.Values]).OfType<ExtraWindow>();

    static double PaneLength(SidebarWidth width) => width switch { SidebarWidth.Narrow => 220, SidebarWidth.Wide => 290, _ => 260 };

    internal void SetSidebarWidth(SidebarWidth width)
    {
        Prefs.SidebarWidth = width;
        Prefs.Save();
        Nav.OpenPaneLength = PaneLength(width);
        SetMinimumSize(); // the window must still fit the sidebar and the register
    }

    internal void SetShowReconciled(bool show)
    {
        Prefs.ShowReconciledDates = show;
        Prefs.Save();
        ShowPrefs();
        Refresh(reloadView: false);
    }

    /// From the View menu the register can be on screen, perhaps with a half-typed entry, so its rows are only coloured again.
    internal void SetGreenDeposits(bool green)
    {
        Prefs.GreenDeposits = green;
        Prefs.Save();
        ShowPrefs();
        (Main.Content as AccountView)?.Recolour();
        _reports?.Reload(); // its amounts are green too
    }

    /// The register is made again when it is next shown, and each dialog reads it when it opens.
    internal void SetCalendarButtons(bool show)
    {
        Prefs.CalendarButtons = show;
        Prefs.Save();
    }

    internal void SetShowBalance(bool show)
    {
        Prefs.ShowEndingBalance = show;
        Prefs.Save();
    }

    /// Saved per computer; rebuilds the register at the new size. Settings has no list, so it stays as it is.
    internal async void SetTextSize(TextSize size)
    {
        if (size == Prefs.TextSize) return;
        if (!await MayLeave()) { ShowPrefs(); return; } // the click has already checked the new size
        Prefs.TextSize = size;
        Prefs.Save();
        ShowPrefs();
        Cols.Use(size);
        SetMinimumSize();
        _manage?.Rebuild();
        _reports?.Rebuild();
        foreach (var w in _reconciles.Values) w.Rebuild();
        foreach (var w in _statements.Values) w.Resize();
        if (_shown is not { } tag || Main.Content is SettingsView) return;
        Main.Content = null; // column widths are read once, so nothing on screen is kept
        ShowPage(tag, force: true);
    }

    /// Saved per computer; rebuilds the sidebar with the new dates. Only Settings changes it, so no entry is half-typed.
    internal void SetDateStyle(DateStyle style)
    {
        if (style == Prefs.DateStyle) return;
        Prefs.DateStyle = Format.DateStyle = style;
        Prefs.Save();
        Refresh();
    }

    /// Settings changed something the sidebar shows.
    internal void RefreshSidebar() => Refresh(reloadView: false);

    /// Opens Settings at one of its groups. False when there's no open file, which Settings needs, or a half-typed entry is kept.
    async Task<bool> OpenSettings(string group)
    {
        if (_file is null) return false;
        if (Main.Content is not SettingsView)
        {
            if (!await MayLeave()) return false;
            _reselecting = true;
            Nav.SelectedItem = SettingsItem;
            _reselecting = false;
            ShowPage(SettingsItem.Tag);
        }
        (Main.Content as SettingsView)?.ShowGroup(group);
        return true;
    }

    internal static string Versions => $"Version {AppVersion}, core {LedgerCoreMethods.CoreVersion()}";

    async void About_Click(object sender, RoutedEventArgs e)
    {
        if (!await OpenSettings("About") && _file is null) Notice.Show("Ledger for Windows", Versions);
    }

    // ---- Updates ----

    internal static string? AppVersion => typeof(MainWindow).Assembly.GetName().Version?.ToString(3);

    readonly Updater _updater = new();

    /// What Settings → About says about updates.
    internal (string Text, bool Checking, bool Ready) UpdateState { get; private set; } = (NotChecked, false, false);

    /// Before any check has said something.
    static string NotChecked => App.Current!.Prefs.CheckForUpdates ? "Ledger also checks when it starts" : "";

    /// Settings > About: whether launch looks for an update. It counts from the next launch.
    internal void SetCheckForUpdates(bool check)
    {
        var said = UpdateState.Text != NotChecked;
        Prefs.CheckForUpdates = check;
        Prefs.Save();
        if (!said) ShowUpdate(NotChecked, UpdateState.Checking);
    }

    void ShowUpdate(string text, bool checking = false)
    {
        UpdateState = (text, checking, _updater.Ready is not null);
        CheckUpdatesItem.IsEnabled = !checking;
        (Main.Content as SettingsView)?.ShowUpdate();
    }

    async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (await OpenSettings("About")) await CheckForUpdate(asked: true);
        else if (_file is null)
        {
            await CheckForUpdate(asked: true);
            if (_updater.Ready is null) Notice.Show("Check for updates", UpdateState.Text);
        }
    }

    /// Finds and downloads a newer release, then offers to restart. At launch a failure isn't worth showing: the next launch
    /// tries again. When asked, Settings → About says what happened.
    internal async Task CheckForUpdate(bool asked)
    {
        var before = UpdateState.Text;
        ShowUpdate("Checking for updates…", checking: true);
        var problem = await _updater.Check();
        // An update found earlier is still on offer if this check failed.
        var ready = _updater.Ready is { } u ? $"Ledger {u.TargetFullRelease.Version} is ready to install." : null;
        UpdateBar.IsOpen = ready is not null;
        UpdateBar.Title = ready ?? "";
        ShowUpdate(ready ?? (problem is null ? $"You have the latest version, {AppVersion}." : asked ? problem : before));
    }

    internal async void RestartToUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updater.Ready is null || _importing || QuestionOpen() || !await MayCloseFile()) return;
        try { _updater.InstallAfterClose(); }
        catch (Exception ex) { await Dialogs.Error(Root, "Couldn't start the update", ex); return; }
        Close();
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hwnd);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint hwnd, uint message, nint w, nint l);
}
