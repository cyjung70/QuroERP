using System.Data;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Api.Tests.Mm.Inventory;

/// <summary>
/// A company with no stock movement, and no closed month unless a test sets CloseYearMonth, for the closing API tests: routes, screen
/// policies and error codes. A cancel of the closed month only moves CloseYearMonth back and records the month. The closing itself is
/// covered by InventoryClosingServiceTests and the SQL by InventoryClosingRepositoryTests on real PostgreSQL.
/// </summary>
public sealed class InMemoryInventoryClosingRepository : IInventoryClosingRepository
{
    /// <summary>bc_company.close_year_month (yyyyMM, the month after the last closed one); null when no month is closed.</summary>
    public string? CloseYearMonth { get; set; }

    /// <summary>The months whose CONFIRMED cost adjustment a cancel marked CANCELLED.</summary>
    public List<string> CancelledMonths { get; } = [];

    public Task<ClosingCompanyRow?> LockCompanyAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        GetCompanyAsync(companyId, transaction, cancellationToken);

    public Task<ClosingCompanyRow?> GetCompanyAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<ClosingCompanyRow?>(new ClosingCompanyRow(CloseYearMonth, 2, 4));

    public Task<DateOnly?> GetEarliestMovementDateAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<DateOnly?>(null);

    public Task<CostAdjustmentRow?> FindDraftAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<CostAdjustmentRow?>(null);

    public Task<CostAdjustmentRow?> FindCostAdjustmentAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<CostAdjustmentRow?>(null);

    public Task<IReadOnlyList<CostAdjustmentRow>> SearchAsync(
        string? yearMonth, string? status, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CostAdjustmentRow>>([]);

    public Task<IReadOnlyList<StockReconciliationDiff>> FindReconciliationDiffsAsync(
        string? lastClosedYearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<ClosingOpening>> GetMonthRowsAsync(
        string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ClosingOpening>>([]);

    public Task<IReadOnlyDictionary<long, decimal>> GetPreviousPricesAsync(
        string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<ClosingMovement>> GetMovementsAsync(
        DateOnly firstDay, DateOnly lastDay, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<bool> HasClosedMonthBeforeAsync(string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    public Task SetPeriodAveragesAsync(
        IReadOnlyDictionary<long, PeriodAverage> averages, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task ClearPeriodAveragesAsync(
        DateOnly firstDay, DateOnly lastDay, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task InsertMonthRowsAsync(
        string yearMonth, IReadOnlyList<MonthlyInventoryRow> rows, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task DeleteMonthRowsAsync(string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task<IReadOnlyList<ItemReplayMovement>> GetReplayMovementsAsync(
        IReadOnlyCollection<long> itemIds, DateOnly from, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task UpdateMovementCostsAsync(
        IReadOnlyList<ReplayedMovement> movements, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task UpdateItemCostsAsync(
        IReadOnlyList<(long ItemId, decimal StockValue, decimal MovingAverageCost)> items, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task SetCloseYearMonthAsync(string? closeYearMonth, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        CloseYearMonth = closeYearMonth;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<CostAdjustmentLineRow>> GetLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task DeleteDraftsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task<long> InsertDraftAsync(
        string adjustNo, string yearMonth, IReadOnlyList<CostAdjustmentLineValues> lines, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<bool> UpdateLineAsync(
        long id, long lineId, decimal adjustAmt, string? editReason, DateTimeOffset expectedUpdatedAt, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task ConfirmAsync(
        long id, IReadOnlyDictionary<long, long> diffWarehouses, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task CancelConfirmedAsync(string yearMonth, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        CancelledMonths.Add(yearMonth);
        return Task.CompletedTask;
    }
}
