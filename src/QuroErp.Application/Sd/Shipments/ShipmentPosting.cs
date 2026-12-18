using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Sd.Shipments;

/// <summary>
/// GoodsIssuePosted / GoodsIssueReversed with the shipment as stored (posting-events.md). A shipment stores no amounts: its lines
/// carry qty and price, and the movements the cost of the issue. Each line is a STOCK line at the cost its movements moved (base
/// currency, signed) whose source is the sales order line it ships (the shipment itself for a line without one, 5.1).
/// </summary>
internal static class ShipmentPosting
{
    public static PostingEvent Event(string eventType, ShipmentDto shipment, DateOnly eventDt, IReadOnlyList<GoodsMovement> movements)
    {
        var self = new PostingSource(DocumentNumberFormat.Shipment.Prefix, shipment.Id, shipment.ShipNo);
        return new(eventType, self.DocType, shipment.Id, shipment.ShipNo, eventDt, new PostingPayload(
            shipment.CustomerId, shipment.CurrencyCode, shipment.ExchangeRate, null, null, null, null,
            [.. shipment.Lines.Select(l =>
            {
                var cost = PostingLines.StockAmount(movements, l.Seq);
                return new PostingLine(l.Seq, l.ItemId, null, l.ShipQty, l.ShipPrc, cost, TaxCodeId: l.TaxCodeId)
                {
                    TxItem = PostingTxItems.Stock,
                    PartnerId = shipment.CustomerId,
                    WarehouseId = l.WarehouseId,
                    BaseAmt = cost,
                }.From(l.SalesOrderLineId is { } soLineId
                    ? new PostingSource(DocumentNumberFormat.SalesOrder.Prefix, null, l.SoNo, soLineId)
                    : self.Line(l.Id));
            })],
            PostingMovement.Of(movements)));
    }
}
