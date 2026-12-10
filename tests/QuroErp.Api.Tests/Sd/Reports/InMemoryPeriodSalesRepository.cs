using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// Documents of 2026 for the period sales API tests (USD at rate 1): an invoice of ALPHA TRADING (US, CA, rep KIM) on 15 January,
/// 300 with BOLT 200 and NUT 100, and a Credit Memo of BETA STORES (KR, no rep) on 3 March, −50 on BOLT. The SQL is covered by
/// PeriodSalesRepositoryTests on real PostgreSQL; this keeps the period of the last read.
/// </summary>
public sealed class InMemoryPeriodSalesRepository : IPeriodSalesRepository
{
    private static readonly PeriodSalesDocument[] Documents =
    [
        new(1, 10, "ALPHA TRADING", "US", "CA", "KIM", "IV", new(2026, 1, 15), 300m, 300m, "USD", 1m),
        new(2, 20, "BETA STORES", "KR", null, null, "CM", new(2026, 3, 3), -50m, -50m, "USD", 1m),
    ];

    private static readonly PeriodSalesLine[] Lines =
        [new(1, 1, "BOLT", 200m, 200m), new(2, 1, "NUT", 100m, 100m), new(3, 2, "BOLT", -50m, -50m)];

    /// <summary>The period of the last read.</summary>
    public (DateOnly From, DateOnly To)? LastPeriod { get; private set; }

    public Task<IReadOnlyList<PeriodSalesDocument>> FindDocumentsAsync(
        DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastPeriod = (fromDt, toDt);
        return Task.FromResult<IReadOnlyList<PeriodSalesDocument>>([.. Documents.Where(d => d.DnDt >= fromDt && d.DnDt <= toDt)]);
    }

    public Task<IReadOnlyList<PeriodSalesLine>> FindLinesAsync(
        DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PeriodSalesLine>>(
            [.. Lines.Where(l => Documents.Any(d => d.Id == l.SalesInvoiceId && d.DnDt >= fromDt && d.DnDt <= toDt))]);
}
