namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Monthly average sales report routes (SD-UC-023 summary, SD-UC-024 detail).</summary>
public static class MonthlyAverageSalesRoutes
{
    public const string Summary = "api/sd/reports/monthly-average-sales";

    public const string Detail = "api/sd/reports/monthly-average-sales-detail";

    public const string PdfSuffix = ".pdf";

    public const string XlsxSuffix = ".xlsx";
}

/// <summary>
/// Monthly average sales conditions (SD-BR-967, SD-BR-968). CurDt is the report date: without it today in the company time zone.
/// ItemClass is the item class of the detail (required there); the summary ignores it.
/// </summary>
public sealed class MonthlyAverageSalesQuery
{
    public DateOnly? CurDt { get; init; }

    public string? ItemClass { get; init; }
}

/// <summary>
/// A row of the monthly average sales report: an item class in the summary, an item of one item class in the detail (ItemId,
/// ItemCd and ItemName set). This year is January 1 to the report date; the average is per month (SD-BR-967); Qty14 to Amt365 are
/// the last 14, 30, 60, 90 and 365 days. Amounts are supply amounts in the base currency (SD-BR-981).
/// </summary>
public sealed record MonthlyAverageSalesRowDto(
    string? ItemClass, long? ItemId, string? ItemCd, string? ItemName, decimal ThisYearQty, decimal ThisYearAmt, decimal AvgQty,
    decimal AvgAmt, decimal Qty14, decimal Amt14, decimal Qty30, decimal Amt30, decimal Qty60, decimal Amt60, decimal Qty90,
    decimal Amt90, decimal Qty365, decimal Amt365);
