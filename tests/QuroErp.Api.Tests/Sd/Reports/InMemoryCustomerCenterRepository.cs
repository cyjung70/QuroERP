using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// Three customers for the customer center API tests (the test company's base currency is KRW): ALPHA TRADING (in use) with an
/// invoice of 500 and a Credit Memo of −40, BETA STORES (in use, USD) with nothing due, and OLD MART (not used) with an invoice of
/// 75. The SQL is covered by CustomerCenterRepositoryTests on real PostgreSQL; this checks the filter it is given and keeps the last
/// one.
/// </summary>
public sealed class InMemoryCustomerCenterRepository : ICustomerCenterRepository
{
    private static readonly (CustomerCenterCustomer Customer, string Valid)[] Customers =
    [
        (new(1, "ALPHA TRADING", null, "214-555-0100", null, "KIM", "10 ELM ST", "SUITE 5", "DALLAS", "TX", "75001", null, "LEE"), "Y"),
        (new(2, "BETA STORES", "USD", "02-555-0100", null, null, "1 JONG-RO", null, "SEOUL", null, "03154", null, null), "Y"),
        (new(3, "OLD MART", null, null, null, null, null, null, null, null, null, null, null), "N"),
    ];

    private static readonly CustomerCenterInvoice[] Invoices =
    [
        new(1, "OP", 500m),
        new(1, "PA", -40m),
        new(3, "PA", 75m),
    ];

    /// <summary>The filter of the last read.</summary>
    public CustomerCenterFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<CustomerCenterCustomer>> FindCustomersAsync(
        CustomerCenterFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<CustomerCenterCustomer>>(
            [.. Customers.Where(c => Matches(c, filter)).Select(c => c.Customer).Take(filter.Rows)]);
    }

    public Task<IReadOnlyList<CustomerCenterInvoice>> FindInvoicesAsync(
        IReadOnlyCollection<long> customerIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CustomerCenterInvoice>>([.. Invoices.Where(i => customerIds.Contains(i.CustomerId))]);

    private static bool Matches((CustomerCenterCustomer Customer, string Valid) customer, CustomerCenterFilter filter) =>
        (filter.NamePrefix is null || customer.Customer.CName.StartsWith(filter.NamePrefix, StringComparison.OrdinalIgnoreCase))
        && (filter.Valid is null || customer.Valid == filter.Valid);
}
