using System.Data;
using QuroErp.Application.Sd.CreditMemos;
using QuroErp.Contracts.Sd.SalesReturns;
using QuroErp.Domain.Sd.SalesReturns;

namespace QuroErp.Application.Sd.SalesReturns;

/// <summary>sd_sales_return row with the shipment number and the customer name.</summary>
public sealed record SalesReturnRow(
    long Id, string ReturnNo, long ShipmentId, string ShipNo, long CustomerId, string? CustomerName, long BusinessPlaceId,
    DateOnly ReturnDt, string Status, DateOnly? VoidDt, IReadOnlyList<bool> Reasons, string? Remarks, DateTimeOffset UpdatedAt,
    DateTimeOffset? CreatedAt, string? CreatedBy, string? UpdatedBy);

/// <summary>sd_sales_return_line row with the codes it names.</summary>
public sealed record SalesReturnLineRow(
    long Id, int Seq, long ShipmentLineId, int ShipSeq, long ItemId, string? ItemCd, string? ItemName, string? Unit, long WarehouseId,
    string? WarehouseCode, long LocationId, string? LocationCode, long LotId, string? LotNo, decimal ReturnQty, decimal UnbilledQty,
    decimal CreditQty, decimal CostPrc);

/// <summary>The Credit Memo a sales return made (sd_sales_invoice type CM), total and balance as stored, negative.</summary>
public sealed record SalesReturnCreditMemoRow(long Id, string DnNo, string? Status, decimal TotDnAmt, decimal BalAmt);

/// <summary>A shipment line of a stock item with its codes and running totals, for "import shipment lines" (SD-BR-553).</summary>
public sealed record SalesReturnableLineRow(
    long ShipmentLineId, int ShipSeq, long ItemId, string? ItemCd, string? ItemName, string? Unit, long WarehouseId,
    string? WarehouseCode, string? LotNo, bool LotManaged, decimal ShipQty, decimal BilledQty, decimal ReturnedQty,
    decimal ReturnedUnbilledQty);

/// <summary>Header values of a new return.</summary>
public sealed record SalesReturnWrite(
    long ShipmentId, long CustomerId, long BusinessPlaceId, DateOnly ReturnDt, IReadOnlyList<bool> Reasons, string? Remarks,
    IReadOnlyList<SalesReturnLine> Lines);

/// <summary>A Credit Memo line a return writes: the line (qty and amounts negative), its warehouse and the return line it credits.</summary>
public sealed record SalesReturnMemoLine(CreditMemoLineSave Line, long WarehouseId, int ReturnSeq);

/// <summary>Sales returns (sd_sales_return, sd_sales_return_line, SD-UC-052). Callers pass their own transaction.</summary>
public interface ISalesReturnRepository
{
    /// <summary>Newest return date first.</summary>
    Task<IReadOnlyList<SalesReturnSummaryDto>> SearchAsync(
        SalesReturnSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the header row until the transaction ends.</param>
    Task<SalesReturnRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines in seq order.</summary>
    Task<IReadOnlyList<SalesReturnLineRow>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the Credit Memo row until the transaction ends.</param>
    Task<SalesReturnCreditMemoRow?> FindCreditMemoAsync(
        long salesReturnId, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Locks the shipment row (as shipment and invoice saves do) and reads it. Null when it does not exist.</summary>
    Task<ReturnShipment?> LockShipmentAsync(long shipmentId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The shipment's lines with their item, lot and running totals (SD-BR-553, SD-BR-556).</summary>
    Task<IReadOnlyList<ReturnShipmentLine>> FindShipmentLinesAsync(
        long shipmentId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The shipment's issue movements still in force, own items and Kit components, in id order (SD-BR-555).</summary>
    Task<IReadOnlyList<ShipmentIssue>> FindShipmentIssuesAsync(
        long shipmentId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Stock item lines of a shipment that is not void, with their codes, in line order (SD-BR-553).</summary>
    Task<IReadOnlyList<SalesReturnableLineRow>> FindReturnableLinesAsync(
        long shipmentId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The invoice lines (type IV, not void) that billed the shipment lines, newest invoice first (SD-BR-557): the lines that
    /// name the shipment line, and the BILL_THEN_SHIP invoice line a shipment line shipped.
    /// </summary>
    Task<IReadOnlyList<CreditSource>> FindCreditSourcesAsync(
        IReadOnlyCollection<long> shipmentLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Credit qty of the returns that are not void, by shipment line (SD-BR-557).</summary>
    Task<IReadOnlyDictionary<long, decimal>> FindCreditedQtyAsync(
        IReadOnlyCollection<long> shipmentLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new header id and the line ids by seq.</returns>
    Task<(long Id, IReadOnlyDictionary<int, long> LineIds)> InsertAsync(
        string returnNo, SalesReturnWrite write, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Adds to sd_shipment_line.returned_qty and returned_unbilled_qty (negative to take back, SD-BR-556, SD-BR-559).</summary>
    Task AddShipmentLineQtyAsync(
        IReadOnlyDictionary<long, (decimal Returned, decimal ReturnedUnbilled)> qtyByShipmentLine, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Sets the shipment status (SD-BR-166) unless it is void.</summary>
    Task SetShipmentStatusAsync(long shipmentId, string status, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Writes the Credit Memo of a return (type CM, balance = total) and its lines linked to the return lines (SD-BR-557).</summary>
    /// <param name="returnLineIds">The return line ids by return seq.</param>
    /// <returns>The new sales invoice id.</returns>
    Task<long> InsertCreditMemoAsync(
        string dnNo, long businessPlaceId, long salesReturnId, CreditMemoSave header, IReadOnlyList<SalesReturnMemoLine> lines,
        IReadOnlyDictionary<int, long> returnLineIds, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Sets status VO and the void date (SD-BR-559).</summary>
    /// <returns>False when the header changed after updatedAt.</returns>
    Task<bool> VoidAsync(
        long id, DateTimeOffset updatedAt, DateOnly voidDt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>Sets the Credit Memo's status VO and its amounts and balance 0 (SD-BR-559).</summary>
    Task VoidCreditMemoAsync(long salesInvoiceId, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Original RT movements of the return not reversed yet (MM-BR-601).</summary>
    Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(string returnNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
