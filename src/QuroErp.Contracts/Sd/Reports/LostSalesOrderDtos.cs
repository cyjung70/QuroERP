namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Lost sales order report routes (SD-UC-008 summary, SD-UC-009 detail).</summary>
public static class LostSalesOrderRoutes
{
    public const string Summary = "api/sd/reports/lost-sales-order";

    public const string Detail = "api/sd/reports/lost-sales-order-detail";

    public const string PdfSuffix = ".pdf";

    public const string XlsxSuffix = ".xlsx";
}

/// <summary>
/// Lost sales order conditions (SD-BR-962, SD-BR-963). FromDt and ToDt are the order date period: without them 7 days ago to today
/// in the company time zone. ItemType (code ITEM_TYPE) and ItemClass (code ITEM_CLASS) narrow the items; ValidFlag Y or N filters by
/// the item's use flag (DISPLAY_OPTIONS), anything else gives every item. ItemCd is the start of the item code; the summary ignores
/// it.
/// </summary>
public sealed class LostSalesOrderQuery
{
    public string? ItemType { get; init; }

    public string? ItemClass { get; init; }

    public string? ValidFlag { get; init; }

    public DateOnly? FromDt { get; init; }

    public DateOnly? ToDt { get; init; }

    public string? ItemCd { get; init; }
}

/// <summary>
/// An item class of the summary: order, shipped and lost qty and amounts of the closed orders, amounts in the base currency
/// (SD-BR-962, SD-BR-981). ItemClass is null for items without a class.
/// </summary>
public sealed record LostSalesOrderRowDto(
    string? ItemClass, decimal SoQty, decimal SoAmt, decimal SalesQty, decimal SalesAmt, decimal LostQty, decimal LostAmt);

/// <summary>
/// A lost order line of the detail (SD-BR-963). OnhandQty is the item's current stock; SoPrc is in the order currency
/// (CurrencyCode); LostAmt is in the base currency (SD-BR-981).
/// </summary>
public sealed record LostSalesOrderDetailRowDto(
    long SalesOrderLineId, string? ItemClass, string? ItemCd, string? ItemName, string SoNo, string CName, DateOnly SoDt,
    DateOnly? DueDt, decimal OnhandQty, decimal SoQty, decimal ShippedQty, decimal LostQty, decimal SoPrc, string CurrencyCode,
    decimal LostAmt);
