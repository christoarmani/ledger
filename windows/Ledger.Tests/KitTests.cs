using LedgerKit;
using uniffi.ledger_core;

/// Format.DateStyle is one setting for the whole app, so the tests that change it or read dates don't run side by side.
[Collection("Format.DateStyle")]
public class FormatTests
{
    [Theory]
    [InlineData(0, "0.00")]
    [InlineData(5, "0.05")]
    [InlineData(-1, "-0.01")]
    [InlineData(123456, "1,234.56")]
    [InlineData(-84217, "-842.17")]
    [InlineData(100000000, "1,000,000.00")]
    [InlineData(long.MinValue, "-92,233,720,368,547,758.08")]
    public void Money(long cents, string text) => Assert.Equal(text, Format.Money(cents));

    /// Counts and month names stay in Ledger's own style when the PC's region writes 1.234 and Dezember (review step 18).
    [Fact]
    public void CountsAndMonthsIgnoreTheRegion()
    {
        var was = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
        try
        {
            Assert.Equal("1 payee", Format.Count(1, "payee", "payees"));
            Assert.Equal("0 payees", Format.Count(0, "payee", "payees"));
            Assert.Equal("1,234 payees", Format.Count(1234, "payee", "payees"));
            Assert.Equal("December 2026", Format.Month(new DateOnly(2026, 12, 4)));
            Assert.Equal("Mar", Format.Month(new DateOnly(2026, 3, 1), "MMM"));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = was; }
    }

    /// The small rules every register and list shares (review step 29).
    [Fact]
    public void ColumnTexts()
    {
        Assert.Equal(("842.17", ""), Format.Columns(-84217));
        Assert.Equal(("", "1,234.56"), Format.Columns(123456));
        Assert.Equal(("", ""), Format.Columns(0));
        Assert.Equal(("0.00", ""), Format.Columns(0, zeroIsPayment: true));
        Assert.Equal(("", "5.00"), Format.Columns(500, zeroIsPayment: true));
        Assert.Equal("Old Savings (closed)", Format.AccountName("Old Savings", closed: true));
        Assert.Equal("Checking", Format.AccountName("Checking", closed: false));
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today), Format.Today);
    }

    [Theory]
    [InlineData("11/30/2026", "2026-11-30")]
    [InlineData("1/4/27", "2027-01-04")]
    [InlineData(" 2/29/2028 ", "2028-02-29")]
    [InlineData("3/5", "2027-03-05")] // the nearest 5 March to 1 December 2026
    [InlineData("2027/1/4", "2027-01-04")]
    [InlineData("99999999999/1/4", null)]
    [InlineData("2/29/2027", null)]
    [InlineData("13/1/2026", null)]
    [InlineData("12/1/2026x", null)]
    [InlineData("12-1-2026", null)]
    [InlineData("", null)]
    public void ParseDate(string text, string? iso) =>
        Assert.Equal(iso, Format.ParseDate(text, new DateOnly(2026, 12, 1)) is { } d ? Format.Iso(d) : null);

    /// The edges of a typed date (review step 51): no year near New Year, a two-digit year far ahead, and 29 February.
    [Theory]
    [InlineData("12/30", "2027-01-02", "2026-12-30")]
    [InlineData("1/3", "2026-12-30", "2027-01-03")]
    [InlineData("2/29", "2027-01-10", "2028-02-29")]
    [InlineData("1/4/99", "2026-12-04", "1999-01-04")]
    [InlineData("1/4/36", "2026-12-04", "2036-01-04")]
    [InlineData("2/29/2028", "2026-12-04", "2028-02-29")]
    [InlineData("2/29/2027", "2026-12-04", null)]
    [InlineData("2/29/2100", "2026-12-04", null)]
    public void DateEdges(string text, string today, string? iso) =>
        Assert.Equal(iso, Format.ParseDate(text, DateOnly.ParseExact(today, "yyyy-MM-dd")) is { } d ? Format.Iso(d) : null);

    /// With the year first, three short parts are YY/M/D.
    [Theory]
    [InlineData("1/2/26", "2001-02-26")]
    [InlineData("26/3/7", "2026-03-07")]
    [InlineData("1/2/2026", "2026-01-02")]
    public void DateEdgesYearFirst(string text, string iso)
    {
        Format.DateStyle = DateStyle.YearFirst;
        try { Assert.Equal(iso, Format.ParseDate(text, new DateOnly(2026, 12, 4)) is { } d ? Format.Iso(d) : null); }
        finally { Format.DateStyle = DateStyle.Short; }
    }

    /// The register's amount fields use the core's parser.
    [Theory]
    [InlineData("1,234.56", 123456L)]
    [InlineData("(12.00)", -1200L)]
    [InlineData("-5", -500L)]
    [InlineData("12.5", 1250L)]
    [InlineData("abc", null)]
    public void ParseMoney(string text, long? cents) => Assert.Equal(cents, LedgerCoreMethods.ParseMoney(text));

    [Fact]
    public void Dates()
    {
        Assert.Equal("11/30/2026", Format.Date("2026-11-30"));
        Assert.Equal("1/4/2027", Format.Date("2027-01-04"));
        Assert.Equal("2027-01-04", Format.Iso(new DateOnly(2027, 1, 4)));
    }

    [Theory]
    [InlineData(DateStyle.Short, "1/4/2027", "3/5/27", "2027-03-05")]
    [InlineData(DateStyle.Padded, "01/04/2027", "03/05/27", "2027-03-05")]
    [InlineData(DateStyle.YearFirst, "2027/01/04", "27/3/5", "2027-03-05")]
    [InlineData(DateStyle.YearFirst, "2027/01/04", "3/5/2027", "2027-03-05")]
    [InlineData(DateStyle.YearFirst, "2027/01/04", "3/5", "2027-03-05")]
    public void DateStyles(DateStyle style, string shown, string typed, string iso)
    {
        var today = new DateOnly(2026, 12, 1);
        Format.DateStyle = style;
        try
        {
            Assert.Equal(shown, Format.Date("2027-01-04"));
            Assert.Equal(new DateOnly(2027, 1, 4), Format.ParseDate(shown, today));
            Assert.Equal(iso, Format.Iso(Format.ParseDate(typed, today)!.Value));
        }
        finally { Format.DateStyle = DateStyle.Short; }
    }
}

