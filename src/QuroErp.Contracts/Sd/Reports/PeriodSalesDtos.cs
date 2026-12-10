namespace QuroErp.Contracts.Sd.Reports;

/// <summary>
/// The row bases of the period sales screen (SD-BR-966). Each has its own route; the screen offers them as the "Rows by" choice.
/// </summary>
public enum PeriodSalesView
{
    /// <summary>Item class.</summary>
    Class,

    /// <summary>Customer, region, item class (SD-UC-019).</summary>
    CustomerRegionClass,

    /// <summary>Region, item class.</summary>
    RegionClass,

    /// <summary>Item class, region.</summary>
    ClassRegion,

    /// <summary>Customer.</summary>
    Customer,

    /// <summary>Region: country and state.</summary>
    Region,

    /// <summary>Sales rep.</summary>
    Rep,
}

/// <summary>Period sales report routes, one per row basis (SD-UC-019 and the reports merged into it).</summary>
public static class PeriodSalesRoutes
{
    public const string Class = "api/sd/reports/period-sales-by-class-only";

    public const string CustomerRegionClass = "api/sd/reports/period-sales-by-class";

    public const string RegionClass = "api/sd/reports/period-sales-by-region-class";

    public const string ClassRegion = "api/sd/reports/period-sales-by-class-region";

    public const string Customer = "api/sd/reports/period-sales-by-customer";

    public const string Region = "api/sd/reports/period-sales-by-region";

    public const string Rep = "api/sd/reports/period-sales-by-rep";

    public const string PdfSuffix = ".pdf";

    /// <summary>The route of a row basis.</summary>
    public static string Of(PeriodSalesView view) => view switch
    {
        PeriodSalesView.Class => Class,
        PeriodSalesView.CustomerRegionClass => CustomerRegionClass,
        PeriodSalesView.RegionClass => RegionClass,
        PeriodSalesView.ClassRegion => ClassRegion,
        PeriodSalesView.Customer => Customer,
        PeriodSalesView.Region => Region,
        PeriodSalesView.Rep => Rep,
        _ => throw new ArgumentOutOfRangeException(nameof(view), view, null),
    };

    /// <summary>The file name of a row basis's PDF: the last part of its route.</summary>
    public static string FileNameOf(PeriodSalesView view) => Of(view)[(Of(view).LastIndexOf('/') + 1)..];
}

/// <summary>Period sales conditions (SD-BR-965): the year, this year in the company time zone when not given.</summary>
public sealed class PeriodSalesQuery
{
    [System.ComponentModel.DataAnnotations.Range(1, 9998)]
    public int? Yyyy { get; init; }
}

/// <summary>
/// A row of the period sales report (SD-BR-965, SD-BR-966, SD-BR-981). Only the parts of the row basis are set: the customer, the
/// customer's country and state, the item class, the sales rep (null on the "no rep" row). Amounts are supply amounts in the base
/// currency: sales of invoices and credit of Credit Memos (positive) for January to December (12 each), the year's sales, credit
/// and net sales (sales − credit).
/// </summary>
public sealed record PeriodSalesRowDto(
    long? CustomerId, string? CName, string? Country, string? State, string? Class, string? Rep, decimal SalesAmt, decimal CreditAmt,
    decimal NetAmt, IReadOnlyList<decimal> MonthSalesAmts, IReadOnlyList<decimal> MonthCreditAmts);

/// <summary>A text column before the amounts of a period sales row.</summary>
public enum PeriodSalesColumn
{
    Customer,
    Country,
    State,
    Class,
    Rep,
}

/// <summary>
/// The text columns of each row basis, in order, shared by the screen and the PDF so both show the same values (SD-BR-966). The
/// region is the customer's state, or the country when the state is empty (SD-BR-951); the region row basis shows both.
/// </summary>
public static class PeriodSalesColumns
{
    public static IReadOnlyList<PeriodSalesColumn> Of(PeriodSalesView view) => view switch
    {
        PeriodSalesView.Class => [PeriodSalesColumn.Class],
        PeriodSalesView.CustomerRegionClass => [PeriodSalesColumn.Customer, PeriodSalesColumn.State, PeriodSalesColumn.Class],
        PeriodSalesView.RegionClass => [PeriodSalesColumn.State, PeriodSalesColumn.Class],
        PeriodSalesView.ClassRegion => [PeriodSalesColumn.Class, PeriodSalesColumn.State],
        PeriodSalesView.Customer => [PeriodSalesColumn.Customer],
        PeriodSalesView.Region => [PeriodSalesColumn.Country, PeriodSalesColumn.State],
        PeriodSalesView.Rep => [PeriodSalesColumn.Rep],
        _ => throw new ArgumentOutOfRangeException(nameof(view), view, null),
    };

    /// <summary>The value of a text column; null for an empty one and for the rep of the "no rep" row.</summary>
    public static string? Text(PeriodSalesRowDto row, PeriodSalesColumn column, PeriodSalesView view) => column switch
    {
        PeriodSalesColumn.Customer => row.CName,
        PeriodSalesColumn.Country => row.Country,
        PeriodSalesColumn.State => view == PeriodSalesView.Region ? row.State : row.State ?? row.Country,
        PeriodSalesColumn.Class => row.Class,
        PeriodSalesColumn.Rep => row.Rep,
        _ => null,
    };
}
