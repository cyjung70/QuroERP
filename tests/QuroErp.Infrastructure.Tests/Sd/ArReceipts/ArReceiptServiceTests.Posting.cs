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
        var first = events[0].Array("lines").Single();
        (first.GetProperty("documentId").GetInt64(), first.GetProperty("amt").GetDecimal(), first.GetProperty("dcAmt").GetDecimal())
            .Should().Be((invoice, 38m, 2m));
        events.Should().OnlyContain(e => e.DocNo == receipt.ClsArNo && e.EventDt == Day);
    }
}
