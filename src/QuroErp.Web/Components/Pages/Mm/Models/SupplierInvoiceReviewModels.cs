using QuroErp.Contracts.Mm.SupplierInvoices;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// A supplier invoice row of the review grid (/mm/supplier-invoice-review, review-grid.md 2). The editable header fields are the
/// vendor's invoice number, the due date and the remarks. Saved invoice lines cannot change (MM-BR-760), so the line grid is read
/// only and a save sends the rest of the invoice, its lines too, as it was read.
/// </summary>
public sealed class SupplierInvoiceReviewRow : ReviewDocument
{
    private SupplierInvoiceDto? _read;

    public string? RefNo { get; set; }

    public DateOnly? DueDt { get; set; }

    public string? Remarks { get; set; }

    /// <summary>The invoice as read (null until read).</summary>
    public SupplierInvoiceDto? Read => _read;

    public static SupplierInvoiceReviewRow From(SupplierInvoiceSummaryDto invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return new SupplierInvoiceReviewRow
        {
            Id = invoice.Id,
            DocNo = invoice.InvoiceNo,
            DocDt = invoice.InvoiceDt,
            PartnerName = invoice.VendorName,
            CurrencyCode = invoice.CurrencyCode,
            TotalAmt = invoice.TotAmt,
            ConfirmStatus = invoice.ConfirmStatus,
        };
    }

    /// <summary>Keeps the read of the invoice; the header fields follow with <see cref="ReviewDocument.ApplyDetail"/>.</summary>
    public void Keep(SupplierInvoiceDto invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        _read = invoice;
        SetRead(invoice.UpdatedAt, invoice.CanUnconfirm, invoice.ConfirmStatus, invoice.TotAmt);
    }

    public override void ApplyDetail()
    {
        if (_read is null)
        {
            return;
        }
        RefNo = _read.RefNo;
        DueDt = _read.DueDt;
        Remarks = _read.Remarks;
    }

    /// <summary>
    /// The update request: the invoice as read with this row's header fields; the VAT included flag is sent as read, since it
    /// cannot change once a line is saved (BC-BR-551).
    /// </summary>
    /// <param name="confirmPriceDifference">The answer to MM-W-754, or null to let the API ask (MM-BR-754).</param>
    public SaveSupplierInvoiceRequest ToRequest(bool? confirmPriceDifference)
    {
        var read = _read ?? throw new InvalidOperationException("The invoice is not read yet.");
        return new SaveSupplierInvoiceRequest(
            read.VendorId,
            Clean(RefNo),
            read.InvoiceDt,
            DueDt,
            read.Terms,
            read.ExchangeRate,
            read.TaxInvoiceReceived,
            Clean(Remarks),
            [.. read.Lines.OrderBy(l => l.Seq).Select(LineRequest)],
            read.UpdatedAt,
            confirmPriceDifference,
            read.TaxIncluded);
    }

    /// <summary>The lines of the read for the line grid.</summary>
    public IReadOnlyList<SupplierInvoiceLine> Lines() =>
        _read is null ? [] : [.. _read.Lines.OrderBy(l => l.Seq).Select(SupplierInvoiceLine.From)];

    // A saved line goes back as it was stored, with its Id (MM-BR-760)
    private static SaveSupplierInvoiceLineRequest LineRequest(SupplierInvoiceLineDto line) =>
        new(line.Id, line.GoodsReceiptLineId ?? 0, line.Qty, line.Prc, line.TaxCodeId, line.Deductible);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
