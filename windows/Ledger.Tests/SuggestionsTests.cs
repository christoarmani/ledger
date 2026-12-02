using LedgerKit;

namespace Ledger.Tests;

public class SuggestionsTests
{
    [Fact]
    public void WholeMatchThenStartsWithThenContains() =>
        Assert.Equal(["Food", "Food:Groceries", "Auto:Comfort", "Dog Food"], Suggestions.For(["Dog Food", "Auto:Comfort", "Food:Groceries", "Rent", "Food"], "fo"));

    [Fact]
    public void AWholeMatchIsNeverCutOff() =>
        Assert.Equal("Tax", Suggestions.For([.. Enumerable.Range(0, 20).Select(i => $"A{i} tax"), "Tax"], " tax ")![0]);

    [Fact]
    public void NothingTypedShowsNoList() => Assert.Null(Suggestions.For(["Food"], " "));
}
