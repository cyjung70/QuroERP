using System.Data;
using Dapper;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.Inventory;

/// <summary>Inventory month closing (MM-UC-008, MM-UC-030). Every statement reads and writes the rows of one company.</summary>
internal sealed class InventoryClosingRepository : IInventoryClosingRepository
{
    // MM-BR-412: the base currency decimals and the MM unit price decimals of its country
    private const string SelectCompany = """
        SELECT c.close_year_month, coalesce(cur.decimals, 2) AS amount_decimals, coalesce(d.unit_price_decimals, 4) AS price_decimals
        FROM bc_company c
        LEFT JOIN bc_currency cur ON cur.currency_code = c.base_currency_code
        LEFT JOIN bc_country_decimal d ON d.country_code = cur.country_code AND d.module = 'MM'
        WHERE c.id = @CompanyId
        """;

    // MM-BR-405: closings and cancels of the company wait for each other, and stock saves (FOR SHARE) wait for them
    private const string LockCompany = SelectCompany + "\nFOR UPDATE OF c";

    private const string SelectEarliestMovement = """
        SELECT min(document_dt) AS value FROM mm_goods_movement WHERE company_id = @CompanyId
        """;

    // MM-BR-605: the ledger balance of an item + warehouse is the last closed month's closing qty plus the movements after it
    // (MM-BR-604); the item's bc_item.onhand_qty is the sum of its mm_onhand rows
    private const string SelectReconciliationDiffs = """
        WITH base AS (
          SELECT item_id, warehouse_id, sum(bal_qty) AS qty FROM mm_monthly_inventory
          WHERE company_id = @CompanyId AND year_month = @LastClosedYearMonth
          GROUP BY item_id, warehouse_id
        ), moved AS (
          SELECT item_id, warehouse_id, sum(qty) AS qty FROM mm_goods_movement
          WHERE company_id = @CompanyId AND document_dt > @LastClosedMonthEnd
          GROUP BY item_id, warehouse_id
        ), ledger AS (
          SELECT coalesce(b.item_id, m.item_id) AS item_id, coalesce(b.warehouse_id, m.warehouse_id) AS warehouse_id,
                 coalesce(b.qty, 0) + coalesce(m.qty, 0) AS qty
          FROM base b
          FULL JOIN moved m ON m.item_id = b.item_id AND m.warehouse_id = b.warehouse_id
        ), onhand AS (
          SELECT item_id, warehouse_id, sum(onhand_qty) AS qty FROM mm_onhand
          WHERE company_id = @CompanyId
          GROUP BY item_id, warehouse_id
        ), diff AS (
          SELECT coalesce(o.item_id, l.item_id) AS item_id, coalesce(o.warehouse_id, l.warehouse_id) AS warehouse_id,
                 coalesce(o.qty, 0) AS onhand_qty, coalesce(l.qty, 0) AS ledger_qty
          FROM onhand o
          FULL JOIN ledger l ON l.item_id = o.item_id AND l.warehouse_id = o.warehouse_id
        )
        SELECT i.item_cd, w.warehouse_code, d.onhand_qty, d.ledger_qty
        FROM diff d
        JOIN bc_item i ON i.id = d.item_id
        JOIN bc_warehouse w ON w.id = d.warehouse_id
        WHERE d.onhand_qty <> d.ledger_qty
        UNION ALL
        SELECT i.item_cd, '' AS warehouse_code, coalesce(i.onhand_qty, 0) AS onhand_qty, coalesce(o.qty, 0) AS ledger_qty
        FROM bc_item i
        LEFT JOIN (SELECT item_id, sum(qty) AS qty FROM onhand GROUP BY item_id) o ON o.item_id = i.id
        WHERE i.company_id = @CompanyId AND coalesce(i.onhand_qty, 0) <> coalesce(o.qty, 0)
        ORDER BY 1, 2
        """;

    private const string SelectMonthRows = """
        SELECT r.item_id, i.item_cd, r.warehouse_id, w.warehouse_code, r.bal_qty AS qty, r.bal_amt AS amt
        FROM mm_monthly_inventory r
        JOIN bc_item i ON i.id = r.item_id
        JOIN bc_warehouse w ON w.id = r.warehouse_id
        WHERE r.company_id = @CompanyId AND r.year_month = @YearMonth
        ORDER BY r.item_id, w.warehouse_code
        """;

