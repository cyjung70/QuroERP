using FluentAssertions;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.ApPayments;

/// <summary>Posting events of AP payments (TASK-CORE-084, posting-events.md).</summary>
public partial class ApPaymentServiceTests
{
    [DatabaseFact, Trait("Id", "CORE-084-T05")]
    public async Task Events_PostThePaymentAndItsLines_AndAnEditOrDeleteReversesIt()
    {
        var vendor = await VendorAsync();
        var invoice = await InvoiceAsync(vendor, 100m);
        var payment = await Service.CreateAsync(Request(vendor, 30m, Line(invoice, 30m)), "kim", None);
        var updated = await Service.UpdateAsync(payment.Id, Request(vendor, 20m, Line(invoice, 20m)) with { UpdatedAt = payment.UpdatedAt }, "lee", None);
        await Service.DeleteAsync(payment.Id, updated.UpdatedAt, "park", None);

        var events = await db.OutboxAsync("CP", payment.Id);

        events.Select(e => (e.EventType, e.Decimal("totalAmt"))).Should().Equal(
            (PostingEventTypes.PaymentPosted, 30m), (PostingEventTypes.PaymentReversed, 30m), (PostingEventTypes.PaymentPosted, 20m),
            (PostingEventTypes.PaymentReversed, 20m));
        events.Select(e => e.Lines(PostingTxItems.Settlement).Single()).Select(l => (l.GetProperty("documentId").GetInt64(), l.GetProperty("amt").GetDecimal()))
            .Should().Equal((invoice, 30m), (invoice, 30m), (invoice, 20m), (invoice, 20m));
        events.Should().OnlyContain(e => e.DocNo == payment.ClsApNo && e.Json.GetProperty("partnerId").GetInt64() == vendor);
    }
}
