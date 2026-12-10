using System.Data;
using QuroErp.Contracts.Sd.ArReceipts;
using QuroErp.Domain.Sd.ArReceipts;

namespace QuroErp.Application.Sd.ArReceipts;

/// <summary>sd_ar_receipt row with the customer name.</summary>
public sealed record ArReceiptRow(
    long Id, string ClsArNo, long? CustomerId, string? CustomerName, DateOnly ClsDt, string PayMethod, string CurrencyCode,
    decimal ExchangeRate, string? RefNo, decimal ReceiveAmt, decimal TotalAmt, decimal DcAmt, string? Remarks, DateTimeOffset UpdatedAt,
    DateTimeOffset? CreatedAt, string? CreatedBy, string? UpdatedBy);

/// <summary>sd_ar_clear row with the invoice it clears and the Credit Memos applied to that invoice.</summary>
public sealed record ArClearRow(
    long Id, int Seq, long SalesInvoiceId, string DnNo, DateOnly? DnDt, DateOnly? DueDt, decimal TotDnAmt, decimal BalAmt, decimal ClsAmt,
    decimal CreditAmt, decimal DcAmt, decimal FxDiffBaseAmt)
{
    public StoredArClear ToStored() => new(Id, Seq, SalesInvoiceId, ClsAmt, DcAmt);
}

public sealed record ArReceiptCustomerRow(long Id, string? CName, string? CurrencyCode);

/// <summary>Header values to write (TotalAmt and DcAmt are the line sums, SD-BR-707).</summary>
public sealed record ArReceiptWrite(ArReceiptHeader Header, decimal TotalAmt, decimal DcAmt);

/// <summary>AR receipts (sd_ar_receipt, sd_ar_clear, SD-UC-029). Callers pass their own transaction.</summary>
public interface IArReceiptRepository
{
    /// <summary>Newest receipt date first.</summary>
    Task<IReadOnlyList<ArReceiptSummaryDto>> SearchAsync(
        ArReceiptSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the header row until the transaction ends; line seqs are counted under it (SD-BR-713).</param>
    Task<ArReceiptRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines in seq order.</summary>
    Task<IReadOnlyList<ArClearRow>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task<ArReceiptCustomerRow?> FindCustomerAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Locks the given sales invoices in id order and reads them as they are after the lock (SD-BR-705). Ids that do not exist in
    /// the company are left out.
    /// </summary>
    Task<IReadOnlyList<ReceiptInvoice>> LockInvoicesAsync(
        IReadOnlyCollection<long> invoiceIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new header id.</returns>
    Task<long> InsertAsync(
        string clsArNo, long businessPlaceId, ArReceiptWrite receipt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <returns>False when the header changed after updatedAt.</returns>
    Task<bool> UpdateAsync(
        long id, ArReceiptWrite receipt, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the given lines, then writes the kept lines' date and exchange difference and inserts the new lines (Id null),
    /// all dated the receipt date (SD-BR-710).
    /// </summary>
    Task WriteLinesAsync(
        long id, DateOnly clsDt, IReadOnlyList<ArClear> lines, IReadOnlyCollection<long> deletedLineIds, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Writes the invoices' balance and status (SD-BR-705, SD-BR-712).</summary>
    Task UpdateInvoicesAsync(
        IReadOnlyList<InvoiceReceipt> invoices, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the lines, then the header (SD-BR-709).</summary>
    /// <returns>False when the header changed after updatedAt.</returns>
    Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// SD-BR-711, SD-BR-721: sales invoices (not Credit Memos) of the customer (in the currency, when given) that are not void and
    /// have a balance above 0, by invoice date and number. Invoices the receipt excludeReceiptId already has are left out.
    /// </summary>
    Task<IReadOnlyList<OpenSalesInvoiceDto>> FindOpenInvoicesAsync(
        long customerId, string? currencyCode, long? excludeReceiptId, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);
}
