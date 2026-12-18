using System.Data;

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

    /// <summary>bc_business_place.id the document was made with (BC-BR-321); null when the header does not exist.</summary>
    Task<long?> FindBusinessPlaceIdAsync(
        ConfirmableDocument document, long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
