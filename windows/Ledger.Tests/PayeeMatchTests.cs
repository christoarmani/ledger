using LedgerKit;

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
        Assert.True(PayeeMatch.Alike(a, b));
        Assert.True(PayeeMatch.Alike(b, a));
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
        Assert.False(PayeeMatch.Alike(a, b));
        Assert.False(PayeeMatch.Alike(b, a));
    }

    [Fact]
    public void FindPointsAtTheEarlierName() =>
        Assert.Equal([("city water", "City Water"), ("City Watr", "City Water")],
            PayeeMatch.Find(["City Water", "Book Nook", "city water", "City Watr"]));
}
