using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// The flows and inventory of 2026 for the monthly report API tests: a USD invoice of 500 on 2026-10-05, a KRW invoice of 1,350,000
/// (999 in the base currency) on 2026-12-03, a USD Credit Memo of −20 on 2026-11-10 applied in full on 2026-11-12, a goods receipt of 300 on
/// 2026-12-01, a payment of 160 on 2026-11-20 and receipts of 40 on 2026-02-01 and 150 on 2026-12-05; inventory of 1,000 in October
/// and 700 + 500 in November. The AR and AP balances come from InMemoryArAgingRepository and InMemoryApStatusRepository. The SQL is
/// covered by MonthlyReportRepositoryTests on real PostgreSQL; this keeps the last period it is asked for.
/// </summary>
public sealed class InMemoryMonthlyReportRepository : IMonthlyReportRepository
{
    private static readonly MonthlyFlow[] Flows =
    [
        new(MonthlyItem.Invoice, new(2026, 10, 5), 500m, 500m, 500m, 1m),
        new(MonthlyItem.Invoice, new(2026, 12, 3), 1_350_000m, 1_350_000m, 999m, 0.00074m),
        new(MonthlyItem.CreditMemo, new(2026, 11, 10), -20m, -20m, -20m, 1m),
        new(MonthlyItem.AppliedCredit, new(2026, 11, 12), 20m, -20m, -20m, 1m),
        new(MonthlyItem.GoodsReceipt, new(2026, 12, 1), 300m, 300m, 300m, 1m),
        new(MonthlyItem.Payment, new(2026, 11, 20), 160m, 0m, 0m, 1m),
        new(MonthlyItem.Receipt, new(2026, 2, 1), 40m, 0m, 0m, 1m),
        new(MonthlyItem.Receipt, new(2026, 12, 5), 150m, 0m, 0m, 1m),
    ];

    private static readonly MonthlyInventory[] Inventory = [new("202610", 1000m), new("202611", 700m), new("202611", 500m)];

    /// <summary>The period of the last flow read.</summary>
    public (DateOnly From, DateOnly To)? LastPeriod { get; private set; }

    public Task<IReadOnlyList<MonthlyFlow>> FindFlowsAsync(
        DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastPeriod = (fromDt, toDt);
        return Task.FromResult<IReadOnlyList<MonthlyFlow>>([.. Flows.Where(f => f.Dt >= fromDt && f.Dt <= toDt)]);
    }

    public Task<IReadOnlyList<MonthlyInventory>> FindInventoryAsync(
        string fromYearMonth, string toYearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<MonthlyInventory>>(
            [.. Inventory.Where(i => string.CompareOrdinal(i.YearMonth, fromYearMonth) >= 0 && string.CompareOrdinal(i.YearMonth, toYearMonth) <= 0)]);
}
