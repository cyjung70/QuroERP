using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Mm.GoodsReceipts;

/// <summary>GoodsReceiptPosted / GoodsReceiptReversed with the receipt as stored (posting-events.md).</summary>
internal static class GoodsReceiptPosting
{
    public static PostingEvent Event(string eventType, GoodsReceiptDto receipt, DateOnly eventDt, IReadOnlyList<GoodsMovement> movements) =>
        new(eventType, DocumentNumberFormat.GoodsReceipt.Prefix, receipt.Id, receipt.GrNo, eventDt, new PostingPayload(
            receipt.VendorId, receipt.CurrencyCode, receipt.ExchangeRate, receipt.SupplyAmt, receipt.TaxAmt, receipt.TotGrAmt,
            receipt.TotBaseAmt,
            [.. receipt.Lines.Select(l => new PostingLine(
                l.Seq, l.ItemId, null, l.GrQty, l.GrPrc, l.GrAmt, l.SupplyAmt, l.TaxAmt, l.TaxCodeId))],
            PostingMovement.Of(movements)));
}
