using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// Item lines for the monthly average sales API tests, dated 2026-12-01 (USD at rate 1): HW BOLT 10 × 10, HW NUT 2 × 3 and FR APPLE
/// 1 × 5; the first invoice is on 2026-11-02, 30 days before 2026-12-01. The SQL is covered by MonthlyAverageSalesRepositoryTests on
/// real PostgreSQL; this checks the period and class it is given and keeps the last ones.
/// </summary>
public sealed class InMemoryMonthlyAverageSalesRepository : IMonthlyAverageSalesRepository
{
    private static readonly DateOnly DnDt = new(2026, 12, 1);

    private static readonly MonthlyAverageSalesLine[] Lines =
    [
        new(DnDt, 1, "BOLT", "Hex Bolt", "HW", 10m, 100m, 100m, "USD", 1m),
        new(DnDt, 2, "NUT", "Nut", "HW", 2m, 6m, 6m, "USD", 1m),
        new(DnDt, 3, "APPLE", "Apple", "FR", 1m, 5m, 5m, "USD", 1m),
    ];

    /// <summary>The period and item class of the last read.</summary>
    public (DateOnly From, DateOnly To, string? ItemClass)? Last { get; private set; }

    public Task<IReadOnlyList<MonthlyAverageSalesLine>> FindLinesAsync(
        DateOnly fromDt, DateOnly toDt, string? itemClass, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        Last = (fromDt, toDt, itemClass);
        return Task.FromResult<IReadOnlyList<MonthlyAverageSalesLine>>(
            [.. Lines.Where(l => l.DnDt >= fromDt && l.DnDt <= toDt && (itemClass is null || l.Class == itemClass))]);
    }

    public Task<DateOnly?> FindFirstInvoiceDateAsync(DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<DateOnly?>(new DateOnly(2026, 11, 2) <= toDt ? new DateOnly(2026, 11, 2) : null);
}
