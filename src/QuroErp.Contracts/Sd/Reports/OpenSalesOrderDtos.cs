namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Open sales order report routes (SD-UC-006 summary, SD-UC-007 detail).</summary>
public static class OpenSalesOrderRoutes
{
    public const string Summary = "api/sd/reports/open-sales-order";

    public const string Detail = "api/sd/reports/open-sales-order-detail";

    public const string PdfSuffix = ".pdf";

    public const string XlsxSuffix = ".xlsx";
}

/// <summary>
/// Open sales order conditions (SD-BR-960, SD-BR-961). FromDt and ToDt are the order date period: without them 7 days ago to today
/// in the company time zone. CName is the start of the customer name. CustomerId limits the detail to one customer; the summary
/// ignores it.
/// </summary>
public sealed class OpenSalesOrderQuery
{
    public DateOnly? FromDt { get; init; }

    public DateOnly? ToDt { get; init; }

    public string? CName { get; init; }

    public long? CustomerId { get; init; }
}

/// <summary>A customer of the summary: order, shipped and remaining amounts in the base currency (SD-BR-960, SD-BR-981).</summary>
public sealed record OpenSalesOrderRowDto(long CustomerId, string CName, decimal SoAmt, decimal ShippedAmt, decimal RemainAmt);

/// <summary>
/// An order line of the detail with qty still to ship (SD-BR-961). SoPrc is in the order currency (CurrencyCode); RemainAmt is
/// in the base currency (SD-BR-981).
/// </summary>
public sealed record OpenSalesOrderDetailRowDto(
    long SalesOrderLineId, long CustomerId, string CName, string? ItemCd, string? ItemName, string SoNo, DateOnly SoDt, DateOnly? DueDt,
    decimal SoQty, decimal ShippedQty, decimal RemainQty, decimal SoPrc, string CurrencyCode, decimal RemainAmt);
