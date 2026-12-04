using System.Data;
using QuroErp.Contracts.Mm.ApPayments;
using QuroErp.Domain.Mm.ApPayments;

namespace QuroErp.Application.Mm.ApPayments;

/// <summary>mm_ap_payment row with the vendor name.</summary>
public sealed record ApPaymentRow(
    long Id, string ClsApNo, long? VendorId, string? VendorName, DateOnly ClsDt, string PayMethod, string CurrencyCode,
    decimal ExchangeRate, string? RefNo, decimal PayAmt, decimal TotalAmt, string? Remarks, DateTimeOffset UpdatedAt,
    DateTimeOffset? CreatedAt, string? CreatedBy, string? UpdatedBy);

/// <summary>mm_ap_clear row with the invoice it pays.</summary>
public sealed record ApClearRow(
    long Id, int Seq, long SupplierInvoiceId, string InvoiceNo, string Type, DateOnly InvoiceDt, DateOnly DueDt, string RefNo,
    decimal TotAmt, decimal BalAmt, decimal ClsAmt, decimal FxDiffBaseAmt)
{
    public StoredApClear ToStored() => new(Id, Seq, SupplierInvoiceId, ClsAmt);
}

public sealed record ApPaymentVendorRow(long Id, string? VName, string? CurrencyCode);

/// <summary>Header values to write (TotalAmt is the line sum, MM-BR-957).</summary>
public sealed record ApPaymentWrite(ApPaymentHeader Header, decimal TotalAmt);

/// <summary>AP payments (mm_ap_payment, mm_ap_clear, MM-UC-020). Callers pass their own transaction.</summary>
public interface IApPaymentRepository
{
    /// <summary>Newest payment date first.</summary>
    Task<IReadOnlyList<ApPaymentSummaryDto>> SearchAsync(
        ApPaymentSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the header row until the transaction ends; line seqs are counted under it (MM-BR-963).</param>
    Task<ApPaymentRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines in seq order.</summary>
    Task<IReadOnlyList<ApClearRow>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task<ApPaymentVendorRow?> FindVendorAsync(long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Locks the given supplier invoices in id order and reads them as they are after the lock (MM-BR-955). Ids that do not exist
    /// in the company are left out.
    /// </summary>
    Task<IReadOnlyList<PaymentInvoice>> LockInvoicesAsync(
        IReadOnlyCollection<long> invoiceIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new header id.</returns>
    Task<long> InsertAsync(
        string clsApNo, long businessPlaceId, ApPaymentWrite payment, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <returns>False when the header changed after updatedAt.</returns>
    Task<bool> UpdateAsync(
        long id, ApPaymentWrite payment, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the given lines, then writes the kept lines' date and exchange difference and inserts the new lines (Id null),
    /// all dated the payment date (MM-BR-960).
    /// </summary>
    Task WriteLinesAsync(
        long id, DateOnly clsDt, IReadOnlyList<ApClear> lines, IReadOnlyCollection<long> deletedLineIds, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Writes the invoices' paid amount, balance and status (MM-BR-955, MM-BR-761).</summary>
    Task UpdateInvoicesAsync(
        IReadOnlyList<InvoicePayment> invoices, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the lines, then the header (MM-BR-959).</summary>
    /// <returns>False when the header changed after updatedAt.</returns>
    Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// MM-BR-961: supplier invoices and Debit Memos of the vendor (in the currency, when given) that are not void and have a
    /// balance, by due date and number. Invoices the payment excludePaymentId already has are left out.
    /// </summary>
    Task<IReadOnlyList<OpenSupplierInvoiceDto>> FindOpenInvoicesAsync(
        long vendorId, string? currencyCode, long? excludePaymentId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
