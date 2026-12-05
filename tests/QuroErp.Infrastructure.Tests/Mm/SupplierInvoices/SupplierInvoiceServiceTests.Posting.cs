using FluentAssertions;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.SupplierInvoices;

/// <summary>Posting events of supplier invoices (TASK-CORE-084, posting-events.md).</summary>
public partial class SupplierInvoiceServiceTests
{
    [DatabaseFact, Trait("Id", "CORE-084-T04")]
    public async Task Events_PostTheInvoiceAsStored_AndAnEditOrDeleteReversesIt()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, (m.Item, 10m));
        var invoice = await Service.CreateAsync(Request(m, "events", Match(gr.Lines[0], 4m)), "kim", None);
        var updated = await Service.UpdateAsync(
            invoice.Id, Request(m, invoice.UpdatedAt, "events", Keep(invoice.Lines[0])) with { Remarks = "x" }, "lee", None);
        await Service.DeleteAsync(invoice.Id, updated.UpdatedAt, "park", None);

        var events = await db.OutboxAsync("VI", invoice.Id);

        events.Select(e => e.EventType).Should().Equal(
            PostingEventTypes.SupplierInvoicePosted, PostingEventTypes.SupplierInvoiceReversed, PostingEventTypes.SupplierInvoicePosted,
            PostingEventTypes.SupplierInvoiceReversed);
        events.Select(e => (e.Decimal("totalAmt"), e.Decimal("taxAmt"), e.Decimal("totalBaseAmt"))).Distinct().Should().Equal(
            ((decimal?)invoice.TotAmt, (decimal?)invoice.TaxAmt, (decimal?)invoice.TotBaseAmt));
        events[0].Array("lines").Single().GetProperty("qty").GetDecimal().Should().Be(4m);
        events.Should().OnlyContain(e => e.DocNo == invoice.InvoiceNo && e.EventDt == invoice.InvoiceDt);
    }
}
