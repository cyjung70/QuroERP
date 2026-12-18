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
        events[0].Lines(PostingTxItems.Goods).Single().GetProperty("qty").GetDecimal().Should().Be(4m);
        events.Should().OnlyContain(e => e.DocNo == invoice.InvoiceNo && e.EventDt == invoice.InvoiceDt);
    }

    // posting-events.md 5.1: an invoice line's source is the goods receipt it bills; its tax is a TAX line of the invoice with the tax
    // base and whether it is deductible
    [DatabaseFact, Trait("Id", "CORE-115-T02")]
    public async Task Events_TheLineSourceIsTheGoodsReceipt_AndTheTaxIsOneTaxLinePerTaxCode()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, (m.Item, 10m));
        var invoice = await Service.CreateAsync(Request(m, "source", Match(gr.Lines[0], 4m)), "kim", None);

        var posted = (await db.OutboxAsync("VI", invoice.Id)).Single();

        var goods = posted.Lines(PostingTxItems.Goods).Single();
        goods.Source().Should().Be(("GR", gr.Id, gr.GrNo, gr.Lines[0].Id));
        (goods.Long("partnerId"), goods.Long("itemId"), goods.Decimal("amt"), goods.Decimal("baseAmt"))
            .Should().Be(((long?)m.Vendor, (long?)m.Item, (decimal?)invoice.Lines[0].SupplyAmt, (decimal?)invoice.Lines[0].SupplyAmt));
        var tax = posted.Lines(PostingTxItems.Tax).Single();
        tax.Source().Should().Be(("VI", invoice.Id, invoice.InvoiceNo, (long?)null));
        (tax.Long("taxCodeId"), tax.Decimal("taxBaseAmt"), tax.Decimal("amt"), tax.GetProperty("deductible").GetBoolean()).Should().Be(
            ((long?)invoice.Lines[0].TaxCodeId, (decimal?)invoice.SupplyAmt, (decimal?)invoice.TaxAmt, invoice.Lines[0].Deductible));
    }
}
