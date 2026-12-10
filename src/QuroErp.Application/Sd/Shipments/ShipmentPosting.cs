using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Sd.Shipments;

/// <summary>
/// GoodsIssuePosted / GoodsIssueReversed with the shipment as stored (posting-events.md). A shipment stores no amounts: its lines
/// carry qty and price, and the movements the cost of the issue.
/// </summary>
internal static class ShipmentPosting
{
    public static PostingEvent Event(string eventType, ShipmentDto shipment, DateOnly eventDt, IReadOnlyList<GoodsMovement> movements) =>
        new(eventType, DocumentNumberFormat.Shipment.Prefix, shipment.Id, shipment.ShipNo, eventDt, new PostingPayload(
            shipment.CustomerId, shipment.CurrencyCode, shipment.ExchangeRate, null, null, null, null,
            [.. shipment.Lines.Select(l => new PostingLine(l.Seq, l.ItemId, null, l.ShipQty, l.ShipPrc, null, TaxCodeId: l.TaxCodeId))],
            PostingMovement.Of(movements)));
}
