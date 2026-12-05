using uniffi.ledger_core;

/// The core's Possible Merges, reached through the bindings as the Payees page reaches them (the matching rules are tested in core/src/text.rs).
public class PayeeMatchTests
{
    [Fact]
    public void FindPointsAtTheEarlierName() =>
        Assert.Equal([("city water", "City Water"), ("City Watr", "City Water")],
            LedgerCoreMethods.SimilarPayees(["City Water", "Book Nook", "city water", "City Watr"]).Select(m => (m.From, m.Into)));
}
