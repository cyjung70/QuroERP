using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Mm.GoodsReceipts;

/// <summary>
/// GoodsReceiptPosted / GoodsReceiptReversed with the receipt as stored (posting-events.md). Each line is a GOODS line at its
/// stored amount whose source is the receipt itself, not the order (5.1).
/// </summary>
internal static class GoodsReceiptPosting
{
    public static PostingEvent Event(string eventType, GoodsReceiptDto receipt, DateOnly eventDt, IReadOnlyList<GoodsMovement> movements)
    {
        var self = new PostingSource(DocumentNumberFormat.GoodsReceipt.Prefix, receipt.Id, receipt.GrNo);
        return new(eventType, self.DocType, receipt.Id, receipt.GrNo, eventDt, new PostingPayload(
            receipt.VendorId, receipt.CurrencyCode, receipt.ExchangeRate, receipt.SupplyAmt, receipt.TaxAmt, receipt.TotGrAmt,
            receipt.TotBaseAmt,
            [.. receipt.Lines.Select(l => new PostingLine(
                l.Seq, l.ItemId, null, l.GrQty, l.GrPrc, l.GrAmt, l.SupplyAmt, l.TaxAmt, l.TaxCodeId)
            {
                TxItem = PostingTxItems.Goods,
                PartnerId = receipt.VendorId,
                WarehouseId = l.WarehouseId,
            }.From(self.Line(l.Id)))],
            PostingMovement.Of(movements)));
    }
}
