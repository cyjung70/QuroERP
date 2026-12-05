using System.Data;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Domain.Sd.CreditApplications;

namespace QuroErp.Application.Sd.CreditApplications;

/// <summary>
/// A sales invoice as the application window reads it (SD-BR-259): PaidAmt is what receipts took off (amount and discount) and
/// AppliedAmt what Credit Memos took off by every path.
/// </summary>
public sealed record ApplyInvoiceRow(
    long Id, string DnNo, string Type, string? Status, long CustomerId, string? CustomerName, string CurrencyCode, decimal ExchangeRate,
    decimal TotDnAmt, decimal BalAmt, decimal PaidAmt, decimal AppliedAmt, DateTimeOffset UpdatedAt)
{
    public ApplyDocument ToDocument() => new(Id, DnNo, Type, Status, CustomerId, CurrencyCode, ExchangeRate, TotDnAmt, BalAmt);
}

/// <summary>sd_cm_apply row: one per invoice and path (SD-BR-254).</summary>
public sealed record CmApplyRow(long Id, decimal TotalAmt, DateOnly ClsDt);

/// <summary>sd_cm_clear row with its Credit Memo; TotDnAmt is the Credit Memo's total as stored (negative).</summary>
public sealed record CmClearRow(
    long Id, long CreditMemoId, string CmNo, DateOnly? CmDt, decimal TotDnAmt, DateOnly ClsDt, decimal ClsAmt, decimal CreditAmt,
    decimal FxDiffBaseAmt)
{
    public StoredCmClear ToStored() => new(Id, CreditMemoId, ClsDt, ClsAmt, CreditAmt);
}

/// <summary>Credit Memo applications (sd_cm_apply, sd_cm_clear, SD-UC-030). Callers pass their own transaction.</summary>
public interface ICreditApplicationRepository
{
    /// <param name="forUpdate">Locks the invoice row until the transaction ends, before any Credit Memo is locked.</param>
    /// <returns>Null when the sales invoice (of any type) is not in the company.</returns>
    Task<ApplyInvoiceRow?> FindInvoiceAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task<CmApplyRow?> FindHeaderAsync(
        long salesInvoiceId, string applyFlag, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The application's lines in id order (the order they were applied).</summary>
    Task<IReadOnlyList<CmClearRow>> FindLinesAsync(long cmApplyId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// SD-BR-259: the customer's Credit Memos in the currency that are not void and have credit left (balance below 0), by date and
    /// number, amounts positive.
    /// </summary>
    Task<IReadOnlyList<AvailableCreditMemoDto>> FindCreditMemosAsync(
        long customerId, string currencyCode, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>SD-BR-118: the credit the customer's Credit Memos that are not void have left, in every currency, positive.</summary>
    Task<decimal> FindAvailableCreditAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// SD-BR-260: the saved lines of both paths of the given invoices, by invoice number, apply date and line id. Ids not in the
    /// company are left out.
    /// </summary>
    Task<IReadOnlyList<CreditApplicationHistoryDto>> FindHistoryAsync(
        IReadOnlyCollection<long> salesInvoiceIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Locks the given sales invoice rows in id order and reads them as they are after the lock (SD-BR-253). Ids not in the
    /// company are left out.
    /// </summary>
    Task<IReadOnlyList<ApplyDocument>> LockDocumentsAsync(
        IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new header id.</returns>
    Task<long> InsertHeaderAsync(
        long salesInvoiceId, string applyFlag, decimal totalAmt, DateOnly clsDt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    Task UpdateHeaderAsync(
        long id, decimal totalAmt, DateOnly clsDt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the header; its lines must be gone (SD-BR-256).</summary>
    Task DeleteHeaderAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the given lines of the header, then inserts the new ones.</summary>
    Task WriteLinesAsync(
        long cmApplyId, IReadOnlyList<CmClear> added, IReadOnlyCollection<long> deletedLineIds, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Writes the documents' balance and status (SD-BR-253).</summary>
    Task UpdateDocumentsAsync(
        IReadOnlyList<DocumentBalance> documents, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
