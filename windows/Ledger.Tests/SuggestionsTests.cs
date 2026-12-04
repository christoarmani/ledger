using uniffi.ledger_core;

namespace Ledger.Tests;

/// The core's suggestion rules, reached through the bindings as the app reaches them.
public class SuggestionsTests
{
    static readonly string[] Categories = ["Dog Food", "Auto:Comfort", "Food:Groceries", "Rent", "Food", "Home:Food", "[Savings]"];
    static readonly string[] Payees = ["Super Target", "Corner Market"];

    static string[] For(string[] names, string q) => LedgerCoreMethods.Suggestions(names, q);
    static string? Complete(string[] names, string q, bool parts) => LedgerCoreMethods.CompleteName(names, q, parts);

    [Fact]
    public void WholeMatchThenStartsWithThenSubcategoryThenContains() =>
        Assert.Equal(["Food", "Food:Groceries", "Home:Food", "Dog Food"], For(Categories, "food"));

    [Fact]
    public void AWholeMatchIsNeverCutOff() =>
        Assert.Equal("Tax", For([.. Enumerable.Range(0, 20).Select(i => $"A{i} tax"), "Tax"], " tax ")[0]);

    [Fact]
    public void NothingTypedShowsNoList() => Assert.Empty(For(["Food"], " "));

    [Theory]
    [InlineData("gro", "Food:Groceries")]
    [InlineData("fo", "Food")]
    [InlineData("sav", "[Savings]")]
    [InlineData("mfort", null)] // only inside a word
    [InlineData("", null)]
    public void ACategoryCompletesFromTheStartOfAnyPart(string q, string? name) => Assert.Equal(name, Complete(Categories, q, parts: true));

    [Theory]
    [InlineData("Target", null)] // a new payee never turns into Super Target
    [InlineData("super target", "Super Target")]
    [InlineData("Sup", null)] // the box fills this in while typing; after Backspace it stays
    public void APayeeCompletesOnlyFromAWholeName(string q, string? name) => Assert.Equal(name, Complete(Payees, q, parts: false));
}
