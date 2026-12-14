namespace QuroErp.Contracts.Mm.PurchaseSimulations;

/// <summary>Purchase simulation API routes (MM-UC-002).</summary>
public static class PurchaseSimulationRoutes
{
    /// <summary>GET list of saved simulations (query <see cref="PurchaseSimulationSearchQuery"/>), POST save; GET, PUT, DELETE {Base}/{id}.</summary>
    public const string Base = "api/mm/purchase-simulations";

    /// <summary>GET {Base}/sources with <see cref="PurchaseSimulationSourceQuery"/>: the source list (MM-BR-501~506).</summary>
    public const string Sources = "sources";

    /// <summary>GET {Base}/sources.xlsx with <see cref="PurchaseSimulationSourceQuery"/>: rows with a recommended quantity (MM-BR-509).</summary>
    public const string SourcesXlsx = "sources.xlsx";

    /// <summary>POST {Base}/purchase-orders with <see cref="CreateSimulationPurchaseOrderRequest"/> (MM-BR-508, MM-BR-513).</summary>
    public const string PurchaseOrders = "purchase-orders";

    /// <summary>Most rows the saved simulation list returns, newest first.</summary>
    public const int MaxListSize = 200;
}

/// <summary>
/// Source list conditions (MM-BR-501, MM-BR-505). ItemClass is code ITEM_CLASS; ItemCd matches the start of the item code
/// (upper case). ValidFlag is code DISPLAY_OPTIONS: Y in use (default), N not in use, ALL both. Offset is the OFFSET code value
/// in percent, 0 by default.
/// </summary>
public sealed record PurchaseSimulationSourceQuery(string? ItemClass, string? ItemCd, string? ValidFlag, decimal? Offset);

/// <summary>
/// One source row (MM-BR-502~506). M2Qty, M1Qty and M0Qty are the invoiced quantities of the month before last, last month and
/// this month up to today (credit memos subtract); SalesTotalQty is their sum. RopQty is the item's reorder point and
/// OffsetRopQty the base quantity after the offset. AvailableQty = OnhandQty + OpenPoQty − OpenSoQty, DiffQty =
/// OffsetRopQty − AvailableQty and EstimatedPoQty = max(0, ceil(DiffQty)), the default order quantity.
/// </summary>
public sealed record PurchaseSimulationSourceDto(
    long ItemId,
    string ItemCd,
    string? ItemName,
    string? ItemClass,
    decimal M2Qty,
    decimal M1Qty,
    decimal M0Qty,
    decimal SalesTotalQty,
    decimal OpenSoQty,
    decimal OpenPoQty,
    decimal RopQty,
    decimal OffsetRopQty,
    decimal OnhandQty,
    decimal AvailableQty,
    decimal DiffQty,
    decimal EstimatedPoQty);

/// <summary>A chosen line to order: the item and its order quantity, which must be above 0 (MM-BR-507).</summary>
public sealed record SimulationOrderLineRequest(long ItemId, decimal OrderQty);

/// <summary>
/// Creates one draft purchase order (DR) for the vendor with the chosen lines, from the source list or an opened simulation
/// (MM-BR-508, MM-BR-513). The order date is today in the company time zone; currency and tax code are the vendor's defaults and
/// each unit price is the vendor's price group price, else the item's standard purchase price. A saved simulation is not changed.
/// </summary>
public sealed record CreateSimulationPurchaseOrderRequest(long? VendorId, IReadOnlyList<SimulationOrderLineRequest> Lines);

/// <summary>The purchase order the simulation created: its id and number to show (MM-BR-508).</summary>
public sealed record SimulationPurchaseOrderDto(long Id, string PoNo);

/// <summary>
/// One line to save: the item and the order quantity (0 or more), null for the recommended quantity (MM-BR-507, MM-BR-510).
/// The server calculates the stored values again with <see cref="SavePurchaseSimulationRequest.Offset"/>.
/// </summary>
public sealed record SavePurchaseSimulationLineRequest(long ItemId, decimal? OrderQty);

/// <summary>
/// Saves the source rows as one simulation dated today in the company time zone (MM-BR-510). Offset is the percentage the
/// source list used (MM-BR-505). Lines are stored in the order given.
/// </summary>
public sealed record SavePurchaseSimulationRequest(decimal? Offset, string? Remarks, IReadOnlyList<SavePurchaseSimulationLineRequest> Lines);

/// <summary>Find conditions; all optional. PsNo matches the start of the number, Remarks any part of the remarks (MM-BR-511).</summary>
public sealed record PurchaseSimulationSearchQuery(string? PsNo, DateOnly? FromDt, DateOnly? ToDt, string? Remarks);

public sealed record PurchaseSimulationSummaryDto(long Id, string PsNo, DateOnly PsDt, string? Remarks, int LineCount, DateTimeOffset UpdatedAt);

/// <summary>A saved simulation with the values stored when it was saved; they are never calculated again (MM-BR-511).</summary>
public sealed record PurchaseSimulationDto(
    long Id,
    string PsNo,
    DateOnly PsDt,
    string? Remarks,
    IReadOnlyList<PurchaseSimulationLineDto> Lines,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CreatedAt = null,
    string? CreatedBy = null,
    string? UpdatedBy = null);

/// <summary>
/// One saved line. RopQty is the base quantity after the offset (MM-BR-505) as saved; EstimatedPoQty the recommended and
/// OrderQty the order quantity the user kept or changed (MM-BR-507, MM-BR-512).
/// </summary>
public sealed record PurchaseSimulationLineDto(
    long Id,
    int Seq,
    long ItemId,
    string? ItemCd,
    string? ItemName,
    decimal M2Qty,
    decimal M1Qty,
    decimal M0Qty,
    decimal SalesTotalQty,
    decimal OpenSoQty,
    decimal OpenPoQty,
    decimal RopQty,
    decimal OnhandQty,
    decimal EstimatedPoQty,
    decimal OrderQty);

/// <summary>A kept line and its order quantity (0 or more). Only the order quantity can change (MM-BR-512).</summary>
public sealed record UpdatePurchaseSimulationLineRequest(long Id, decimal OrderQty);

/// <summary>
/// Changes the remarks and the order quantities. Lines left out are deleted. UpdatedAt must equal the stored value, else 409
/// Common-E-004 (MM-BR-512).
/// </summary>
public sealed record UpdatePurchaseSimulationRequest(string? Remarks, IReadOnlyList<UpdatePurchaseSimulationLineRequest> Lines, DateTimeOffset UpdatedAt);