[Collection("Format.DateStyle")]
public class MessageTests
{
    /// The core's date follows Settings > Date format; nothing else in a message changes (W6-43).
    [Theory]
    [InlineData(DateStyle.Short, "12/8/2026")]
    [InlineData(DateStyle.Padded, "12/08/2026")]
    [InlineData(DateStyle.YearFirst, "2026/12/08")]
    public void TheEntrysDateIsShownAsChosen(DateStyle style, string shown)
    {
        Format.DateStyle = style;
        try
        {
            Assert.Equal($"Delete it in Checking (entry dated {shown}) first.", Format.Message("Delete it in Checking (entry dated 2026-12-08) first."));
            foreach (var other in new[] { "Backup of 2026-12-08 failed.", "(entry dated 2026-13-45)", "" }) Assert.Equal(other, Format.Message(other));
        }
        finally { Format.DateStyle = DateStyle.Short; }
    }
}

public class NewFileTests
{
    [Fact]
    public void TheFirstFreeName()
    {
        var folder = Directory.CreateTempSubdirectory("ledger-names").FullName;
        try
        {
            Assert.Equal("Sam", NewFile.FreeName("Sam", folder));
            File.WriteAllText(Path.Combine(folder, "Sam.ldg"), "");
            Assert.Equal("Sam 2", NewFile.FreeName("Sam", folder));
            File.WriteAllText(Path.Combine(folder, "Sam 2.ldg"), "");
            Assert.Equal("Sam 3", NewFile.FreeName("Sam", folder));
        }
        finally { Directory.Delete(folder, true); }
    }
}

