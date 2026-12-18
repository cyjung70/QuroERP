using System.Data;
using QuroErp.Domain.Common;

namespace QuroErp.Application.Common.DocumentConfirm;

/// <summary>The documents with a draft and confirmed status (document-state.md 1).</summary>
public enum ConfirmableDocument
{
    SalesOrder,
    Shipment,
    GoodsReceipt,
    SupplierInvoice,
}

/// <summary>The confirm status columns of the four document headers (document-state.md 1, BC-BR-605).</summary>
public interface IDocumentConfirmRepository
{
    /// <summary>
    /// Sets the draft header to CF with confirmed_at and confirmed_by of this confirmation, and touches updated_at and updated_by.
    /// </summary>
    /// <returns>false when the header is not a draft of the company (any more).</returns>
    Task<bool> MarkConfirmedAsync(
        ConfirmableDocument document, long id, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Sets the confirmed header back to DR, clears confirmed_at and confirmed_by and touches updated_at and updated_by
    /// (document-state.md 4, BC-BR-608).
    /// </summary>
    /// <returns>false when the header is not a confirmed document of the company (any more).</returns>
    Task<bool> MarkDraftAsync(
        ConfirmableDocument document, long id, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The first next-stage document of document-state.md 4, drafts included (BC-BR-607): a sales order's shipments (not void) and
    /// invoices of its lines (not void); a shipment's sales invoices that bill its lines (not void, its own SHIP_AND_BILL invoice
    /// excluded); a goods receipt's supplier invoices (not void) and vendor returns (not void); a supplier invoice's payments,
    /// which also apply a Debit Memo to it. Null when there is none.
    /// </summary>
    Task<NextDocument?> FindNextDocumentAsync(
        ConfirmableDocument document, long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>bc_company.close_year_month: the first inventory month not closed yet (YYYYMM); null when no month is closed.</summary>
    Task<string?> FindCloseYearMonthAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>bc_business_place.id the document was made with (BC-BR-321); null when the header does not exist.</summary>
    Task<long?> FindBusinessPlaceIdAsync(
        ConfirmableDocument document, long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
