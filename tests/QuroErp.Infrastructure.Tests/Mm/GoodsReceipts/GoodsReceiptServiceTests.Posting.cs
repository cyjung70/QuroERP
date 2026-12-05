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
        events.Select(e => e.EventDt).Should().Equal(gr.GrDt, gr.GrDt, gr.GrDt, Today < gr.GrDt ? gr.GrDt : Today);
    }
}
