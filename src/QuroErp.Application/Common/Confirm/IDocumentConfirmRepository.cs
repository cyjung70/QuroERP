using System.Data;
using QuroErp.Domain.Common;

namespace QuroErp.Application.Common.Confirm;

/// <summary>
/// Confirm status of the sales order, shipment, goods receipt and supplier invoice headers (document-state.md 1). The services save
/// a document as before and mark a draft in the same transaction (BC-BR-601), and the next steps ask for the drafts among the
/// lines they take (BC-BR-603).
/// </summary>
public interface IDocumentConfirmRepository
{
    /// <summary>Marks the document a draft (DR) and clears its confirmed_at and confirmed_by.</summary>
    Task SetDraftAsync(ConfirmDocument document, long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The confirm status of the document; null when it is not there.</summary>
    Task<string?> FindStatusAsync(ConfirmDocument document, long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Numbers of the draft documents among the ids, in number order (BC-BR-603).</summary>
    Task<IReadOnlyList<string>> FindDraftNosAsync(
        ConfirmDocument document, IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Numbers of the draft documents that own any of the lines, in number order (BC-BR-603).</summary>
    Task<IReadOnlyList<string>> FindDraftNosByLinesAsync(
        ConfirmDocument document, IReadOnlyCollection<long> lineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
