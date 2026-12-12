namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Customer center report routes (SD-UC-046).</summary>
public static class CustomerCenterRoutes
{
    public const string Base = "api/sd/reports/customer-center";

    public const string PdfSuffix = ".pdf";

    public const string XlsxSuffix = ".xlsx";
}

/// <summary>
/// Customer center conditions (SD-BR-812). CustomerName matches the start of the customer name, any case. Phone matches any part of
/// phone 1, 2 or 3 and Address any part of address 1 or 2, any case. ValidFlag Y or N filters by the customer's use flag
/// (DISPLAY_OPTIONS); anything else gives every customer. Rows is the most customer rows, 200 when not given or not positive.
/// </summary>
public sealed class CustomerCenterQuery
{
    public string? CustomerName { get; init; }

    public string? Phone { get; init; }

    public string? Address { get; init; }

    public string? ValidFlag { get; init; }

    public int? Rows { get; init; }
}

/// <summary>
/// A customer of the customer center with its contacts and its current AR balance (AmtDue, SD-BR-308): the sum of the balances of
/// its invoices and Credit Memos, void ones left out. CurrencyCode is the customer's currency (the base currency without one); it
/// sets the amount decimals. Address is address 1 and address 2 on one line.
/// </summary>
public sealed record CustomerCenterRowDto(
    long CustomerId, string CName, string CurrencyCode, decimal AmtDue, string? Phone1, string? Phone2, string? Rep, string? Address,
    string? City, string? State, string? ZipCode, string? FaxNo, string? Contact);
