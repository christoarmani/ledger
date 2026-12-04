using uniffi.ledger_core;

/// The core's Possible Merges rules, reached through the bindings as the Payees page reaches them.
public class PayeeMatchTests
{
    [Theory]
    [InlineData("City Water", "city water")]
    [InlineData("Joe's Diner", "Joes Diner")]
    [InlineData("Book-Nook", "Book Nook")]
    [InlineData("Corner Market #12", "Corner Market 0451")]
    [InlineData("Corner Market", "Corner Market Downtown")]
    [InlineData("Hardware Barn", "Hadrware Barn")] // swapped letters
    [InlineData("Pizza Place", "Piza Place")]
    public void Alike(string a, string b)
    {
        Assert.True(LedgerCoreMethods.PayeesAlike(a, b));
        Assert.True(LedgerCoreMethods.PayeesAlike(b, a));
    }

    [Theory]
    [InlineData("City Water", "City Power")]
    [InlineData("City", "City Water")] // too short to mean much
    [InlineData("Move 1", "Move 2")]
    [InlineData("Storage Unit 1", "Storage Unit 2")]
    [InlineData("Storage Unit", "Storage Unit 2")]
    [InlineData("Mart", "Mark")]
    [InlineData("", "City Water")]
    [InlineData("---", "***")]
    public void Different(string a, string b)
    {
        Assert.False(LedgerCoreMethods.PayeesAlike(a, b));
        Assert.False(LedgerCoreMethods.PayeesAlike(b, a));
    }

    [Fact]
    public void FindPointsAtTheEarlierName() =>
        Assert.Equal([("city water", "City Water"), ("City Watr", "City Water")],
            LedgerCoreMethods.SimilarPayees(["City Water", "Book Nook", "city water", "City Watr"]).Select(m => (m.From, m.Into)));
}
