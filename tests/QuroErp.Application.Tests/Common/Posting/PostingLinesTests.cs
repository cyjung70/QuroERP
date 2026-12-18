using FluentAssertions;
using QuroErp.Application.Common.Posting;

namespace QuroErp.Application.Tests.Common.Posting;

/// <summary>How the payload lines are built and finished before they are written (posting-events.md 5.1, TASK-CORE-115).</summary>
public class PostingLinesTests
{
    private static readonly PostingSource Invoice = new("VI", 5, "VI26120001");

    private static PostingReferences References(params long[] serviceItems) => new(
        "KRW", 0, serviceItems.ToHashSet(),
        new Dictionary<PostingSourceLine, PostingSourceHeader> { [new("GR", 31)] = new(3, "GR26120003") });

    [Fact, Trait("Id", "CORE-115-T04")]
    public void Tax_IsOneLinePerTaxCodeAndDeductibility_WithTheSummedTaxAndSupply()
    {
        var lines = PostingLines.Tax(
            [new(20, 100m, 10m, true), new(10, 50m, 0m, true), new(20, 30m, 3m, true), new(20, 40m, 4m, false)], 4, Invoice, 7);

        lines.Select(l => (l.Seq, l.TxItem, l.TaxCodeId, l.Amt, l.TaxBaseAmt, l.Deductible, l.PartnerId, l.SourceDocNo, l.SourceLineId))
            .Should().Equal(
                (4, "TAX", 10L, 0m, 50m, true, 7L, "VI26120001", null),
                (5, "TAX", 20L, 13m, 130m, true, 7L, "VI26120001", null),
                (6, "TAX", 20L, 4m, 40m, false, 7L, "VI26120001", null));
    }

    [Fact, Trait("Id", "CORE-115-T04")]
    public void Complete_MakesServiceItemsService_ReadsTheSourceHeader_AndPutsTheAmountInTheBaseCurrency()
    {
        var payload = new PostingPayload(7, "USD", 1382.5m, null, null, null, null,
            [
                new PostingLine(1, 100, null, 1m, 10.01m, 10.01m) { TxItem = PostingTxItems.Goods }.From(new PostingSource("GR", null, null, 31)),
                new PostingLine(2, 200, null, 1m, 5m, 5m) { TxItem = PostingTxItems.Goods }.From(Invoice.Line(9)),
                new PostingLine(3, null, 8, null, null, 0m) { TxItem = PostingTxItems.FxDiff, BaseAmt = 17500m }.From(Invoice),
            ],
            []);

        var lines = PostingLines.Complete(payload, References(200)).Lines;

        lines.Select(l => (l.TxItem, l.SourceDocType, l.SourceDocId, l.SourceDocNo, l.SourceLineId, l.PartnerId, l.BaseAmt)).Should().Equal(
            ("GOODS", "GR", 3L, "GR26120003", 31L, 7L, 13839m),
            ("SERVICE", "VI", 5L, "VI26120001", 9L, 7L, 6913m),
            ("FX_DIFF", "VI", 5L, "VI26120001", null, 7L, 17500m));
        PostingLines.Query(payload).Should().BeEquivalentTo(new PostingReferenceQuery([100, 200], [new("GR", 31)]));
    }

    [Fact, Trait("Id", "CORE-115-T04")]
    public void Complete_WithoutAnExchangeRate_TheBaseAmountIsTheAmount()
    {
        var payload = new PostingPayload(null, null, null, null, null, null, null,
            [new PostingLine(1, null, null, null, null, -12.345m) { TxItem = PostingTxItems.Stock }.From(Invoice)], []);

        PostingLines.Complete(payload, References()).Lines.Single().BaseAmt.Should().Be(-12.345m);
    }
}
