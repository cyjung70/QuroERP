using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// Two customers for the AR aging API tests: ALPHA TRADING with a USD invoice of 500 due 2026-11-01 that has 160 cleared on
/// 2026-11-20, and a KRW invoice of 1,350,000 (999.00 USD); BETA STORES with a USD invoice of 30 due 2026-12-20. The SQL is covered
/// by ArAgingRepositoryTests on real PostgreSQL; this checks the filter it is given and keeps the last one.
/// </summary>
public sealed class InMemoryArAgingRepository : IArAgingRepository
{
    private static readonly ArAgingDocument[] Documents =
    [
        new(1, 10, "ALPHA TRADING", "IV", "DN0000001", new(2026, 10, 2), new(2026, 11, 1), 500m, 500m, "USD"),
        new(2, 10, "ALPHA TRADING", "IV", "DN0000002", new(2026, 11, 1), new(2026, 12, 1), 1_350_000m, 999m, "KRW"),
        new(3, 20, "BETA STORES", "IV", "DN0000003", new(2026, 11, 20), new(2026, 12, 20), 30m, 30m, "USD"),
    ];

    private static readonly ArClearing[] Clearings = [new(1, ArClearingKind.Receipt, new(2026, 11, 20), 160m)];

    /// <summary>The filter of the last read.</summary>
    public ArAgingFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<ArAgingDocument>> FindDocumentsAsync(
        ArAgingFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<ArAgingDocument>>([.. Documents.Where(d => Matches(d, filter))]);
    }

    public Task<IReadOnlyList<ArClearing>> FindClearingsAsync(
        ArAgingFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ArClearing>>(
            [.. Clearings.Where(c => c.ClsDt <= filter.AsOf && Documents.Any(d => d.Id == c.DocumentId && Matches(d, filter)))]);

    public Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Documents.FirstOrDefault(d => d.CustomerId == customerId)?.CustomerName);

    private static bool Matches(ArAgingDocument document, ArAgingFilter filter) =>
        document.DnDt <= filter.AsOf
        && (filter.CurrencyCode is null || document.CurrencyCode == filter.CurrencyCode)
        && (filter.CustomerId is null || document.CustomerId == filter.CustomerId);
}
