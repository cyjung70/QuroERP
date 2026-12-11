using System.Data;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// Two vendors for the AP aging API tests: MAPLE SUPPLY with a USD invoice of 500 due 2026-11-01 that has 160 paid on 2026-11-20,
/// and a KRW invoice of 1,350,000 (999.00 USD) due 2026-12-01; OAK PARTS with a USD invoice of 30 due 2026-12-20. The SQL is
/// covered by ApAgingRepositoryTests on real PostgreSQL; this keeps the last as-of date it is given.
/// </summary>
public sealed class InMemoryApAgingRepository : IApAgingRepository
{
    private static readonly ApAgingDocument[] Documents =
    [
        new(1, 10, "MAPLE SUPPLY", "INV", "VI2610000001", new(2026, 10, 2), new(2026, 11, 1), 500m, 500m, "USD"),
        new(2, 10, "MAPLE SUPPLY", "INV", "VI2611000001", new(2026, 11, 1), new(2026, 12, 1), 1_350_000m, 999m, "KRW"),
        new(3, 20, "OAK PARTS", "INV", "VI2611000002", new(2026, 11, 20), new(2026, 12, 20), 30m, 30m, "USD"),
    ];

    private static readonly ApClearing[] Clearings = [new(1, new(2026, 11, 20), 160m)];

    /// <summary>The as-of date of the last read.</summary>
    public DateOnly? LastAsOf { get; private set; }

    public Task<IReadOnlyList<ApAgingDocument>> FindDocumentsAsync(
        DateOnly asOf, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastAsOf = asOf;
        return Task.FromResult<IReadOnlyList<ApAgingDocument>>([.. Documents.Where(d => d.InvoiceDt <= asOf)]);
    }

    public Task<IReadOnlyList<ApClearing>> FindClearingsAsync(
        DateOnly asOf, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ApClearing>>([.. Clearings.Where(c => c.ClsDt <= asOf)]);
}
