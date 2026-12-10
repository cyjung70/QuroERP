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

    public static PostingEvent Event(string eventType, SalesDocumentForPosting d, DateOnly eventDt) =>
        new(eventType, DocType(d.Type), d.Id, d.DnNo, eventDt, new PostingPayload(
            d.CustomerId, d.CurrencyCode, d.ExchangeRate, d.SupplyAmt, d.TaxAmt, d.TotDnAmt, d.TotBaseAmt, d.Lines, []));

    /// <summary>
    /// StockTransferPosted / StockTransferReversed for the consignment moves an invoice or Credit Memo wrote (BILL_THEN_SHIP);
    /// null when it moved no stock.
    /// </summary>
    public static PostingEvent? Transfers(
        string eventType, string type, long id, string dnNo, DateOnly eventDt, IReadOnlyList<GoodsMovement> movements) =>
        movements.Count == 0 ? null : new(eventType, DocType(type), id, dnNo, eventDt, PostingPayload.OfMovements(movements));

    private static string DocType(string type) =>
        type == CreditMemoType ? DocumentNumberFormat.CreditMemo.Prefix : DocumentNumberFormat.SalesInvoice.Prefix;
}
