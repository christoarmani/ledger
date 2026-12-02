using LedgerKit;
using uniffi.ledger_core;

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

    [Fact]
    public void Dates()
    {
        Assert.Equal("11/30/2026", Format.Date("2026-11-30"));
        Assert.Equal("1/4/2027", Format.Date("2027-01-04"));
        Assert.Equal("2027-01-04", Format.Iso(new DateOnly(2027, 1, 4)));
    }
}

public class SyncedFolderTests
{
    static readonly (string, string)[] Roots = [("OneDrive", @"C:\Users\dad\OneDrive"), ("Dropbox", @"D:\Dropbox\")];

    [Theory]
    [InlineData(@"C:\Users\dad\OneDrive\Ledger\Dad.ldg", "OneDrive")]
    [InlineData(@"c:\users\DAD\onedrive\Dad.ldg", "OneDrive")]
    [InlineData(@"D:\Dropbox\Dad.ldg", "Dropbox")]
    [InlineData(@"C:\Users\dad\OneDriveOther\Dad.ldg", null)]
    [InlineData(@"C:\Users\dad\Ledger\Dad.ldg", null)]
    public void ServiceFor(string path, string? service) => Assert.Equal(service, SyncedFolders.ServiceFor(path, Roots));
}

public class PrefsTests
{
    [Fact]
    public void RoundTripAndBadFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ledger-prefs-{Guid.NewGuid()}.json");
        try
        {
            new Prefs { LastFile = @"C:\x\Dad.ldg", TextSize = TextSize.Large, ShowClosedAccounts = true }.Save(path);
            var p = Prefs.Load(path);
            Assert.Equal((@"C:\x\Dad.ldg", TextSize.Large, true), (p.LastFile, p.TextSize, p.ShowClosedAccounts));
            File.WriteAllText(path, "{ not json");
            Assert.Null(Prefs.Load(path).LastFile);
            Assert.Null(Prefs.Load(path + ".missing").LastFile);
        }
        finally { File.Delete(path); }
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
}
