using LedgerKit;
using uniffi.ledger_core;

namespace Ledger.Tests;

public class ErrorLogTests
{
    [Fact]
    public void KeepsTypeMessageAndStack()
    {
        try { throw new InvalidOperationException("The collection wasn't ready.", new NullReferenceException("Inner.")); }
        catch (Exception e)
        {
            var text = ErrorLog.Describe(e);
            Assert.Contains("System.InvalidOperationException", text);
            Assert.Contains("The collection wasn't ready.", text);
            Assert.Contains("System.NullReferenceException", text);
            Assert.Contains(nameof(KeepsTypeMessageAndStack), text); // the stack
        }
    }

    [Theory]
    [InlineData("The input string 'Zebra Shop' was not in a correct format.")]
    [InlineData("The given key 'Joe's Zebra' was not present.")]
    [InlineData("called `unwrap()` on \"Zebra\"")]
    [InlineData("No account “Zebra”")]
    [InlineData(@"Can't read C:\Users\Zebra\Zebra.ldg")]
    [InlineData("It wasn't 'Zebra' here")]
    [InlineData(@"Can't read \\nas\share\Zebra Jones.ldg")]
    [InlineData("thread 'main' panicked at core/src/file.rs:12:5:\nno payee Zebra")]
    [InlineData("panicked at src/lib.rs: Zebra")]
    public void LeavesOutQuotedText(string message) => Assert.DoesNotContain("Zebra", ErrorLog.Describe(new Exception(message)));

    [Fact]
    public void LeavesOutAmountsAndCoreMessages()
    {
        Assert.DoesNotContain("12", ErrorLog.Describe(new Exception("Actual value was 1,234.12")).Split(": ", 2)[1]);
        Assert.DoesNotContain("Zebra", ErrorLog.Describe(new Exception("outer", new LedgerException.Invalid("Zebra is closed"))));
    }

    [Fact]
    public void WritesAndStartsAgainWhenBig()
    {
        var dir = Directory.CreateTempSubdirectory("ledger-test-").FullName;
        try
        {
            var path = Path.Combine(dir, "sub", "errors.log");
            ErrorLog.Write(new Exception("one"), "1.2.3", path);
            ErrorLog.Write(new Exception("two"), "1.2.3", path);
            Assert.Contains("one", File.ReadAllText(path));
            Assert.Contains("two", File.ReadAllText(path));
            File.WriteAllText(path, new string('x', 1_000_001));
            ErrorLog.Write(new Exception("three"), "1.2.3", path);
            Assert.True(new FileInfo(path).Length < 1000);
            ErrorLog.Write(new Exception("four"), "1.2.3", dir); // a folder: can't be written, and doesn't throw
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void OneMessageAtATime()
    {
        var gate = new ErrorGate();
        var t = new DateTime(2026, 12, 3);
        Assert.True(gate.TryEnter(t));
        Assert.False(gate.TryEnter(t.AddHours(1))); // still open
        gate.Leave(t.AddHours(1));
        Assert.False(gate.TryEnter(t.AddHours(1).AddSeconds(5)));
        Assert.True(gate.TryEnter(t.AddHours(1) + ErrorGate.Pause));
    }
}
