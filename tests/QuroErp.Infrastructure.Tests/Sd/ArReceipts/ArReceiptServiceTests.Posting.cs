using FluentAssertions;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Sd.ArReceipts;

/// <summary>Posting events of AR receipts (TASK-CORE-084, posting-events.md).</summary>
public partial class ArReceiptServiceTests
{
    [DatabaseFact, Trait("Id", "CORE-084-T06")]
    public async Task Events_PostTheReceiptAndItsLines_AndAnEditOrDeleteReversesIt()
    {
        var customer = await CustomerAsync();
        var invoice = await InvoiceAsync(customer, 100m);
        var receipt = await Service.CreateAsync(Request(customer, 40m, Line(invoice, 38m, 2m)), "kim", None);
        var updated = await Service.UpdateAsync(
            receipt.Id, Request(customer, 20m, Line(invoice, 20m)) with { UpdatedAt = receipt.UpdatedAt }, "lee", None);
        await Service.DeleteAsync(receipt.Id, updated.UpdatedAt, "park", None);

        var events = await db.OutboxAsync("CR", receipt.Id);

        events.Select(e => (e.EventType, e.Decimal("totalAmt"))).Should().Equal(
            (PostingEventTypes.ReceiptPosted, 40m), (PostingEventTypes.ReceiptReversed, 40m), (PostingEventTypes.ReceiptPosted, 20m),
            (PostingEventTypes.ReceiptReversed, 20m));
        var first = events[0].Array("lines")[0];
        (first.GetProperty("documentId").GetInt64(), first.GetProperty("amt").GetDecimal(), first.GetProperty("dcAmt").GetDecimal())
            .Should().Be((invoice, 38m, 2m));
        // posting-events.md 5.1: the SETTLEMENT lines add up to the amount received (38 applied, 2 not); the discount is CASH_DISCOUNT
        events[0].Lines(PostingTxItems.Settlement).Select(l => (l.Long("documentId"), l.GetProperty("amt").GetDecimal()))
            .Should().Equal(((long?)invoice, 38m), (null, 2m));
        events[0].Lines(PostingTxItems.CashDiscount).Select(l => (l.Long("documentId"), l.GetProperty("amt").GetDecimal()))
            .Should().Equal(((long?)invoice, 2m));
        events.Should().OnlyContain(e => e.DocNo == receipt.ClsArNo && e.EventDt == Day);
    }

    // posting-events.md 5.1: the exchange difference of a clearing line is an FX_DIFF line of the invoice, in the base currency only
    [DatabaseFact, Trait("Id", "CORE-115-T03")]
    public async Task Events_TheExchangeDifference_IsAnFxDiffLineInTheBaseCurrency()
    {
        var kr = await KrCompanyAsync();
        var customer = await CustomerAsync(kr);
        var invoice = await InvoiceAsync(customer, 1000m, rate: 1382.5m, company: kr);
        var company = new FixedCompany(kr);
        var service = For(company);

        var receipt = await service.CreateAsync(
            Request(customer, 1000m, Line(invoice, 1000m)) with { CurrencyCode = "USD", ExchangeRate = 1400m }, "kim", None);

        var posted = (await db.OutboxAsync("CR", receipt.Id)).Single();
        posted.CompanyId.Should().Be(kr);
        var settlement = posted.Lines(PostingTxItems.Settlement).Single();
        (settlement.Decimal("amt"), settlement.Decimal("baseAmt"), settlement.Source().DocType, settlement.Source().DocId)
            .Should().Be(((decimal?)1000m, (decimal?)1400000m, "DN", (long?)invoice));
        var fx = posted.Lines(PostingTxItems.FxDiff).Single();
        (fx.Decimal("amt"), fx.Decimal("baseAmt"), fx.Long("documentId"), fx.Source().DocType, fx.Source().DocId)
            .Should().Be(((decimal?)0m, (decimal?)17500m, (long?)invoice, "DN", (long?)invoice));
    }
}
