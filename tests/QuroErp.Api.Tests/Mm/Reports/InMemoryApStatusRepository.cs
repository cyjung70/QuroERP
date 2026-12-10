using System.Data;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// Two vendors for the AP status API tests: MAPLE SUPPLY with a USD invoice of 500 due 2026-11-01 that has 160 paid on 2026-11-20
/// and 340 paid on 2026-12-10, and a KRW invoice of 1,350,000 (999.00 USD) due 2026-12-01; OAK PARTS with a USD invoice of 30 due
/// 2026-12-20 and a USD invoice of 70 paid in full on 2026-11-30. The SQL is covered by ApStatusRepositoryTests on real PostgreSQL;
/// this keeps the last as-of date it is given.
/// </summary>
public sealed class InMemoryApStatusRepository : IApStatusRepository
{
    private static readonly ApStatusDocument[] Documents =
    [
        new(1, 10, "MAPLE SUPPLY", "INV", "VI2610000001", "M-881", new(2026, 10, 2), new(2026, 11, 1), 500m, 500m, "USD"),
        new(2, 10, "MAPLE SUPPLY", "INV", "VI2611000001", "M-902", new(2026, 11, 1), new(2026, 12, 1), 1_350_000m, 999m, "KRW"),
        new(3, 20, "OAK PARTS", "INV", "VI2611000002", "OAK-17", new(2026, 11, 20), new(2026, 12, 20), 30m, 30m, "USD"),
        new(4, 20, "OAK PARTS", "INV", "VI2611000003", "OAK-18", new(2026, 11, 2), new(2026, 11, 2), 70m, 70m, "USD"),
    ];

    private static readonly ApStatusClearing[] Clearings = [new(1, new(2026, 11, 20), 160m), new(1, new(2026, 12, 10), 340m), new(4, new(2026, 11, 30), 70m)];

    /// <summary>The as-of date of the last read.</summary>
    public DateOnly? LastAsOf { get; private set; }

    public Task<IReadOnlyList<ApStatusDocument>> FindDocumentsAsync(
        DateOnly asOf, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastAsOf = asOf;
        return Task.FromResult<IReadOnlyList<ApStatusDocument>>([.. Documents.Where(d => d.InvoiceDt <= asOf)]);
    }

    public Task<IReadOnlyList<ApStatusClearing>> FindClearingsAsync(
        DateOnly asOf, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ApStatusClearing>>([.. Clearings.Where(c => c.ClsDt <= asOf)]);
}
