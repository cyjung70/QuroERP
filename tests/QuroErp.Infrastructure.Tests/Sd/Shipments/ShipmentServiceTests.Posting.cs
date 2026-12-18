using FluentAssertions;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Sd.Shipments;

/// <summary>Posting events of shipments and the invoice SHIP_AND_BILL makes (TASK-CORE-084, posting-events.md).</summary>
public partial class ShipmentServiceTests
{
    [DatabaseFact, Trait("Id", "CORE-084-T07")]
    public async Task Events_AShipAndBillShipment_PostsTheIssueAtCostAndItsInvoice_AndAVoidReversesBothToday()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 20m);
        var sh = await Service.CreateAsync(Request(m, Direct(m.Item, 2m, 120m, m.NoTax)), "kim", None);
        await Service.VoidAsync(sh.Id, sh.UpdatedAt, "lee", None);

        var issue = await db.OutboxAsync("SH", sh.Id);
        var invoice = await db.OutboxAsync("DN", sh.SalesInvoiceId!.Value);

        issue.Select(e => (e.EventType, e.EventDt, e.MovementQty, e.MovementAmount)).Should().Equal(
            (PostingEventTypes.GoodsIssuePosted, ShipDt, -2m, -100m), (PostingEventTypes.GoodsIssueReversed, Today, 2m, 100m));
        issue[0].Array("lines").Single().GetProperty("prc").GetDecimal().Should().Be(120m);
        // posting-events.md 5.1: a shipment stores no amount, so its line is a STOCK line at the cost its movements moved; a direct line
        // is its own source. The invoice the shipment made bills the shipment line
        var line = issue[0].Lines(PostingTxItems.Stock).Single();
        (line.Decimal("amt"), line.Decimal("baseAmt"), line.Long("warehouseId")).Should().Be(((decimal?)-100m, (decimal?)-100m, (long?)m.Main));
        line.Source().Should().Be(("SH", sh.Id, sh.ShipNo, sh.Lines[0].Id));
        issue[1].Lines(PostingTxItems.Stock).Single().Decimal("amt").Should().Be(100m);
        invoice[0].Lines(PostingTxItems.Goods).Single().Source().Should().Be(("SH", sh.Id, sh.ShipNo, sh.Lines[0].Id));
        invoice.Select(e => (e.EventType, e.EventDt, e.Decimal("totalAmt"), e.DocNo)).Should().Equal(
            (PostingEventTypes.SalesInvoicePosted, ShipDt, 240m, sh.SalesInvoiceNo!),
            (PostingEventTypes.SalesInvoiceVoided, Today, 240m, sh.SalesInvoiceNo!));
        invoice[1].Id.Should().BeGreaterThan(issue[1].Id, "the issue is reversed before its invoice is voided");
    }
}
