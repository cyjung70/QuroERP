namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Customer list report routes (SD-UC-047).</summary>
public static class CustomerListRoutes
{
    public const string Base = "api/sd/reports/customer-list";

    public const string PdfSuffix = ".pdf";

    public const string XlsxSuffix = ".xlsx";
}

/// <summary>
/// Customer list conditions (SD-BR-813). CustomerName matches the start of the customer name, any case. ValidFlag Y or N filters by
/// the customer's use flag (DISPLAY_OPTIONS); anything else gives every customer. Rows is the most customer rows, 200 when not given
/// or not positive.
/// </summary>
public sealed class CustomerListQuery
{
    public string? CustomerName { get; init; }

    public string? ValidFlag { get; init; }

    public int? Rows { get; init; }
}

/// <summary>
/// A customer of the customer list with its contacts, address and current AR balance (AmtDue, SD-BR-308): the sum of the balances of
/// its invoices and Credit Memos, void ones left out. CurrencyCode is the customer's currency (the base currency without one); it sets
/// the amount decimals.
/// </summary>
public sealed record CustomerListRowDto(
    long CustomerId, string CName, string CurrencyCode, decimal AmtDue, string? Contact, string? Phone1, string? Phone2, string? FaxNo,
    string? Addr1, string? Addr2, string? City, string? State, string? ZipCode, string? Rep);
