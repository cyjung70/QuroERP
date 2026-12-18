using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Mm.SupplierInvoices;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Mm.SupplierInvoices;

/// <summary>
/// SupplierInvoicePosted / SupplierInvoiceReversed with the invoice as stored (posting-events.md). The movements are its price
/// variances (PV): amount only, in the base currency. Each line is a GOODS line whose source is the goods receipt it bills (the
/// invoice itself for a line without one), followed by one TAX line per tax code and deductibility (5.1).
/// </summary>
internal static class SupplierInvoicePosting
{
    public static PostingEvent Event(string eventType, SupplierInvoiceDto invoice, DateOnly eventDt, IReadOnlyList<GoodsMovement> movements)
    {
        var self = new PostingSource(DocumentNumberFormat.SupplierInvoice.Prefix, invoice.Id, invoice.InvoiceNo);
        List<PostingLine> lines = [.. invoice.Lines.Select(l => new PostingLine(
            l.Seq, l.ItemId, null, l.Qty, l.Prc, l.SupplyAmt, l.SupplyAmt, l.TaxAmt, l.TaxCodeId)
        {
            TxItem = PostingTxItems.Goods,
            PartnerId = invoice.VendorId,
        }.From(l.GoodsReceiptLineId is { } grLineId
            ? new PostingSource(DocumentNumberFormat.GoodsReceipt.Prefix, null, l.GrNo, grLineId)
            : self.Line(l.Id)))];
        lines.AddRange(PostingLines.Tax(
            invoice.Lines.Select(l => new PostingTaxPart(l.TaxCodeId, l.SupplyAmt, l.TaxAmt, l.Deductible)),
            PostingLines.NextSeq(lines), self, invoice.VendorId));
        return new(eventType, self.DocType, invoice.Id, invoice.InvoiceNo, eventDt, new PostingPayload(
            invoice.VendorId, invoice.CurrencyCode, invoice.ExchangeRate, invoice.SupplyAmt, invoice.TaxAmt, invoice.TotAmt, invoice.TotBaseAmt,
            lines, PostingMovement.Of(movements)));
    }
}