    private const string SelectPreviousPrices = """
        SELECT DISTINCT ON (item_id) item_id, period_avg_prc
        FROM mm_monthly_inventory
        WHERE company_id = @CompanyId AND year_month < @YearMonth
        ORDER BY item_id, year_month DESC
        """;

    // MM-BR-410: a reversal is on its original's side (p is the original of a reversal, else no row). The issue a sales return gives
    // back is not linked to it yet, so the return takes this month's price (OriginalPeriodAvgPrc null)
    private const string SelectMovements = """
        SELECT m.id, m.item_id, i.item_cd, m.warehouse_id, w.warehouse_code, m.mov_type, m.qty, m.prc, m.amount,
               coalesce(p.qty, m.qty) > 0 AS original_increase, NULL::numeric AS original_period_avg_prc
        FROM mm_goods_movement m
        JOIN bc_item i ON i.id = m.item_id
        JOIN bc_warehouse w ON w.id = m.warehouse_id
        LEFT JOIN mm_goods_movement p ON p.id = m.parent_movement_id
        WHERE m.company_id = @CompanyId AND m.document_dt BETWEEN @From AND @To
        ORDER BY m.document_dt, m.id
        """;

    private const string SelectHasClosedMonthBefore = """
        SELECT EXISTS (SELECT 1 FROM mm_monthly_inventory WHERE company_id = @CompanyId AND year_month < @YearMonth)
            OR EXISTS (SELECT 1 FROM mm_cost_adjustment
                       WHERE company_id = @CompanyId AND year_month < @YearMonth AND status = 'CONFIRMED')
        """;

    private const string UpdatePeriodAverages = """
        UPDATE mm_goods_movement g
        SET period_avg_prc = u.prc, period_avg_amt = u.amt, updated_at = now(), updated_by = @User
        FROM unnest(@Ids::bigint[], @Prcs::numeric[], @Amts::numeric[]) AS u (id, prc, amt)
        WHERE g.id = u.id AND g.company_id = @CompanyId
        """;

    private const string ClearPeriodAverages = """
        UPDATE mm_goods_movement
        SET period_avg_prc = NULL, period_avg_amt = NULL, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND document_dt BETWEEN @From AND @To
          AND (period_avg_prc IS NOT NULL OR period_avg_amt IS NOT NULL)
        """;

    private const string InsertMonthRow = """
        INSERT INTO mm_monthly_inventory (company_id, year_month, item_id, warehouse_id, bas_qty, bas_amt, period_avg_prc, rcpt_qty, rcpt_amt,
                                          issue_qty, issue_amt, bal_qty, bal_amt, created_by, updated_by)
        VALUES (@CompanyId, @YearMonth, @ItemId, @WarehouseId, @BasQty, @BasAmt, @PeriodAvgPrc, @RcptQty, @RcptAmt,
                @IssueQty, @IssueAmt, @BalQty, @BalAmt, @User, @User)
        """;

    private const string DeleteMonthRows = """
        DELETE FROM mm_monthly_inventory WHERE company_id = @CompanyId AND year_month = @YearMonth
        """;

    private const string SelectReplayMovements = """
        SELECT m.item_id, i.item_cd, m.id, m.mov_type, m.qty, m.prc, m.amount, m.parent_movement_id
        FROM mm_goods_movement m
        JOIN bc_item i ON i.id = m.item_id
        WHERE m.company_id = @CompanyId AND m.item_id = ANY(@ItemIds) AND m.document_dt >= @From
        ORDER BY m.item_id, m.document_dt, m.id
        """;

    private const string UpdateMovementCosts = """
        UPDATE mm_goods_movement g
        SET prc = u.prc, amount = u.amt, updated_at = now(), updated_by = @User
        FROM unnest(@Ids::bigint[], @Prcs::numeric[], @Amts::numeric[]) AS u (id, prc, amt)
        WHERE g.id = u.id AND g.company_id = @CompanyId
        """;

