namespace QuroErp.Contracts.Mm.Reports;

/// <summary>Back order list route (MM-UC-007).</summary>
public static class BackOrderListRoutes
{
    public const string List = "api/mm/back-order-list";
}

/// <summary>Back order list condition (MM-UC-007): the goods receipt number, required, read in upper case.</summary>
public sealed class BackOrderListQuery
{
    public string? GrNo { get; init; }
}

/// <summary>
/// One order waiting for an item of the goods receipt (MM-BR-151): the item and its received qty, the customer, the order and the
/// qty still to ship (BoQty). SalesOrderPath is the address that opens the order on the sales order screen (MM-BR-152).
/// </summary>
public sealed record BackOrderRowDto(
    long ItemId, string? ItemCd, string? ItemName, decimal GrQty, long CustomerId, string CName, long SalesOrderId, string SoNo,
    DateOnly? SoDt, decimal BoQty, string SalesOrderPath);
