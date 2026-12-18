using FluentAssertions;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.GoodsReceipts;

/// <summary>Posting events of goods receipts (TASK-CORE-084, posting-events.md).</summary>
public partial class GoodsReceiptServiceTests
{
    [DatabaseFact, Trait("Id", "CORE-084-T03")]
    public async Task Events_CarryTheStoredAmounts_AndAnEditReversesTheOldReceiptBeforePostingTheNewOne()
    {
        await ModesAsync("DENY", "DENY");
        var m = await MastersAsync();
        var gr = await Service.CreateAsync(Request(m, Direct(m.Item, 3m)), "kim", None);
        var updated = await Service.UpdateAsync(gr.Id, Request(m, gr.UpdatedAt, Keep(gr.Lines[0]), Direct(m.Item, 2m, 50m)), "lee", None);
        await Service.DeleteAsync(gr.Id, updated.UpdatedAt, "park", None);

        var events = await db.OutboxAsync("GR", gr.Id);

        events.Select(e => e.EventType).Should().Equal(
            PostingEventTypes.GoodsReceiptPosted, PostingEventTypes.GoodsReceiptReversed, PostingEventTypes.GoodsReceiptPosted,
            PostingEventTypes.GoodsReceiptReversed);
        events.Select(e => (e.Decimal("totalAmt"), e.Decimal("supplyAmt"), e.Decimal("taxAmt"), e.Decimal("totalBaseAmt"))).Should().Equal(
            (gr.TotGrAmt, gr.SupplyAmt, gr.TaxAmt, gr.TotBaseAmt),
            (gr.TotGrAmt, gr.SupplyAmt, gr.TaxAmt, gr.TotBaseAmt),
            (updated.TotGrAmt, updated.SupplyAmt, updated.TaxAmt, updated.TotBaseAmt),
            (updated.TotGrAmt, updated.SupplyAmt, updated.TaxAmt, updated.TotBaseAmt));
        events[0].Array("lines").Select(l => l.GetProperty("amt").GetDecimal()).Should().Equal(gr.Lines.Select(l => l.GrAmt));
        events[0].Json.GetProperty("partnerId").GetInt64().Should().Be(m.Vendor);
        events[0].Json.GetProperty("currencyCode").GetString().Should().Be(gr.CurrencyCode);
        // The movements: 3 received; the edit adds 2 and leaves the kept line as it is; the delete takes back all 5
        events.Select(e => (e.MovementQty, e.MovementAmount)).Should().Equal((3m, 300m), (0m, 0m), (2m, 100m), (-5m, -400m));
        events.Select(e => e.CreatedBy).Should().Equal("kim", "lee", "lee", "park");
        var grDt = gr.GrDt!.Value;
        events.Select(e => e.EventDt).Should().Equal(grDt, grDt, grDt, Today < grDt ? grDt : Today);
    }

    // posting-events.md 5.1: a receipt line from an order is a GOODS line whose source is the receipt itself, not the order
    [DatabaseFact, Trait("Id", "CORE-115-T01")]
    public async Task Events_ALineFromAnOrder_IsAGoodsLineOfTheReceiptItself()
    {
        await ModesAsync("DENY", "DENY");
        var m = await MastersAsync();
        var po = await ApprovedPoAsync(m, (m.Item, 10m, 100m, m.Vat10));
        var gr = await Service.CreateAsync(Request(m, PoLine(po.Lines[0], 4m, m.Vat10)), "kim", None);

        var line = (await db.OutboxAsync("GR", gr.Id)).Single().Lines(PostingTxItems.Goods).Single();

        line.Source().Should().Be(("GR", gr.Id, gr.GrNo, gr.Lines[0].Id));
        (line.Long("partnerId"), line.Long("itemId"), line.Long("warehouseId"), line.Decimal("amt"), line.Decimal("baseAmt")).Should().Be(
            ((long?)m.Vendor, (long?)m.Item, (long?)gr.Lines[0].WarehouseId, (decimal?)gr.Lines[0].GrAmt, (decimal?)gr.Lines[0].GrAmt));
    }
}
