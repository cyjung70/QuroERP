using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Mm.SupplierInvoices;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Mm.SupplierInvoices;

/// <summary>
/// SupplierInvoicePosted / SupplierInvoiceReversed with the invoice as stored (posting-events.md). The movements are its price
/// variances (PV): amount only, in the base currency.
/// </summary>
internal static class SupplierInvoicePosting
{
    public static PostingEvent Event(string eventType, SupplierInvoiceDto invoice, DateOnly eventDt, IReadOnlyList<GoodsMovement> movements) =>
        new(eventType, DocumentNumberFormat.SupplierInvoice.Prefix, invoice.Id, invoice.InvoiceNo, eventDt, new PostingPayload(
            invoice.VendorId, invoice.CurrencyCode, invoice.ExchangeRate, invoice.SupplyAmt, invoice.TaxAmt, invoice.TotAmt, invoice.TotBaseAmt,
            [.. invoice.Lines.Select(l => new PostingLine(
                l.Seq, l.ItemId, null, l.Qty, l.Prc, l.SupplyAmt, l.SupplyAmt, l.TaxAmt, l.TaxCodeId))],
            PostingMovement.Of(movements)));
}
