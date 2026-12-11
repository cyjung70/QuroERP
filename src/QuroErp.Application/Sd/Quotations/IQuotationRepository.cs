using System.Data;
using QuroErp.Contracts.Sd.Quotations;
using QuroErp.Domain.Sd.Quotations;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Application.Sd.Quotations;

/// <summary>Ship-to of a quotation, copied from the customer when the request leaves it empty.</summary>
public sealed record QuotationShipTo(
    string? ShipName, string? ShipAddr1, string? ShipAddr2, string? ShipCity, string? ShipState, string? ShipZipCode, string? ShipCountry,
    string? ShipPhone);

/// <summary>
/// sd_quotation row with the customer name and discount status. Status is the stored status (OP, LO); AllConverted is true when the
/// quotation has lines and every line is converted in full (SD-BR-654).
/// </summary>
public sealed record QuotationRow(
    long Id, string QuotationNo, string Status, long CustomerId, string? CustomerName, DateOnly QuotationDt, DateOnly ValidTo, string CurrencyCode,
    decimal ExchangeRate, bool TaxIncluded, string? LostReason, QuotationShipTo ShipTo, string? Remarks, string? DcStatus, decimal SupplyAmt,
    decimal TaxAmt, decimal TotAmt, decimal TotBaseAmt, bool AllConverted, DateTimeOffset UpdatedAt, DateTimeOffset? CreatedAt, string? CreatedBy,
    string? UpdatedBy);

/// <summary>sd_quotation_line row with the item code, unit and standard sales price.</summary>
public sealed record QuotationLineRow(
    long Id, int Seq, long ItemId, string? ItemCd, string? ItemName, string? Unit, decimal Qty, decimal Prc, decimal Amt, string? DcCd,
    decimal DcRate, decimal? StdPrc, long TaxCodeId, decimal SupplyAmt, decimal TaxAmt, decimal ConvertedQty);

/// <summary>A quotation to insert or update: header fields, the computed totals and lines (as computed for a sales order, SD-BR-651).</summary>
public sealed record QuotationWrite(
    long CustomerId, DateOnly QuotationDt, DateOnly ValidTo, string CurrencyCode, decimal ExchangeRate, QuotationShipTo ShipTo, string? Remarks,
    SalesOrderTotals Totals, IReadOnlyList<SalesOrderLine> Lines, bool TaxIncluded = false);

/// <summary>A line of an OP quotation with quantity left for sales orders (SD-BR-657).</summary>
public sealed record OpenQuotationLineRow(
    long QuotationLineId, long QuotationId, string QuotationNo, DateOnly QuotationDt, DateOnly ValidTo, int Seq, long ItemId, string? ItemCd,
    string? ItemName, string? Unit, decimal Qty, decimal ConvertedQty, decimal Prc, string? DcCd, decimal DcRate, long TaxCodeId);

/// <summary>Quotations (SD-UC-053). Callers pass their own transaction.</summary>
public interface IQuotationRepository
{
    /// <summary>
    /// Newest first (quotation_dt, quotation_no), at most <paramref name="limit"/> rows. The status condition is the visible status
    /// on <paramref name="today"/> (SD-BR-654).
    /// </summary>
    Task<IReadOnlyList<QuotationRow>> SearchAsync(
        QuotationSearchQuery query, DateOnly today, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the header row until the transaction ends.</param>
    Task<QuotationRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines in seq order.</summary>
    /// <param name="forUpdate">Locks the line rows until the transaction ends (after the header, as sales orders do).</param>
    Task<IReadOnlyList<QuotationLineRow>> FindLinesAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new id.</returns>
    /// <param name="businessPlaceId">bc_business_place.id of the quotation (BC-BR-321). It does not change after creation.</param>
    Task<long> InsertAsync(
        string quotationNo, long businessPlaceId, QuotationWrite quotation, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>Replaces the header and the lines: lines with an Id are updated, others added, missing ones deleted.</summary>
    /// <returns>false when updated_at no longer equals <paramref name="updatedAt"/> or a line id is not of this quotation.</returns>
    Task<bool> UpdateAsync(
        long id, QuotationWrite quotation, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>Deletes the quotation and its lines.</summary>
    /// <returns>false when updated_at no longer equals <paramref name="updatedAt"/>.</returns>
    Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Sets the stored status and the lost reason (SD-BR-655).</summary>
    /// <returns>false when updated_at no longer equals <paramref name="updatedAt"/>.</returns>
    Task<bool> SetStatusAsync(
        long id, string status, string? lostReason, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>
    /// The quotation lines with these ids and their quotations, locking the quotations and then the lines until the transaction ends,
    /// so two sales orders do not take the same remaining quantity (SD-BR-657, SD-BR-658).
    /// </summary>
    Task<IReadOnlyList<QuotationSourceLine>> LockSourceLinesAsync(
        IReadOnlyCollection<long> lineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Lines of OP quotations of the customer in the currency, with valid_to not before <paramref name="today"/> and quantity left
    /// (SD-BR-657), in quotation number and line order.
    /// </summary>
    Task<IReadOnlyList<OpenQuotationLineRow>> FindOpenLinesAsync(
        long customerId, string currencyCode, DateOnly today, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>converted_qty = the sum of the quantities of the sales order lines linked to each of these lines (SD-BR-658).</summary>
    Task RecalculateConvertedQtyAsync(
        IReadOnlyCollection<long> lineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