public class SyncedFolderTests
{
    static readonly (string, string)[] Roots = [("OneDrive", @"C:\Users\sam\OneDrive"), ("Dropbox", @"D:\Dropbox\")];

    [Theory]
    [InlineData(@"C:\Users\sam\OneDrive\Ledger\Sam.ldg", "OneDrive")]
    [InlineData(@"c:\users\SAM\onedrive\Sam.ldg", "OneDrive")]
    [InlineData(@"D:\Dropbox\Sam.ldg", "Dropbox")]
    [InlineData(@"C:\Users\sam\OneDriveOther\Sam.ldg", null)]
    [InlineData(@"C:\Users\sam\Ledger\Sam.ldg", null)]
    public void ServiceFor(string path, string? service) => Assert.Equal(service, SyncedFolders.ServiceFor(path, Roots));

    /// Google Drive and Box are among this user's roots; a root Windows can't read is skipped (R2-W6).
    [Fact]
    public void GoogleDriveBoxAndBadRoots()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal("Box", SyncedFolders.ServiceFor(Path.Combine(home, "Box", "Sam.ldg")));
        Assert.Equal("Google Drive", SyncedFolders.ServiceFor(Path.Combine(home, "My Drive", "Sam.ldg")));
        Assert.Equal("Google Drive", SyncedFolders.ServiceFor(@"G:\My Drive\Ledger\Sam.ldg"));
        Assert.Equal("Dropbox", SyncedFolders.ServiceFor(@"D:\Dropbox\Sam.ldg", [("Bad", "C:\\a\0b"), ("Dropbox", @"D:\Dropbox")]));
    }

    [Theory]
    [InlineData("""{"personal": {"path": "D:/Dropbox"}, "business": {"path": "E:/Work Dropbox"}}""", "D:/Dropbox|E:/Work Dropbox")]
    [InlineData("""[1, 2]""", "")]
    [InlineData("""{"personal": {"path": 5}, "business": {"path": "E:/B"}}""", "E:/B")]
    [InlineData("""{"personal": "D:/Dropbox"}""", "")]
    [InlineData("""{"personal": {"path": null}}""", "")]
    [InlineData("""not json""", "")]
    [InlineData("", "")]
    public void DropboxInfoNeverThrows(string json, string paths)
    {
        var file = Path.Combine(Path.GetTempPath(), $"ledger-dropbox-{Guid.NewGuid()}.json");
        try
        {
            File.WriteAllText(file, json);
            Assert.Equal(paths, string.Join("|", SyncedFolders.DropboxPaths(file)));
        }
        finally { File.Delete(file); }
    }
}

public class PrefsTests
{
    [Fact]
    public void RoundTripAndBadFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ledger-prefs-{Guid.NewGuid()}.json");
        try
        {
            new Prefs { LastFile = @"C:\x\Sam.ldg", TextSize = TextSize.Large, DateStyle = DateStyle.YearFirst, Appearance = Appearance.Dark, CheckForUpdates = false, ShowClosedAccounts = true, ShowEndingBalance = false, ShowReconciledDates = false,
                Window = new WindowPlace(-1910, 20, 1500, 900, true), ReportMenus = { ["transactions.dates"] = "AllDates" }, ReportsFrom = "2026-01-01" }.Save(path);
            var p = Prefs.Load(path);
            Assert.Equal(("AllDates", "2026-01-01", null), (p.ReportMenus["transactions.dates"], p.ReportsFrom, p.ReportsTo)); // the reports' menus (W7-5)
            Assert.Equal(new WindowPlace(-1910, 20, 1500, 900, true), p.Window);
            Assert.Equal((@"C:\x\Sam.ldg", TextSize.Large, true, false, false), (p.LastFile, p.TextSize, p.ShowClosedAccounts, p.ShowEndingBalance, p.ShowReconciledDates));
            Assert.Equal(DateStyle.YearFirst, p.DateStyle);
            Assert.Equal((Appearance.Dark, false), (p.Appearance, p.CheckForUpdates));
            File.WriteAllText(path, "{}"); // saved before the setting existed
            Assert.Equal(DateStyle.Short, Prefs.Load(path).DateStyle);
            Assert.Equal(Appearance.System, Prefs.Load(path).Appearance); // follows Windows until one is chosen
            Assert.True(Prefs.Load(path).ShowEndingBalance);
            Assert.True(Prefs.Load(path).ShowReconciledDates);
            Assert.True(Prefs.Load(path).CheckForUpdates);
            Assert.False(Prefs.Load(path).CalendarButtons); // off until asked for
            File.WriteAllText(path, """{ "CalendarButtons": true }"""); // from when they started on: they stay
            Assert.True(Prefs.Load(path).CalendarButtons);
            File.WriteAllText(path, "{}");
            Assert.Null(Prefs.Load(path).Window); // the first time: 1200 × 800
            File.WriteAllText(path, "{ not json");
            Assert.Null(Prefs.Load(path).LastFile);
            // Half written (the PC went off while saving), empty, or a value of the wrong kind: the defaults, never a crash
            // (review step 51).
            new Prefs { LastFile = "Sam.ldg", TextSize = TextSize.Large }.Save(path);
            var whole = File.ReadAllText(path);
            File.WriteAllText(path, whole[..(whole.Length / 2)]);
            Assert.Equal((null, TextSize.Medium), (Prefs.Load(path).LastFile, Prefs.Load(path).TextSize));
            File.WriteAllText(path, "");
            Assert.Null(Prefs.Load(path).LastFile);
            File.WriteAllText(path, "null");
            Assert.Null(Prefs.Load(path).LastFile);
            File.WriteAllText(path, """{ "LastFile": 7, "TextSize": "Huge" }""");
            Assert.Equal(TextSize.Medium, Prefs.Load(path).TextSize);
            Assert.Null(Prefs.Load(path + ".missing").LastFile);
        }
        finally { File.Delete(path); }
    }

    /// A read-only settings file: the save is skipped and says so, the old settings stay, and no .tmp is left (R2-W5).
    [Fact]
    public void ASaveThatFailsDoesNotThrow()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ledger-prefs-{Guid.NewGuid()}.json");
        try
        {
            Assert.True(new Prefs { LastFile = "Old.ldg" }.Save(path));
            File.SetAttributes(path, FileAttributes.ReadOnly);
            Assert.False(new Prefs { LastFile = "New.ldg" }.Save(path));
            Assert.Equal("Old.ldg", Prefs.Load(path).LastFile);
            Assert.False(File.Exists(path + ".tmp"));
            File.SetAttributes(path, FileAttributes.Normal);
            Assert.True(new Prefs { LastFile = "New.ldg" }.Save(path));
            Assert.Equal("New.ldg", Prefs.Load(path).LastFile);
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); }
    }
}