    private const string UpdateItemCosts = """
        UPDATE bc_item i
        SET stk_val = u.stk_val, mvg_cost = u.mvg_cost, updated_at = now(), updated_by = @User
        FROM unnest(@Ids::bigint[], @Values::numeric[], @Costs::numeric[]) AS u (id, stk_val, mvg_cost)
        WHERE i.id = u.id AND i.company_id = @CompanyId
        """;

    private const string UpdateCloseYearMonth = """
        UPDATE bc_company SET close_year_month = @CloseYearMonth, updated_at = now(), updated_by = @User WHERE id = @CompanyId
        """;

    private const string HeaderColumns = """
        id, adjust_no, year_month, status, calculated_at, calculated_by, confirmed_at, confirmed_by, cancelled_at, cancelled_by
        """;

    private const string SelectDraft = $"""
        SELECT {HeaderColumns}
        FROM mm_cost_adjustment
        WHERE company_id = @CompanyId AND status = 'DRAFT'
        ORDER BY id DESC
        LIMIT 1
        """;

    private const string SelectById = $"""
        SELECT {HeaderColumns}
        FROM mm_cost_adjustment
        WHERE id = @Id AND company_id = @CompanyId
        """;

    private const string SelectLines = """
        SELECT l.id, l.item_id, i.item_cd, i.item_name, l.issue_qty, l.moving_avg_amt, l.period_avg_prc, l.period_avg_amt, l.calc_adjust_amt,
               l.adjust_amt, l.edit_reason, l.ending_qty, w.warehouse_code AS diff_warehouse_code, l.updated_at
        FROM mm_cost_adjustment_line l
        JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN bc_warehouse w ON w.id = l.diff_warehouse_id
        WHERE l.cost_adjustment_id = @Id AND l.company_id = @CompanyId
        ORDER BY l.seq
        """;

    private const string Search = $"""
        SELECT {HeaderColumns}
        FROM mm_cost_adjustment
        WHERE company_id = @CompanyId
          AND (@YearMonth::varchar IS NULL OR year_month = @YearMonth)
          AND (@Status::varchar IS NULL OR status = @Status)
        ORDER BY calculated_at DESC, id DESC
        LIMIT 1000
        """;

    private const string DeleteDrafts = """
        DELETE FROM mm_cost_adjustment_line
        WHERE company_id = @CompanyId
          AND cost_adjustment_id IN (SELECT id FROM mm_cost_adjustment WHERE company_id = @CompanyId AND status = 'DRAFT');
        DELETE FROM mm_cost_adjustment WHERE company_id = @CompanyId AND status = 'DRAFT';
        """;

    private const string InsertDraft = """
        INSERT INTO mm_cost_adjustment (company_id, adjust_no, year_month, status, calculated_by, created_by, updated_by)
        VALUES (@CompanyId, @AdjustNo, @YearMonth, 'DRAFT', @User, @User, @User)
        RETURNING id
        """;

    // MM-BR-417: lines in item code order, the adjustment amount starting at the computed one
    private const string InsertLines = """
        INSERT INTO mm_cost_adjustment_line (company_id, cost_adjustment_id, seq, item_id, issue_qty, moving_avg_amt, period_avg_prc,
                                             period_avg_amt, calc_adjust_amt, adjust_amt, ending_qty, created_by, updated_by)
        SELECT @CompanyId, @Id, row_number() OVER (ORDER BY i.item_cd, u.item_id), u.item_id, u.issue_qty, u.moving_avg_amt,
               u.period_avg_prc, u.period_avg_amt, u.calc_adjust_amt, u.calc_adjust_amt, u.ending_qty, @User, @User
        FROM unnest(@ItemIds::bigint[], @IssueQtys::numeric[], @MovingAvgAmts::numeric[], @PeriodAvgPrcs::numeric[],
                    @PeriodAvgAmts::numeric[], @CalcAdjustAmts::numeric[], @EndingQtys::numeric[])
             AS u (item_id, issue_qty, moving_avg_amt, period_avg_prc, period_avg_amt, calc_adjust_amt, ending_qty)
        JOIN bc_item i ON i.id = u.item_id AND i.company_id = @CompanyId
        """;

