using FluentAssertions;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Sd.SalesInvoices;

/// <summary>Posting events of sales invoices and their consignment moves (TASK-CORE-084, posting-events.md).</summary>
public partial class SalesInvoiceServiceTests
{
    [DatabaseFact, Trait("Id", "CORE-084-T08")]
    public async Task Events_AnEditVoidsTheOldInvoiceAndItsMoveBeforePostingTheNewOnes_AndADeleteVoidsItToday()
    {
        var m = await MastersAsync(BillThenShip);
        await ReceiveAsync(m.Item, m.Main, 6m);
        var so = await OrderAsync(m, BillThenShip, 6m, 100m);
        var inv = await Service.CreateAsync(Request(m, FromOrder(so.Line, 6m)), "kim", None);
        var saved = await Service.UpdateAsync(inv.Id, Saved(inv, FromOrder(so.Line, 4m)), "kim", None);
        await Service.DeleteAsync(saved.Id, saved.UpdatedAt, "kim", None);

        var events = await db.OutboxAsync("DN", inv.Id);

        events.Select(e => (e.EventType, e.EventDt, e.Decimal("totalAmt"))).Should().Equal(
            (PostingEventTypes.SalesInvoicePosted, DnDt, inv.TotDnAmt),
            (PostingEventTypes.StockTransferPosted, DnDt, null),
            (PostingEventTypes.SalesInvoiceVoided, DnDt, inv.TotDnAmt),
            (PostingEventTypes.StockTransferReversed, DnDt, null),
            (PostingEventTypes.SalesInvoicePosted, DnDt, saved.TotDnAmt),
            (PostingEventTypes.StockTransferPosted, DnDt, null),
            (PostingEventTypes.SalesInvoiceVoided, Today, saved.TotDnAmt),
            (PostingEventTypes.StockTransferReversed, Today, null));
        // The consignment moves: out of the line warehouse and into the consignment one, each pair netting to 0
        events.Where(e => e.EventType.StartsWith("StockTransfer", StringComparison.Ordinal))
            .Select(e => (e.Array("movements").Count, e.MovementQty)).Should().OnlyContain(x => x.Count == 2 && x.MovementQty == 0m);
        events[0].Array("lines").Single().GetProperty("qty").GetDecimal().Should().Be(6m);
        events[4].Array("lines").Single().GetProperty("qty").GetDecimal().Should().Be(4m);
    }
}
