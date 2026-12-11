using System.Data;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Mm.Inventory;

/// <summary>
/// The company row a closing reads: close_year_month (the first month not closed yet, YYYYMM, or null), the base currency decimals and
/// the MM unit price decimals of the base currency's country (MM-BR-412).
/// </summary>
public sealed record ClosingCompanyRow(string? CloseYearMonth, int AmountDecimals, int PriceDecimals);

/// <summary>An mm_cost_adjustment row. YearMonth is YYYYMM.</summary>
public sealed record CostAdjustmentRow(
    long Id, string AdjustNo, string YearMonth, string Status, DateTimeOffset CalculatedAt, string CalculatedBy, DateTimeOffset? ConfirmedAt,
    string? ConfirmedBy, DateTimeOffset? CancelledAt, string? CancelledBy);

/// <summary>An mm_cost_adjustment_line row with its item and the warehouse that took the edited difference.</summary>
public sealed record CostAdjustmentLineRow(
    long Id, long ItemId, string ItemCd, string? ItemName, decimal IssueQty, decimal MovingAvgAmt, decimal PeriodAvgPrc, decimal PeriodAvgAmt,
    decimal CalcAdjustAmt, decimal AdjustAmt, string? EditReason, decimal EndingQty, string? DiffWarehouseCode, DateTimeOffset UpdatedAt)
{
    public CostAdjustmentLineValues Values => new(ItemId, IssueQty, MovingAvgAmt, PeriodAvgPrc, PeriodAvgAmt, CalcAdjustAmt, EndingQty);
}

/// <summary>A later movement of an item whose moving average is computed again (MM-BR-413).</summary>
public sealed record ItemReplayMovement(long ItemId, string ItemCd, ReplayMovement Movement);

/// <summary>
/// Reads and writes of the inventory month closing (MM-UC-008, MM-UC-030). Every statement is of one company. The caller runs them in
/// one transaction and locks the company row first (MM-BR-405).
/// </summary>
public interface IInventoryClosingRepository
{
    /// <summary>Locks the company row (FOR UPDATE, MM-BR-405): stock saves read it FOR SHARE and wait (MM-BR-413).</summary>
    /// <returns>null when the company does not exist.</returns>
    Task<ClosingCompanyRow?> LockCompanyAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The company row without a lock.</summary>
    Task<ClosingCompanyRow?> GetCompanyAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The date of the company's earliest stock movement, null when there is none (MM-BR-401).</returns>
    Task<DateOnly?> GetEarliestMovementDateAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// MM-BR-605: every item + warehouse whose mm_onhand sum differs from the ledger balance (the closing qty of the last closed
    /// month plus the movements after it), and every item whose bc_item.onhand_qty differs from its mm_onhand sum (empty warehouse code).
    /// </summary>
    /// <param name="lastClosedYearMonth">The last closed month (YYYYMM), or null when none is closed.</param>
    Task<IReadOnlyList<StockReconciliationDiff>> FindReconciliationDiffsAsync(
        string? lastClosedYearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The closing qty and amount of every item + warehouse row of a closed month (mm_monthly_inventory).</summary>
    Task<IReadOnlyList<ClosingOpening>> GetMonthRowsAsync(
        string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The month average price of each item in its latest closed month before yearMonth (MM-BR-411).</summary>
    Task<IReadOnlyDictionary<long, decimal>> GetPreviousPricesAsync(
        string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The movements dated firstDay..lastDay in date and id order, with the side of their original (MM-BR-410).</summary>
    Task<IReadOnlyList<ClosingMovement>> GetMovementsAsync(
        DateOnly firstDay, DateOnly lastDay, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Whether a month before yearMonth is closed: it has month rows or a CONFIRMED cost adjustment.</summary>
    Task<bool> HasClosedMonthBeforeAsync(string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Fills period_avg_prc and period_avg_amt of the movements (MM-BR-402).</summary>
    Task SetPeriodAveragesAsync(
        IReadOnlyDictionary<long, PeriodAverage> averages, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Clears period_avg_prc and period_avg_amt of the movements dated firstDay..lastDay (MM-BR-403).</summary>
    Task ClearPeriodAveragesAsync(DateOnly firstDay, DateOnly lastDay, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Saves the month rows (MM-BR-402).</summary>
    Task InsertMonthRowsAsync(
        string yearMonth, IReadOnlyList<MonthlyInventoryRow> rows, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the month rows (MM-BR-403).</summary>
    Task DeleteMonthRowsAsync(string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The movements of the items dated on or after from, by item, date and id (MM-BR-413).</summary>
    Task<IReadOnlyList<ItemReplayMovement>> GetReplayMovementsAsync(
        IReadOnlyCollection<long> itemIds, DateOnly from, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Writes the recomputed prc and amount of the movements (MM-BR-413).</summary>
    Task UpdateMovementCostsAsync(
        IReadOnlyList<ReplayedMovement> movements, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Writes bc_item.stk_val and mvg_cost of the items (MM-BR-413).</summary>
    Task UpdateItemCostsAsync(
        IReadOnlyList<(long ItemId, decimal StockValue, decimal MovingAverageCost)> items, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>Sets bc_company.close_year_month (YYYYMM or null).</summary>
    Task SetCloseYearMonthAsync(string? closeYearMonth, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The company's DRAFT cost adjustment, null when there is none (MM-BR-416).</summary>
    Task<CostAdjustmentRow?> FindDraftAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>One cost adjustment; locked FOR UPDATE when asked, so an edit and a confirm of it wait for each other.</summary>
    Task<CostAdjustmentRow?> FindCostAdjustmentAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines in seq order.</summary>
    Task<IReadOnlyList<CostAdjustmentLineRow>> GetLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Cost adjustments, newest first. Both conditions are optional.</summary>
    Task<IReadOnlyList<CostAdjustmentRow>> SearchAsync(
        string? yearMonth, string? status, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the company's DRAFT cost adjustments and their lines (MM-BR-416, MM-BR-403).</summary>
    Task DeleteDraftsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Saves a DRAFT with one line per item in item code order; the adjustment amount starts at the computed one (MM-BR-417).</summary>
    /// <returns>The new id.</returns>
    Task<long> InsertDraftAsync(
        string adjustNo, string yearMonth, IReadOnlyList<CostAdjustmentLineValues> lines, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>Sets the adjustment amount and reason of a line only when its updated_at still equals expectedUpdatedAt.</summary>
    /// <returns>false when the line changed meanwhile or is gone.</returns>
    Task<bool> UpdateLineAsync(
        long id, long lineId, decimal adjustAmt, string? editReason, DateTimeOffset expectedUpdatedAt, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>DRAFT → CONFIRMED with the confirm time and user, and the warehouse of each edited item (MM-BR-418, MM-BR-421).</summary>
    Task ConfirmAsync(
        long id, IReadOnlyDictionary<long, long> diffWarehouses, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The month's CONFIRMED cost adjustment → CANCELLED with the cancel time and user (MM-BR-403, MM-BR-419).</summary>
    Task CancelConfirmedAsync(string yearMonth, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