    private const string UpdateLine = """
        UPDATE mm_cost_adjustment_line
        SET adjust_amt = @AdjustAmt, edit_reason = @EditReason, updated_at = now(), updated_by = @User
        WHERE id = @LineId AND cost_adjustment_id = @Id AND company_id = @CompanyId AND updated_at = @ExpectedUpdatedAt
        """;

    private const string Confirm = """
        UPDATE mm_cost_adjustment
        SET status = 'CONFIRMED', confirmed_at = now(), confirmed_by = @User, updated_at = now(), updated_by = @User
        WHERE id = @Id AND company_id = @CompanyId AND status = 'DRAFT';
        UPDATE mm_cost_adjustment_line l
        SET diff_warehouse_id = u.warehouse_id, updated_at = now(), updated_by = @User
        FROM unnest(@ItemIds::bigint[], @WarehouseIds::bigint[]) AS u (item_id, warehouse_id)
        WHERE l.cost_adjustment_id = @Id AND l.company_id = @CompanyId AND l.item_id = u.item_id;
        """;

    private const string CancelConfirmed = """
        UPDATE mm_cost_adjustment
        SET status = 'CANCELLED', cancelled_at = now(), cancelled_by = @User, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND year_month = @YearMonth AND status = 'CONFIRMED'
        """;

    public Task<ClosingCompanyRow?> LockCompanyAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<ClosingCompanyRow?>(
            CompanySql.Command(LockCompany, companyId, null, transaction, cancellationToken));

    public Task<ClosingCompanyRow?> GetCompanyAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<ClosingCompanyRow?>(
            CompanySql.Command(SelectCompany, companyId, null, transaction, cancellationToken));

