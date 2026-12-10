using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// Three customers for the customer balance API tests: ALPHA TRADING with a USD invoice of 500 that has 150 + 10 discount received on
/// 2026-11-20, and a KRW invoice of 1,350,000 (999.00 USD); BETA STORES with a USD invoice of 30; GAMMA FOODS with an invoice of 20
/// and a Credit Memo of −20, a 0 balance. The SQL is covered by CustomerBalanceRepositoryTests on real PostgreSQL; this checks the
/// filter it is given and keeps the last one.
/// </summary>
public sealed class InMemoryCustomerBalanceRepository : ICustomerBalanceRepository
{
    private static readonly ArAgingDocument[] Documents =
    [
        new(1, 10, "ALPHA TRADING", "IV", "DN0000001", new(2026, 10, 2), new(2026, 11, 1), 500m, 500m, "USD"),
        new(2, 10, "ALPHA TRADING", "IV", "DN0000002", new(2026, 11, 1), new(2026, 12, 1), 1_350_000m, 999m, "KRW"),
        new(3, 20, "BETA STORES", "IV", "DN0000003", new(2026, 11, 20), new(2026, 12, 20), 30m, 30m, "USD"),
        new(4, 30, "GAMMA FOODS", "IV", "DN0000004", new(2026, 11, 3), new(2026, 12, 3), 20m, 20m, "USD"),
        new(5, 30, "GAMMA FOODS", "CM", "CM0000001", new(2026, 11, 4), new(2026, 11, 4), -20m, -20m, "USD"),
    ];

    private static readonly CustomerBalanceClearing[] Clearings = [new(1, ArClearingKind.Receipt, new(2026, 11, 20), 150m, 10m)];

    /// <summary>The filter of the last read.</summary>
    public CustomerBalanceFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<ArAgingDocument>> FindDocumentsAsync(
        CustomerBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<ArAgingDocument>>([.. Documents.Where(d => Matches(d, filter))]);
    }

    public Task<IReadOnlyList<CustomerBalanceClearing>> FindClearingsAsync(
        CustomerBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CustomerBalanceClearing>>(
            [.. Clearings.Where(c => c.ClsDt <= filter.AsOf && Documents.Any(d => d.Id == c.DocumentId && Matches(d, filter)))]);

    public Task<IReadOnlyList<string>> FindCustomerNamesAsync(
        IReadOnlyList<long> customerIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(
            [.. Documents.Where(d => customerIds.Contains(d.CustomerId)).Select(d => d.CustomerName).Distinct().Order(StringComparer.Ordinal)]);

    private static bool Matches(ArAgingDocument document, CustomerBalanceFilter filter) =>
        document.DnDt <= filter.AsOf
        && (filter.CName is null || document.CustomerName.StartsWith(filter.CName, StringComparison.Ordinal))
        && (filter.CurrencyCode is null || document.CurrencyCode == filter.CurrencyCode)
        && (filter.CustomerIds is null || filter.CustomerIds.Contains(document.CustomerId));
}