/// The native DLL loads and the calls the shell makes work (create, accounts, reorder, close, undo, second open).
public class CoreTests
{
    [Fact]
    public void ShellCalls()
    {
        var dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
        try
        {
            using var f = LedgerFile.Create(Path.Combine(dir, "Test.ldg"));
            var chk = f.CreateAccount("Checking", AccountKind.Checking);
            var visa = f.CreateAccount("Visa", AccountKind.Credit);
            f.ReorderAccounts([visa, chk]);
            Assert.Equal(["Visa", "Checking"], f.Accounts().Select(a => a.Name));
            f.SetAccountClosed(visa, true);
            Assert.True(f.Accounts().Single(a => a.Id == visa).Closed);
            f.Undo();
            Assert.False(f.Accounts().Single(a => a.Id == visa).Closed);
            Assert.Throws<LedgerException.AlreadyOpen>(() => LedgerFile.Open(f.Path()));
            Assert.Throws<LedgerException.Invalid>(() => LedgerFile.Create(f.Path()));
            var status = f.BackupStatus("2026-12-01");
            Assert.False(status.Warning);
            Assert.False(f.DailyBackupIfDue("2026-12-01")); // no folder set
            Assert.Equal(0u, f.RunDueSchedules("2026-12-01"));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// Step 3: a split with a transfer line, its other side, and Transfer Money.
    [Fact]
    public void SplitsAndTransfers()
    {
        var dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
        try
        {
            using var f = LedgerFile.Create(Path.Combine(dir, "Test.ldg"));
            var chk = f.CreateAccount("Checking", AccountKind.Checking);
            var sav = f.CreateAccount("Savings", AccountKind.Savings);
            var food = f.CreateCategory(null, "Food", false, "");

            // 100.00 out of Checking: 60.00 to a category, 40.00 to Savings.
            var id = f.AddTransaction(new TxnInput(chk, "2026-12-01", "", "Paycheck split", "", Cleared.None,
                [new SplitInput(food, null, -6000, ""), new SplitInput(null, sav, -4000, "to savings")]));
            var lines = f.RegisterLines(chk);
            Assert.Equal(("--Split--", -10000L), (lines.Single().Category, lines.Single().AmountCents));
            var other = f.RegisterLines(sav).Single();
            Assert.Equal(("[Checking]", 4000L), (other.Category, other.AmountCents));

            // The other side may change its own amount; the split line follows.
            var input = new TxnInput(sav, "2026-12-01", "", "Paycheck split", "", Cleared.None, [new SplitInput(null, chk, 5000, "")]);
            f.EditTransaction(other.Id, input, false);
            Assert.Equal(-11000L, f.RegisterLines(chk).Single().AmountCents);
            // It can't stop being a transfer to Checking: that's changed from the split.
            var away = input with { Splits = [new SplitInput(food, null, 5000, "")] };
            var e = Assert.Throws<LedgerException.Invalid>(() => f.EditTransaction(other.Id, away, false));
            Assert.Contains("split transfer", e.Message);
            Assert.Equal(2, f.Transaction(id).Splits.Length);

            f.TransferMoney(chk, sav, 2500, "2026-12-02", "");
            Assert.Equal(-13500L, f.EndingBalance(chk));
            Assert.Equal(7500L, f.EndingBalance(sav));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// Step 4: the reconcile calls the ticking page makes.
    /// What the import wizard does, on the invented fixture: balances, the report, Cancel, closed accounts, CSV export.
    [Fact]
    public void ImportAndExport()
    {
        var dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
        try
        {
            var qif = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(qif, "core", "tests", "fixtures", "sample.qif"))) qif = Path.GetDirectoryName(qif)!;
            qif = Path.Combine(qif, "core", "tests", "fixtures", "sample.qif");
            var path = Path.Combine(dir, "New.ldg");

            // Cancel: closing the file is enough to delete it, and nothing is left behind.
            LedgerCoreMethods.ImportQif(qif, path, null, "2026-12-02").File.Dispose();
            File.Delete(path);
            Assert.Empty(Directory.GetFiles(dir));

            var r = LedgerCoreMethods.ImportQif(qif, path, null, "2026-12-02");
            using var f = r.File;
            Assert.Equal(
                [("Checking", 25294L), ("Rainy Day Savings", 80125L), ("Vacation Savings", 30000L), ("Visa Card", -14347L), ("Wallet", 5525L)],
                r.Report.Accounts.Where(a => !a.Placeholder).Select(a => (a.Name, a.EndingBalanceCents)));
            Assert.Contains("House", r.Report.SkippedAccounts.Select(s => s.Name));
            Assert.ThrowsAny<LedgerException>(() => LedgerCoreMethods.ImportQif(qif, path, null, "2026-12-02"));

            var wallet = r.Report.Accounts.First(a => a.Name == "Wallet").Id;
            f.SetAccountClosed(wallet, true);
            Assert.True(f.Accounts().First(a => a.Id == wallet).Closed);

            var csv = Path.Combine(dir, "Wallet.csv");
            var rows = f.ExportCsv(csv, wallet, "1900-01-01", "9999-12-31");
            var lines = File.ReadAllLines(csv);
            Assert.Equal("Date,Account,Chk #,Payee,Category,Memo,Amount,Clr", lines[0]);
            Assert.Equal((int)rows, lines.Length - 1);
            Assert.All(lines[1..], l => Assert.Contains(",Wallet,", l));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// W6-13, W6-26: what the check window lists: an amount that can't be read, and dates read as long ago (W6-23).
    [Fact]
    public void ImportWarnings()
    {
        var dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
        try
        {
            var qif = Path.Combine(dir, "Warnings.qif");
            File.WriteAllText(qif, "!Account\nNChecking\nTBank\n^\n!Type:Bank\nD12/1'26\nT-5.00\nPCorner Market\n^\nD12/2'26\nT12x.50\nPPizza Place\n^\nD12/15/26\nT-1.00\nPNew Shop\n^\n");
            var r = LedgerCoreMethods.ImportQif(qif, Path.Combine(dir, "New.ldg"), null, "2026-12-02");
            using var f = r.File;
            Assert.Equal(["Line 11: The amount “12x.50” can’t be read, so it was entered as 0.",
                "1 entry is dated before 1946. A date like 12/15/26 is read as 1926, as Quicken writes it."], r.Report.Warnings);
            Assert.Equal(-600L, r.Report.Accounts.Single().EndingBalanceCents);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// What the Settings page does: set a folder, back up, see a problem, restore.
    [Fact]
    public void BackupAndRestore()
    {
        var dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
        try
        {
            using var f = LedgerFile.Create(Path.Combine(dir, "Test.ldg"));
            f.CreateAccount("Checking", AccountKind.Checking);
            var first = Directory.CreateDirectory(Path.Combine(dir, "first")).FullName;
            var second = Directory.CreateDirectory(Path.Combine(dir, "second")).FullName;
            f.SetSetting("backup.folder", first);
            Assert.True(f.DailyBackupIfDue("2026-12-02"));
            Assert.Equal("2026-12-02", f.BackupStatus("2026-12-02").LastSuccess);

            // Another folder the same day gets its own backup once the last date is cleared.
            f.SetSetting("backup.folder", second);
            Assert.False(f.DailyBackupIfDue("2026-12-02"));
            f.SetSetting("backup.last_auto_date", null);
            Assert.True(f.DailyBackupIfDue("2026-12-02"));
            var backup = Path.Combine(second, "Test 2026-12-02.ldg");
            Assert.True(File.Exists(backup));

            f.SetSetting("backup.folder", Path.Combine(dir, "missing"));
            Assert.ThrowsAny<LedgerException>(() => f.DailyBackupIfDue("2026-12-05"));
            var status = f.BackupStatus("2026-12-05");
            Assert.Equal((true, "Backup folder not reachable"), (status.Warning, status.LastError));

            f.CreateAccount("Savings", AccountKind.Savings);
            f.Restore(backup);
            Assert.Equal(["Checking"], f.Accounts().Select(a => a.Name));
            Assert.Single(Directory.GetFiles(dir, "Test before-restore *.ldg"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void SearchAllAccounts()
    {
        var dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
        try
        {
            using var f = LedgerFile.Create(Path.Combine(dir, "Test.ldg"));
            var chk = f.CreateAccount("Checking", AccountKind.Checking);
            var visa = f.CreateAccount("Visa", AccountKind.Credit);
            void Add(long account, string date, string chkNo, string payee, string memo, long cents) =>
                f.AddTransaction(new(account, date, chkNo, payee, memo, Cleared.None, [new SplitInput(null, null, cents, "")]));
            Add(chk, "2026-11-28", "1043", "Corner Market", "", -12340);
            Add(visa, "2026-11-12", "", "Farmers Market", "Saturday", -3175);
            Add(chk, "2026-11-01", "", "Gas Go", "", -2000);

            string[] Found(string q) => [.. f.Search(q, null).Select(h => $"{h.AccountName}: {h.Txn.Payee}")];
            Assert.Equal(["Checking: Corner Market", "Visa: Farmers Market"], Found("market")); // newest first
            Assert.Equal(["Visa: Farmers Market"], Found("saturday"));
            Assert.Equal(["Visa: Farmers Market"], Found("31.75"));
            Assert.Equal(["Checking: Corner Market"], Found("1043"));
            Assert.Empty(Found("nowhere"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Reconcile()
    {
        var dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
        try
        {
            using var f = LedgerFile.Create(Path.Combine(dir, "Test.ldg"));
            var chk = f.CreateAccount("Checking", AccountKind.Checking);
            var fees = f.CreateCategory(null, "Bank Fees", false, "");
            TxnInput Entry(long account, string date, long cents) =>
                new(account, date, "", "Store", "", Cleared.None, [new SplitInput(null, null, cents, "")]);
            f.AddTransaction(Entry(chk, "2026-11-02", 100000));
            f.AddTransaction(Entry(chk, "2026-11-10", -2500));
            f.AddTransaction(Entry(chk, "2026-12-20", -999)); // after the statement: not listed (Chris, 2026-12-05)

            // Statement: 1,000.00 in, 25.00 out, 2.50 service charge → 972.50.
            f.StartReconcile(chk, "2026-11-30", 0, 97250, new StatementLine(250, "2026-11-30", fees), null);
            Assert.NotNull(f.ReconcileSession(chk)); // Finish Later just leaves; the session is still there
            Assert.Equal(3, f.ReconcileItems(chk).Length); // the two entries up to the statement and the service charge
            Assert.DoesNotContain(f.ReconcileItems(chk), t => t.AmountCents == -999);
            Assert.Equal(97500L, f.ReconcileStatus(chk).DifferenceCents); // the service charge entry starts ticked
            f.MarkAll(chk);
            Assert.Equal(0L, f.ReconcileStatus(chk).DifferenceCents);
            f.ToggleCleared(f.ReconcileItems(chk).First(t => t.AmountCents == -2500).Id);
            Assert.Equal(-2500L, f.ReconcileStatus(chk).DifferenceCents);
            f.CancelReconcile(chk);
            Assert.Null(f.ReconcileSession(chk));

            // Again, finishing with a 1.00 difference adds an adjustment.
            f.StartReconcile(chk, "2026-11-30", 0, 97400, null, null); // Cancel took the service charge entry away too
            f.MarkAll(chk);
            Assert.Equal(-100L, f.ReconcileStatus(chk).DifferenceCents);
            f.FinishReconcile(chk, true);
            Assert.Null(f.ReconcileSession(chk));
            Assert.All(f.RegisterLines(chk).Where(r => r.Date != "2026-12-20"), r => Assert.Equal(Cleared.Reconciled, r.Cleared));
            Assert.Equal(97400L - 999, f.EndingBalance(chk));

            // Update Balance: one adjustment entry, no ticking.
            f.UpdateBalance(chk, "2026-12-21", 100000);
            Assert.Equal(100000L, f.EndingBalance(chk));

            // A credit card reconciles the same way against the statement balance.
            var visa = f.CreateAccount("Visa", AccountKind.Credit);
            f.AddTransaction(Entry(visa, "2026-11-05", -5000));
            f.AddTransaction(Entry(visa, "2026-11-20", 2000));
            f.StartReconcile(visa, "2026-11-30", 0, -3000, null, null);
            f.MarkAll(visa);
            Assert.Equal(0L, f.ReconcileStatus(visa).DifferenceCents);
            f.FinishReconcile(visa, false);
            Assert.Null(f.ReconcileSession(visa));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// Step 6: merging, deleting and auto-deleting payees; deleting a category in use with a replacement.
    [Fact]
    public void PayeesAndCategories()
    {
        var dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
        try
        {
            using var f = LedgerFile.Create(Path.Combine(dir, "Test.ldg"));
            var chk = f.CreateAccount("Checking", AccountKind.Checking);
            var auto = f.CreateCategory(null, "Zebra Auto", false, "");
            var fuel = f.CreateCategory(auto, "Fuel", false, "Gas");
            var other = f.CreateCategory(null, "Zebra Other", false, "");
            void Add(string payee, string date) => f.AddTransaction(new(chk, date, "", payee, "", Cleared.None, [new SplitInput(fuel, null, -100, "")]));
            Add("Gas Go", "2026-11-01");
            Add("Gas & Go", "2026-11-02");
            Add("Old Shop", "2020-01-01");
            Payee One(string name) => f.Payees(name).Single(p => p.Name == name);

            f.MergePayee(One("Gas Go").Id, "Gas & Go");
            Assert.Equal(2, f.RegisterLines(chk).Count(r => r.Payee == "Gas & Go"));
            Assert.Empty(f.Payees("Gas Go"));
            f.EditPayee(One("Gas & Go").Id, -250, null, null);
            Assert.Equal((-250L, (long?)null), (One("Gas & Go").AmountCents, One("Gas & Go").CategoryId));

            // A payee remembers a category or a transfer account, not both.
            var sav = f.CreateAccount("Savings", AccountKind.Savings);
            f.AddTransaction(new(chk, "2026-11-03", "", "To savings", "", Cleared.None, [new SplitInput(null, sav, -500, "")]));
            Assert.Equal((null, sav), (One("To savings").CategoryId, f.PayeeDefaults("To savings")?.TransferAccountId));
            Assert.ThrowsAny<LedgerException>(() => f.EditPayee(One("To savings").Id, -500, fuel, sav));
            f.EditPayee(One("To savings").Id, -500, fuel, null);
            Assert.Equal((fuel, null), (One("To savings").CategoryId, One("To savings").TransferAccountId));
            f.EditPayee(One("To savings").Id, -500, null, sav);
            Assert.Equal((null, sav), (One("To savings").CategoryId, One("To savings").TransferAccountId));
            f.DeletePayee(One("To savings").Id);

            Assert.Equal(1u, f.DeleteUnusedPayees(12, "2026-12-02"));
            Assert.Equal("Gas & Go", f.Payees("").Single().Name);
            Assert.Contains(f.RegisterLines(chk), r => r.Payee == "Old Shop"); // entries keep their payee
            f.Undo();
            Assert.Equal(2, f.Payees("").Length);

            Assert.ThrowsAny<LedgerException>(() => f.DeleteCategory(auto, other)); // has a subcategory
            Assert.ThrowsAny<LedgerException>(() => f.DeleteCategory(fuel, null)); // in use
            f.DeleteCategory(fuel, other);
            Assert.All(f.RegisterLines(chk).Where(r => r.Payee != "To savings"), r => Assert.Equal("Zebra Other", r.Category));
            f.Undo(); // the bar offers this instead of asking first
            Assert.Equal(3, f.RegisterLines(chk).Count(r => r.Category == "Zebra Auto:Fuel"));
            f.DeleteCategory(fuel, other);
            f.DeleteCategory(auto, null);
            Assert.Equal("Zebra Other", f.Categories("", CategoryFilter.Expense).Single().FullName);

            var sub = f.CreateCategory(f.CreateCategory(other, "Two", false, ""), "Three", false, "");
            Assert.ThrowsAny<LedgerException>(() => f.CreateCategory(sub, "Four", false, "")); // at most 3 levels
        }
        finally { Directory.Delete(dir, true); }
    }

    /// Dragging an account down or up puts it just before the one it was dropped on, and the file keeps that order (R2-W11).
    [Fact]
    public void AccountReorder()
    {
        Assert.Equal([2L, 1, 3, 4], Entries.MoveBefore([1, 2, 3, 4], 1, 3));
        Assert.Equal([4L, 1, 2, 3], Entries.MoveBefore([1, 2, 3, 4], 4, 1));
        Assert.Equal([1L, 2, 3, 4], Entries.MoveBefore([1, 2, 3, 4], 1, 2));
        var dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
        try
        {
            using var f = LedgerFile.Create(Path.Combine(dir, "Test.ldg"));
            var a = f.CreateAccount("A", AccountKind.Checking);
            var b = f.CreateAccount("B", AccountKind.Checking);
            var c = f.CreateAccount("C", AccountKind.Savings);
            f.ReorderAccounts(Entries.MoveBefore(f.Accounts().Select(x => x.Id), c, a));
            Assert.Equal(["C", "A", "B"], f.Accounts().Select(x => x.Name));
            f.Undo();
            Assert.Equal(["A", "B", "C"], f.Accounts().Select(x => x.Name));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// A Group with 2 lines due today is one date's worth, so saving it asks nothing; due 3 months ago it asks (R2-W7).
    [Fact]
    public void MissedEntriesCountsDatesNotLines()
    {
        var lines = new[] { new ScheduleLine(1, "Rent", "", "", [new SplitInput(null, 2, -1000, "")]), new ScheduleLine(1, "Gym", "", "", [new SplitInput(null, 2, -500, "")]) };
        var group = new ScheduleInput("Monthly", "group", Frequency.Monthly, 4, "2026-12-04", true, lines);
        Assert.Null(Entries.MissedEntries(group, "2026-12-04"));
        Assert.Equal(8u, Entries.MissedEntries(group with { NextDue = "2026-09-04" }, "2026-12-04"));
        var one = group with { Lines = lines[..1] };
        Assert.Null(Entries.MissedEntries(one, "2026-12-04"));
        Assert.Equal(2u, Entries.MissedEntries(one with { NextDue = "2026-11-04" }, "2026-12-04"));
    }

    /// W6-16: more than a year to catch up is asked about first, with the count; up to a year, or a paused schedule, isn't.
    [Fact]
    public void LongCatchUpAsks()
    {
        var dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
        try
        {
            using var f = LedgerFile.Create(Path.Combine(dir, "Test.ldg"));
            var chk = f.CreateAccount("Checking", AccountKind.Checking);
            var rent = new ScheduleInput("Rent", "bill", Frequency.Monthly, 4, "2026-12-04", true, [new ScheduleLine(chk, "Rent", "", "", [new SplitInput(null, null, -1000, "")])]);
            var id = f.CreateSchedule(rent);

            Assert.Equal(0ul, f.LongCatchUp("2026-12-29")); // four weeks late, one entry
            Assert.Equal(0ul, f.LongCatchUp("2027-12-04"));
            var n = f.LongCatchUp("2028-12-04");
            Assert.Equal(25ul, n);
            Assert.Equal(n, Entries.MissedEntries(rent, "2028-12-04")); // what Save asks about, so it isn't asked again
            Assert.Equal(("Enter 25 scheduled entries?", "Your computer’s date is December 4, 2028. If that’s wrong, correct it first and open Ledger again."),
                Entries.LongCatchUpQuestion(n, new DateOnly(2028, 12, 4)));
            Assert.Empty(f.RegisterLines(chk)); // asking enters nothing

            f.EditSchedule(id, rent with { Active = false });
            Assert.Equal(0ul, f.LongCatchUp("2028-12-04"));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// Step 5: a monthly group of 13 transfers, entered and caught up, in This Month and in both registers.
    [Fact]
    public void ScheduledGroup()
    {
        var dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
        try
        {
            using var f = LedgerFile.Create(Path.Combine(dir, "Test.ldg"));
            var chk = f.CreateAccount("Checking", AccountKind.Checking);
            var sav = f.CreateAccount("Savings", AccountKind.Savings);
            var lines = Enumerable.Range(1, 13)
                .Select(i => new ScheduleLine(chk, $"Transfer {i}", "", "", [new SplitInput(null, sav, -1000, "")])).ToArray();
            var id = f.CreateSchedule(new ScheduleInput("Monthly transfers", "group", Frequency.Monthly, 4, "2026-11-04", true, lines));

            Assert.Equal(26u, f.RunDueSchedules("2026-12-04")); // November was missed
            Assert.Equal(0u, f.RunDueSchedules("2026-12-04"));
            var december = f.SchedulesThisMonth(2026, 12);
            Assert.Equal((13, -13000L, 0L), (december.Transactions.Length, december.PaymentsCents, december.DepositsCents));
            Assert.Equal(26, f.RegisterLines(chk).Length);
            Assert.Equal(26, f.RegisterLines(sav).Length);
            Assert.Equal("2027-01-04", f.Schedules().Single().Input.NextDue);

            f.DeleteSchedule(id);
            f.Undo(); // the bar offers this instead of asking first
            Assert.Equal((13, "2027-01-04"), (f.Schedules().Single().Input.Lines.Length, f.Schedules().Single().Input.NextDue));
            Assert.Equal(id, f.ScheduleOf(december.Transactions[0].Id));
            f.DeleteSchedule(id); // its entries stay
            Assert.Empty(f.Schedules());
            Assert.Equal(26, f.RegisterLines(chk).Length);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ScheduleRenames()
    {
        static Payee P(long id, string name) => new(id, name, null, null, null, false, null);
        static ScheduleInput S(params string[] payees) => new("Rent", "bill", Frequency.Monthly, 1, "2026-12-01", true,
            [.. payees.Select(p => new ScheduleLine(1, p, "", "", []))]);
        var payees = new[] { P(1, "Landlord Co"), P(2, "Water Co") };
        var r = Assert.Single(Entries.Renamed(S("Landlord Co"), S("Landlord Company"), payees));
        Assert.Equal(("Landlord Co", "Landlord Company", false), (r.Old.Name, r.New, r.Merge));
        Assert.Equal("Rename “Landlord Co” to “Landlord Company” everywhere?", Entries.RenameQuestion([r]).Title);
        // Another payee's name in other capitals merges and takes its name.
        r = Assert.Single(Entries.Renamed(S("Landlord Co"), S("water co"), payees));
        Assert.Equal(("Water Co", true), (r.New, r.Merge));
        Assert.Equal("Merge Everywhere", Entries.RenameQuestion([r]).Yes);
        // Nothing to ask: a new schedule, a line added, an old name that isn't a payee, or no change.
        Assert.Empty(Entries.Renamed(null, S("Landlord Company"), payees));
        Assert.Empty(Entries.Renamed(S("Landlord Co"), S("Landlord Company", "Water Co"), payees));
        Assert.Empty(Entries.Renamed(S("Gas Co"), S("Gas Company"), payees));
        Assert.Empty(Entries.Renamed(S("Landlord Co"), S("Landlord Co"), payees));
        Assert.Equal("Rename 2 payees everywhere?", Entries.RenameQuestion(Entries.Renamed(S("Landlord Co", "Water Co"), S("A", "B"), payees)).Title);
    }
}