    public async Task<DateOnly?> GetEarliestMovementDateAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QuerySingleAsync<DateRow>(
            CompanySql.Command(SelectEarliestMovement, companyId, null, transaction, cancellationToken))).Value;

    public async Task<IReadOnlyList<StockReconciliationDiff>> FindReconciliationDiffsAsync(
        string? lastClosedYearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<StockReconciliationDiff>(CompanySql.Command(
            SelectReconciliationDiffs,
            companyId,
            new
            {
                LastClosedYearMonth = lastClosedYearMonth,
                // No closed month: every movement counts
                LastClosedMonthEnd = lastClosedYearMonth is null ? DateOnly.MinValue : MonthlyClosing.LastDay(lastClosedYearMonth),
            },
            transaction,
            cancellationToken))).ToList();

    public async Task<IReadOnlyList<ClosingOpening>> GetMonthRowsAsync(
        string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ClosingOpening>(
            CompanySql.Command(SelectMonthRows, companyId, new { YearMonth = yearMonth }, transaction, cancellationToken))).ToList();

    public async Task<IReadOnlyDictionary<long, decimal>> GetPreviousPricesAsync(
        string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long ItemId, decimal Price)>(
            CompanySql.Command(SelectPreviousPrices, companyId, new { YearMonth = yearMonth }, transaction, cancellationToken)))
        .ToDictionary(r => r.ItemId, r => r.Price);

    public async Task<IReadOnlyList<ClosingMovement>> GetMovementsAsync(
        DateOnly firstDay, DateOnly lastDay, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ClosingMovement>(
            CompanySql.Command(SelectMovements, companyId, new { From = firstDay, To = lastDay }, transaction, cancellationToken))).ToList();

    public Task<bool> HasClosedMonthBeforeAsync(string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(
            CompanySql.Command(SelectHasClosedMonthBefore, companyId, new { YearMonth = yearMonth }, transaction, cancellationToken));

    public Task SetPeriodAveragesAsync(
        IReadOnlyDictionary<long, PeriodAverage> averages, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var rows = averages.ToList();
        return transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdatePeriodAverages,
            companyId,
            new
            {
                Ids = rows.Select(r => r.Key).ToArray(),
                Prcs = rows.Select(r => r.Value.Prc).ToArray(),
                Amts = rows.Select(r => r.Value.Amt).ToArray(),
                User = user,
            },
            transaction,
            cancellationToken));
    }

    public Task ClearPeriodAveragesAsync(
        DateOnly firstDay, DateOnly lastDay, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            ClearPeriodAverages, companyId, new { From = firstDay, To = lastDay, User = user }, transaction, cancellationToken));

    public Task InsertMonthRowsAsync(
        string yearMonth, IReadOnlyList<MonthlyInventoryRow> rows, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        rows.Count == 0
            ? Task.CompletedTask
            : transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
                InsertMonthRow,
                companyId,
                rows.Select(r => new
                {
                    YearMonth = yearMonth,
                    r.ItemId,
                    r.WarehouseId,
                    r.BasQty,
                    r.BasAmt,
                    r.PeriodAvgPrc,
                    r.RcptQty,
                    r.RcptAmt,
                    r.IssueQty,
                    r.IssueAmt,
                    r.BalQty,
                    r.BalAmt,
                    User = user,
                }),
                transaction,
                cancellationToken));

    public Task DeleteMonthRowsAsync(string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(
            CompanySql.Command(DeleteMonthRows, companyId, new { YearMonth = yearMonth }, transaction, cancellationToken));

    public async Task<IReadOnlyList<ItemReplayMovement>> GetReplayMovementsAsync(
        IReadOnlyCollection<long> itemIds, DateOnly from, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ReplayRow>(CompanySql.Command(
            SelectReplayMovements, companyId, new { ItemIds = itemIds.ToArray(), From = from }, transaction, cancellationToken)))
        .Select(r => new ItemReplayMovement(r.ItemId, r.ItemCd, new ReplayMovement(r.Id, r.MovType, r.Qty, r.Prc, r.Amount, r.ParentMovementId)))
        .ToList();

    public Task UpdateMovementCostsAsync(
        IReadOnlyList<ReplayedMovement> movements, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        movements.Count == 0
            ? Task.CompletedTask
            : transaction.Connection!.ExecuteAsync(CompanySql.Command(
                UpdateMovementCosts,
                companyId,
                new
                {
                    Ids = movements.Select(m => m.Id).ToArray(),
                    Prcs = movements.Select(m => m.Prc).ToArray(),
                    Amts = movements.Select(m => m.Amount).ToArray(),
                    User = user,
                },
                transaction,
                cancellationToken));

    public Task UpdateItemCostsAsync(
        IReadOnlyList<(long ItemId, decimal StockValue, decimal MovingAverageCost)> items, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        items.Count == 0
            ? Task.CompletedTask
            : transaction.Connection!.ExecuteAsync(CompanySql.Command(
                UpdateItemCosts,
                companyId,
                new
                {
                    Ids = items.Select(i => i.ItemId).ToArray(),
                    Values = items.Select(i => i.StockValue).ToArray(),
                    Costs = items.Select(i => i.MovingAverageCost).ToArray(),
                    User = user,
                },
                transaction,
                cancellationToken));

    public Task SetCloseYearMonthAsync(
        string? closeYearMonth, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateCloseYearMonth, companyId, new { CloseYearMonth = closeYearMonth, User = user }, transaction, cancellationToken));

    public async Task<CostAdjustmentRow?> FindDraftAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QuerySingleOrDefaultAsync<HeaderRow>(
            CompanySql.Command(SelectDraft, companyId, null, transaction, cancellationToken)))?.ToRow();

    public async Task<CostAdjustmentRow?> FindCostAdjustmentAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QuerySingleOrDefaultAsync<HeaderRow>(CompanySql.Command(
            forUpdate ? SelectById + "\nFOR UPDATE" : SelectById, companyId, new { Id = id }, transaction, cancellationToken)))?.ToRow();

    public async Task<IReadOnlyList<CostAdjustmentLineRow>> GetLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<LineRow>(
            CompanySql.Command(SelectLines, companyId, new { Id = id }, transaction, cancellationToken)))
        .Select(r => r.ToRow()).ToList();

    public async Task<IReadOnlyList<CostAdjustmentRow>> SearchAsync(
        string? yearMonth, string? status, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<HeaderRow>(CompanySql.Command(
            Search, companyId, new { YearMonth = yearMonth, Status = status }, transaction, cancellationToken)))
        .Select(r => r.ToRow()).ToList();

    public Task DeleteDraftsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(DeleteDrafts, companyId, null, transaction, cancellationToken));

    public async Task<long> InsertDraftAsync(
        string adjustNo, string yearMonth, IReadOnlyList<CostAdjustmentLineValues> lines, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var id = await transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertDraft, companyId, new { AdjustNo = adjustNo, YearMonth = yearMonth, User = user }, transaction, cancellationToken));
        if (lines.Count > 0)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                InsertLines,
                companyId,
                new
                {
                    Id = id,
                    ItemIds = lines.Select(l => l.ItemId).ToArray(),
                    IssueQtys = lines.Select(l => l.IssueQty).ToArray(),
                    MovingAvgAmts = lines.Select(l => l.MovingAvgAmt).ToArray(),
                    PeriodAvgPrcs = lines.Select(l => l.PeriodAvgPrc).ToArray(),
                    PeriodAvgAmts = lines.Select(l => l.PeriodAvgAmt).ToArray(),
                    CalcAdjustAmts = lines.Select(l => l.CalcAdjustAmt).ToArray(),
                    EndingQtys = lines.Select(l => l.EndingQty).ToArray(),
                    User = user,
                },
                transaction,
                cancellationToken));
        }
        return id;
    }

    public async Task<bool> UpdateLineAsync(
        long id, long lineId, decimal adjustAmt, string? editReason, DateTimeOffset expectedUpdatedAt, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateLine,
            companyId,
            // Npgsql only accepts UTC values for timestamptz parameters
            new
            {
                Id = id,
                LineId = lineId,
                AdjustAmt = adjustAmt,
                EditReason = editReason,
                ExpectedUpdatedAt = expectedUpdatedAt.UtcDateTime,
                User = user,
            },
            transaction,
            cancellationToken)) == 1;

    public Task ConfirmAsync(
        long id, IReadOnlyDictionary<long, long> diffWarehouses, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var rows = diffWarehouses.ToList();
        return transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Confirm,
            companyId,
            new
            {
                Id = id,
                ItemIds = rows.Select(r => r.Key).ToArray(),
                WarehouseIds = rows.Select(r => r.Value).ToArray(),
                User = user,
            },
            transaction,
            cancellationToken));
    }

    public Task CancelConfirmedAsync(string yearMonth, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            CancelConfirmed, companyId, new { YearMonth = yearMonth, User = user }, transaction, cancellationToken));

    private sealed record DateRow(DateOnly? Value);

    private sealed record ReplayRow(long ItemId, string ItemCd, long Id, string MovType, decimal Qty, decimal Prc, decimal Amount, long? ParentMovementId);

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record HeaderRow(
        long Id, string AdjustNo, string YearMonth, string Status, DateTime CalculatedAt, string CalculatedBy, DateTime? ConfirmedAt,
        string? ConfirmedBy, DateTime? CancelledAt, string? CancelledBy)
    {
        public CostAdjustmentRow ToRow() => new(
            Id, AdjustNo, YearMonth, Status, Utc(CalculatedAt), CalculatedBy, ConfirmedAt is { } c ? Utc(c) : null, ConfirmedBy,
            CancelledAt is { } x ? Utc(x) : null, CancelledBy);
    }

    private sealed record LineRow(
        long Id, long ItemId, string ItemCd, string? ItemName, decimal IssueQty, decimal MovingAvgAmt, decimal PeriodAvgPrc, decimal PeriodAvgAmt,
        decimal CalcAdjustAmt, decimal AdjustAmt, string? EditReason, decimal EndingQty, string? DiffWarehouseCode, DateTime UpdatedAt)
    {
        public CostAdjustmentLineRow ToRow() => new(
            Id, ItemId, ItemCd, ItemName, IssueQty, MovingAvgAmt, PeriodAvgPrc, PeriodAvgAmt, CalcAdjustAmt, AdjustAmt, EditReason, EndingQty,
            DiffWarehouseCode, Utc(UpdatedAt));
    }

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
