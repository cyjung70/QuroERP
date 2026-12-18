using System.Data;
using QuroErp.Application.Common.Posting;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Sd.SalesInvoices;

/// <summary>
/// A sales invoice or Credit Memo as stored, for its posting event (posting-events.md): type IV or CM, header amounts as stored
/// (a Credit Memo's are negative), and its lines.
/// </summary>
public sealed record SalesDocumentForPosting(
    long Id, string Type, string DnNo, DateOnly DnDt, long CustomerId, string? CurrencyCode, decimal? ExchangeRate, decimal? SupplyAmt,
    decimal? TaxAmt, decimal? TotDnAmt, decimal? TotBaseAmt, IReadOnlyList<PostingLine> Lines);

/// <summary>Reads a sales invoice or Credit Memo of the company for its posting event, whatever its status.</summary>
public interface ISalesInvoicePostingRepository
{
    Task<SalesDocumentForPosting?> FindAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>SalesInvoicePosted / SalesInvoiceVoided for invoices and Credit Memos, and the consignment transfers of an invoice.</summary>
public static class SalesInvoicePosting
{
    /// <summary>The Credit Memo type of sd_sales_invoice.</summary>
    public const string CreditMemoType = "CM";

    /// <summary>The event of a stored invoice or Credit Memo; null when there is none (nothing to post).</summary>
    public static async Task<PostingEvent?> ReadAsync(
        this ISalesInvoicePostingRepository documents, string eventType, long? id, DateOnly? eventDt, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken) =>
        id is { } documentId && await documents.FindAsync(documentId, companyId, transaction, cancellationToken) is { } d
            ? Event(eventType, d, eventDt ?? d.DnDt)
            : null;

    /// <summary>
    /// The event of a stored document (posting-events.md 5.1): each line a GOODS line (SERVICE for a service item, which the
    /// publisher sets) whose source the repository read (the shipment it bills, or the document itself), then one TAX line per tax
    /// code with its supply amount as the tax base.
    /// </summary>
    public static PostingEvent Event(string eventType, SalesDocumentForPosting d, DateOnly eventDt)
    {
        ArgumentNullException.ThrowIfNull(d);
        var self = new PostingSource(DocType(d.Type), d.Id, d.DnNo);
        List<PostingLine> lines = [.. d.Lines.Select(l => l with { TxItem = PostingTxItems.Goods, PartnerId = d.CustomerId })];
        lines.AddRange(PostingLines.Tax(
            d.Lines.Where(l => l.TaxCodeId is not null)
                .Select(l => new PostingTaxPart(l.TaxCodeId!.Value, l.SupplyAmt ?? 0m, l.TaxAmt ?? 0m)),
            PostingLines.NextSeq(lines), self, d.CustomerId));
        return new(eventType, self.DocType, d.Id, d.DnNo, eventDt, new PostingPayload(
            d.CustomerId, d.CurrencyCode, d.ExchangeRate, d.SupplyAmt, d.TaxAmt, d.TotDnAmt, d.TotBaseAmt, lines, []));
    }

    /// <summary>
    /// StockTransferPosted / StockTransferReversed for the consignment moves an invoice or Credit Memo wrote (BILL_THEN_SHIP);
    /// null when it moved no stock.
    /// </summary>
    public static PostingEvent? Transfers(
        string eventType, string type, long id, string dnNo, DateOnly eventDt, IReadOnlyList<GoodsMovement> movements) =>
        movements.Count == 0
            ? null
            : new(eventType, DocType(type), id, dnNo, eventDt, PostingPayload.OfMovements(movements, new PostingSource(DocType(type), id, dnNo)));

    /// <summary>The document number type of a shipment, the source of the invoice lines that bill one.</summary>
    public static string ShipmentDocType => DocumentNumberFormat.Shipment.Prefix;

    /// <summary>The doc_type of an invoice (DN) or Credit Memo (CM).</summary>
    public static string DocType(string type) =>
        type == CreditMemoType ? DocumentNumberFormat.CreditMemo.Prefix : DocumentNumberFormat.SalesInvoice.Prefix;
}
