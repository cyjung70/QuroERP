using System.Data;
using QuroErp.Contracts.Sd.CreditMemos;

namespace QuroErp.Application.Sd.CreditMemos;

/// <summary>
/// sd_sales_invoice row of type CM with the customer's name and address. Qty and amounts are as stored, negative (SD-BR-201).
/// MadeByDocument is true when a line cancels an invoice line (SD-BR-145) or a sales return made it (SD-BR-557); OriginalDnNo is
/// that invoice's number. Restocked is true when a line took stock back (restock, a migrated Credit Memo, SD-BR-214). SalesReturnId
/// is the sales return that made it (SD-BR-558).
/// </summary>
public sealed record CreditMemoRow(
    long Id, string DnNo, string? Status, long CustomerId, string? CustomerName, string? Addr1, string? Addr2, string? City, string? State,
    string? Country, string? ZipCode, DateOnly DnDt, long WarehouseId, long? BusinessPlaceId, string CurrencyCode, decimal ExchangeRate,
    string? Rep, string? Remarks, IReadOnlyList<bool> Reasons, decimal SupplyAmt, decimal TaxAmt, decimal TotDnAmt, decimal TotBaseAmt,
    decimal BalAmt, bool MadeByDocument, string? OriginalDnNo, DateTimeOffset UpdatedAt, DateTimeOffset? CreatedAt, string? CreatedBy,
    string? UpdatedBy, bool Restocked, long? SalesReturnId = null, bool TaxIncluded = false);

/// <summary>sd_sales_invoice_line row of a Credit Memo with its item; qty and amounts as stored, negative.</summary>
public sealed record CreditMemoLineRow(
    long Id, int Seq, long ItemId, string? ItemCd, string? ItemName, string? Unit, decimal DnQty, decimal DnPrc, decimal DnAmt, decimal? StdPrc,
    long TaxCodeId, decimal SupplyAmt, decimal TaxAmt);

/// <summary>Header values a save writes, amounts negative (SD-BR-209); balance = total.</summary>
public sealed record CreditMemoSave(
    long CustomerId, DateOnly DnDt, string CurrencyCode, decimal ExchangeRate, long WarehouseId, string? Rep, string? Remarks,
    IReadOnlyList<bool> Reasons, decimal SupplyAmt, decimal TaxAmt, decimal TotDnAmt, decimal TotBaseAmt, bool TaxIncluded = false);

/// <summary>A line a save writes: qty and amounts negative, the price as entered. Id is a saved line to change; null adds one.</summary>
public sealed record CreditMemoLineSave(
    long? Id, int Seq, long ItemId, string? ItemName, decimal DnQty, decimal DnPrc, decimal DnAmt, long TaxCodeId, decimal SupplyAmt,
    decimal TaxAmt);

/// <summary>Tax kind of a Credit Memo line's tax code, for the KR amended tax invoice (SD-BR-232).</summary>
public sealed record CreditMemoTaxLine(int Seq, string TaxKind);

/// <summary>
/// Credit Memos (SD-UC-004) of the company <c>companyId</c>. Every query reads type CM only (SD-BR-120). Callers pass their own
/// transaction.
/// </summary>
public interface ICreditMemoRepository
{
    /// <summary>
    /// Newest first (dn_dt, dn_no), at most <paramref name="limit"/> rows. The customer name matches part of the name, ignoring case.
    /// </summary>
    Task<IReadOnlyList<CreditMemoRow>> SearchAsync(
        CreditMemoSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the header row until the transaction ends.</param>
    Task<CreditMemoRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines in seq order.</summary>
    Task<IReadOnlyList<CreditMemoLineRow>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Inserts the header (type CM, status OP, restock false on the lines) and its lines.</summary>
    /// <returns>The new id.</returns>
    Task<long> InsertAsync(
        string dnNo, long businessPlaceId, CreditMemoSave header, IReadOnlyList<CreditMemoLineSave> lines, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Writes the header, deletes these lines, changes the saved lines given and adds the new ones (SD-BR-211).</summary>
    /// <returns>false when updated_at no longer equals <paramref name="updatedAt"/>.</returns>
    Task<bool> UpdateAsync(
        long id, CreditMemoSave header, IReadOnlyCollection<long> deletedLineIds, IReadOnlyList<CreditMemoLineSave> lines,
        DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the Credit Memo and its lines.</summary>
    /// <returns>false when updated_at no longer equals <paramref name="updatedAt"/>.</returns>
    Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Tax kind of each line's tax code, in seq order (SD-BR-232).</summary>
    Task<IReadOnlyList<CreditMemoTaxLine>> FindTaxLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
