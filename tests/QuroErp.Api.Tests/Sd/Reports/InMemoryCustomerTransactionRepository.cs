using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// Customer 10 (ACME) with one document of each type in November 2026, a void invoice and a Credit Memo stored positive; customer
/// 20 (BETA) with one sales order. The SQL is covered by CustomerTransactionRepositoryTests on real PostgreSQL; this checks the
/// filter it is given and keeps the last one.
/// </summary>
public sealed class InMemoryCustomerTransactionRepository : ICustomerTransactionRepository
{
    private static readonly (long CustomerId, CustomerTransaction Document)[] Documents =
    [
        (10, new("SO", 1, "SO2611000001", new(2026, 11, 2), "USD", 1000m, null, null, null, null, null, false)),
        (10, new("IV", 2, "DN000001", new(2026, 11, 5), "USD", null, 1000m, null, 640m, null, null, false)),
        (10, new("IV", 3, "DN000002", new(2026, 11, 6), "USD", null, 500m, null, 500m, null, null, true)),
        (10, new("CM", 4, "DN000003", new(2026, 11, 20), "USD", null, 100m, null, 40m, null, null, false)),
        (10, new("CR", 5, "CR2611000001", new(2026, 11, 30), "USD", null, null, 300m, null, 60m, 20m, false)),
        (20, new("SO", 6, "SO2611000002", new(2026, 11, 3), "USD", 50m, null, null, null, null, null, false)),
    ];

    /// <summary>The filter of the last read.</summary>
    public CustomerTransactionFilter? LastFilter { get; private set; }

    public Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(customerId switch { 10 => "ACME", 20 => "BETA", _ => (string?)null });

    public Task<IReadOnlyList<CustomerTransaction>> FindAsync(
        CustomerTransactionFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<CustomerTransaction>>(
        [
            .. Documents.Where(d => d.CustomerId == filter.CustomerId && d.Document.TransDt >= filter.From && d.Document.TransDt <= filter.To)
                .Select(d => d.Document),
        ]);
    }
}
