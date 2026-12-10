namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// A customer of the customer list with its contacts and address (SD-BR-813). CurrencyCode is the customer's currency, null for the
/// base currency (BC-BR-415).
/// </summary>
public sealed record CustomerListCustomer(
    long CustomerId, string CName, string? CurrencyCode, string? Contact, string? Phone1, string? Phone2, string? FaxNo, string? Addr1,
    string? Addr2, string? City, string? State, string? ZipCode, string? Rep);

/// <summary>An invoice or Credit Memo (negative) of a customer with its current balance (SD-BR-308). Status VO is void.</summary>
public sealed record CustomerListInvoice(long CustomerId, string Status, decimal BalAmt)
{
    public const string VoidStatus = "VO";

    public bool IsVoid => Status == VoidStatus;
}

/// <summary>A row of the customer list: the customer, its currency and its current AR balance (SD-BR-813).</summary>
public sealed record CustomerListRow(CustomerListCustomer Customer, string CurrencyCode, decimal AmtDue);

/// <summary>Customer list (SD-UC-047): customers with their contacts, address and current AR balance (SD-BR-813, SD-BR-308).</summary>
public static class CustomerListReport
{
    /// <summary>The most customer rows without a condition (spec field Rows).</summary>
    public const int DefaultRows = 200;

    /// <summary>The most customer rows of the query: 200 when not given or not a positive number.</summary>
    public static int RowsOf(int? rows) => rows is > 0 ? rows.Value : DefaultRows;

    /// <summary>
    /// SD-BR-813: one row per customer by customer name, at most maxRows rows (the row limit is of customers). SD-BR-308: the amount
    /// due is the sum of the current balances (bal_amt) of the customer's invoices and Credit Memos, void ones left out, the same
    /// balance the customer master shows. A customer with nothing due shows with 0.
    /// </summary>
    public static IReadOnlyList<CustomerListRow> Rows(
        IEnumerable<CustomerListCustomer> customers, IEnumerable<CustomerListInvoice> invoices, string baseCurrencyCode, int maxRows)
    {
        var due = invoices.Where(i => !i.IsVoid).GroupBy(i => i.CustomerId).ToDictionary(g => g.Key, g => g.Sum(i => i.BalAmt));
        return
        [
            .. customers
                .OrderBy(c => c.CName, StringComparer.Ordinal)
                .ThenBy(c => c.CustomerId)
                .Take(Math.Max(maxRows, 0))
                .Select(c => new CustomerListRow(
                    c, string.IsNullOrWhiteSpace(c.CurrencyCode) ? baseCurrencyCode : c.CurrencyCode, due.GetValueOrDefault(c.CustomerId))),
        ];
    }
}
