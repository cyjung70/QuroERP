using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// Receipts for the customer payment API tests: ACME with a USD check on 2026-11-01 and USD cash on 2026-11-30, BLUE MART with a
/// KRW wire on 2026-11-15 and a USD check on 2026-12-01. The SQL is covered by CustomerPaymentRepositoryTests on real PostgreSQL;
/// this applies the filter as the SQL does and keeps the last filter it is given.
/// </summary>
public sealed class InMemoryCustomerPaymentRepository : ICustomerPaymentRepository
{
    private static readonly CustomerPayment[] Payments =
    [
        new(1, 10, "ACME", "CR2611000002", new(2026, 11, 30), "CASH", null, "counter", "USD", 40m),
        new(2, 20, "BLUE MART", "CR2611000001", new(2026, 11, 15), "WIRE", "W-77", null, "KRW", 500_000m),
        new(3, 10, "ACME", "CR2611000003", new(2026, 11, 1), "CHECK", "1001", null, "USD", 125.5m),
        new(4, 20, "BLUE MART", "CR2612000001", new(2026, 12, 1), "CHECK", "3003", null, "USD", 70m),
    ];

    /// <summary>The filter of the last read.</summary>
    public CustomerPaymentFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<CustomerPayment>> FindPaymentsAsync(
        CustomerPaymentFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<CustomerPayment>>(
        [
            .. Payments.Where(p => p.ClsDt >= filter.From && p.ClsDt <= filter.To
                && (filter.CNamePrefix is null || p.CustomerName.StartsWith(filter.CNamePrefix, StringComparison.Ordinal))),
        ]);
    }
}
