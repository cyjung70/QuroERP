namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// A customer of the customer center with its contacts (SD-BR-812). CurrencyCode is the customer's currency, null for the base
/// currency (BC-BR-415).
/// </summary>
public sealed record CustomerCenterCustomer(
    long CustomerId, string CName, string? CurrencyCode, string? Phone1, string? Phone2, string? Rep, string? Addr1, string? Addr2,
    string? City, string? State, string? ZipCode, string? FaxNo, string? Contact);

/// <summary>An invoice or Credit Memo (negative) of a customer with its current balance (SD-BR-308). Status VO is void.</summary>
public sealed record CustomerCenterInvoice(long CustomerId, string Status, decimal BalAmt)
{
    public const string VoidStatus = "VO";

    public bool IsVoid => Status == VoidStatus;
}

/// <summary>A row of the customer center: the customer, its currency, address on one line and current AR balance (SD-BR-812).</summary>
public sealed record CustomerCenterRow(CustomerCenterCustomer Customer, string CurrencyCode, string? Address, decimal AmtDue);

/// <summary>Customer center (SD-UC-046): customers with their contacts and current AR balance (SD-BR-812, SD-BR-308).</summary>
public static class CustomerCenterReport
{
    /// <summary>The most customer rows without a condition (spec field Rows).</summary>
    public const int DefaultRows = 200;

    /// <summary>The most customer rows of the query: 200 when not given or not a positive number.</summary>
    public static int RowsOf(int? rows) => rows is > 0 ? rows.Value : DefaultRows;

    /// <summary>
    /// SD-BR-812: one row per customer by customer name, at most maxRows rows (the row limit is of customers). SD-BR-308: the amount
    /// due is the sum of the current balances (bal_amt) of the customer's invoices and Credit Memos, void ones left out, the same
    /// balance the customer master shows. A customer with nothing due shows with 0.
    /// </summary>
    public static IReadOnlyList<CustomerCenterRow> Rows(
        IEnumerable<CustomerCenterCustomer> customers, IEnumerable<CustomerCenterInvoice> invoices, string baseCurrencyCode, int maxRows)
    {
        var due = invoices.Where(i => !i.IsVoid).GroupBy(i => i.CustomerId).ToDictionary(g => g.Key, g => g.Sum(i => i.BalAmt));
        return
        [
            .. customers
                .OrderBy(c => c.CName, StringComparer.Ordinal)
                .ThenBy(c => c.CustomerId)
                .Take(Math.Max(maxRows, 0))
                .Select(c => new CustomerCenterRow(
                    c, string.IsNullOrWhiteSpace(c.CurrencyCode) ? baseCurrencyCode : c.CurrencyCode, AddressOf(c),
                    due.GetValueOrDefault(c.CustomerId))),
        ];
    }

    /// <summary>Address 1 and address 2 on one line, null when both are empty.</summary>
    public static string? AddressOf(CustomerCenterCustomer customer)
    {
        var parts = new[] { customer.Addr1, customer.Addr2 }.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a!.Trim()).ToList();
        return parts.Count == 0 ? null : string.Join(' ', parts);
    }
}
