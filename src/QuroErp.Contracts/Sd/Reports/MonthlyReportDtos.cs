namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Monthly report routes (SD-UC-043).</summary>
public static class MonthlyReportRoutes
{
    public const string Report = "api/sd/reports/monthly";

    public const string PdfSuffix = ".pdf";
}

/// <summary>Monthly report conditions (SD-BR-811). CurDt is the as-of date, today in the company time zone without it.</summary>
public sealed class MonthlyReportQuery
{
    public DateOnly? CurDt { get; init; }
}

/// <summary>
/// A row of the monthly report (SD-BR-811), amounts in the base currency. Item: Sales, Invoice, CreditMemo, AppliedCredit,
/// GoodsReceipt, ApBalance, Payment, Inventory, ArBalance, Receipt. A flow item sums the period (ThisYear from January 1, ThisMonth
/// up to the as-of date). A balance item (ApBalance, ArBalance, Inventory) is the value at each month end, the as-of date for
/// ThisMonth and ThisYear.
/// </summary>
public sealed record MonthlyReportRowDto(string Item, decimal ThisYear, decimal M2Month, decimal PrevMonth, decimal ThisMonth);

/// <summary>
/// The monthly report of an as-of date (SD-BR-811): the periods it used (the year from YearFrom, the month before last from M2From to
/// M2To, the last month from PrevFrom to PrevTo, this month from ThisFrom to CurDt) and the rows in the base currency.
/// </summary>
public sealed record MonthlyReportDto(
    DateOnly CurDt, string BaseCurrencyCode, DateOnly YearFrom, DateOnly M2From, DateOnly M2To, DateOnly PrevFrom, DateOnly PrevTo,
    DateOnly ThisFrom, IReadOnlyList<MonthlyReportRowDto> Rows);
