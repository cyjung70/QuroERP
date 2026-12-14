using System.Data;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Tests.Mm.Inventory;

/// <summary>
/// In-memory closing tables of one company: bc_company.close_year_month, the ledger, mm_monthly_inventory, bc_item cost and the cost
/// adjustments. Movements are added with <see cref="Add"/>; Locks counts the company row locks (MM-BR-405).
/// </summary>
internal sealed class FakeInventoryClosingRepository : IInventoryClosingRepository
{
    private long _nextId = 100;
    private int _clock;

    public string? CloseYearMonth { get; set; }

    public List<Movement> Movements { get; } = [];

    public Dictionary<string, List<MonthlyInventoryRow>> MonthRows { get; } = [];

    public List<StockReconciliationDiff> Diffs { get; } = [];

    public Dictionary<long, (decimal StockValue, decimal Cost)> ItemCosts { get; } = [];

    public List<Document> Documents { get; } = [];

    public List<Line> Lines { get; } = [];

    public int Locks { get; private set; }

    public List<long> Companies { get; } = [];

    public Movement Add(
        string date, long item, long warehouse, string type, decimal qty, decimal prc, decimal? amount = null, long? parent = null)
    {
        var m = new Movement(_nextId++, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), item, warehouse, type, qty)
        {
            Prc = prc,
            Amount = amount ?? qty * prc,
            ParentId = parent,
        };
        Movements.Add(m);
        return m;
    }

    public Task<ClosingCompanyRow?> LockCompanyAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        Locks++;
        return GetCompanyAsync(companyId, transaction, cancellationToken);
    }

    public Task<ClosingCompanyRow?> GetCompanyAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        Companies.Add(companyId);
        return Task.FromResult<ClosingCompanyRow?>(new ClosingCompanyRow(CloseYearMonth, 2, 4));
    }

    public Task<DateOnly?> GetEarliestMovementDateAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Movements.Count == 0 ? (DateOnly?)null : Movements.Min(m => m.Date));

    public Task<IReadOnlyList<StockReconciliationDiff>> FindReconciliationDiffsAsync(
        string? lastClosedYearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StockReconciliationDiff>>(Diffs);

    public Task<IReadOnlyList<ClosingOpening>> GetMonthRowsAsync(
        string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ClosingOpening>>(
            [.. (MonthRows.GetValueOrDefault(yearMonth) ?? []).Select(r => new ClosingOpening(r.ItemId, r.ItemCd, r.WarehouseId, r.WarehouseCode, r.BalQty, r.BalAmt))]);

    public Task<IReadOnlyDictionary<long, decimal>> GetPreviousPricesAsync(
        string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<long, decimal>>(MonthRows
            .Where(e => string.CompareOrdinal(e.Key, yearMonth) < 0)
            .OrderBy(e => e.Key, StringComparer.Ordinal)
            .SelectMany(e => e.Value)
            .GroupBy(r => r.ItemId)
            .ToDictionary(g => g.Key, g => g.Last().PeriodAvgPrc));

    public Task<IReadOnlyList<ClosingMovement>> GetMovementsAsync(
        DateOnly firstDay, DateOnly lastDay, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ClosingMovement>>([.. Movements.Where(m => m.Date >= firstDay && m.Date <= lastDay)
            .OrderBy(m => m.Date).ThenBy(m => m.Id)
            .Select(m => new ClosingMovement(
                m.Id, m.ItemId, Code(m.ItemId), m.WarehouseId, Warehouse(m.WarehouseId), m.Type, m.Qty, m.Prc, m.Amount,
                (m.ParentId is { } p ? Movements.Single(x => x.Id == p).Qty : m.Qty) > 0))]);

    public Task<bool> HasClosedMonthBeforeAsync(string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(MonthRows.Keys.Any(k => string.CompareOrdinal(k, yearMonth) < 0)
            || Documents.Any(d => d.Status == CostAdjustmentStatus.Confirmed && string.CompareOrdinal(d.YearMonth, yearMonth) < 0));

    public Task SetPeriodAveragesAsync(
        IReadOnlyDictionary<long, PeriodAverage> averages, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        foreach (var (id, average) in averages)
        {
            var m = Movements.Single(x => x.Id == id);
            m.PeriodAvgPrc = average.Prc;
            m.PeriodAvgAmt = average.Amt;
        }
        return Task.CompletedTask;
    }

    public Task ClearPeriodAveragesAsync(
        DateOnly firstDay, DateOnly lastDay, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        foreach (var m in Movements.Where(m => m.Date >= firstDay && m.Date <= lastDay))
        {
            m.PeriodAvgPrc = null;
            m.PeriodAvgAmt = null;
        }
        return Task.CompletedTask;
    }

    public Task InsertMonthRowsAsync(
        string yearMonth, IReadOnlyList<MonthlyInventoryRow> rows, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        MonthRows[yearMonth] = [.. rows];
        return Task.CompletedTask;
    }

    public Task DeleteMonthRowsAsync(string yearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        MonthRows.Remove(yearMonth);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ItemReplayMovement>> GetReplayMovementsAsync(
        IReadOnlyCollection<long> itemIds, DateOnly from, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ItemReplayMovement>>([.. Movements.Where(m => itemIds.Contains(m.ItemId) && m.Date >= from)
            .OrderBy(m => m.ItemId).ThenBy(m => m.Date).ThenBy(m => m.Id)
            .Select(m => new ItemReplayMovement(m.ItemId, Code(m.ItemId), new ReplayMovement(m.Id, m.Type, m.Qty, m.Prc, m.Amount, m.ParentId)))]);

    public Task UpdateMovementCostsAsync(
        IReadOnlyList<ReplayedMovement> movements, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        foreach (var r in movements)
        {
            var m = Movements.Single(x => x.Id == r.Id);
            m.Prc = r.Prc;
            m.Amount = r.Amount;
        }
        return Task.CompletedTask;
    }

    public Task UpdateItemCostsAsync(
        IReadOnlyList<(long ItemId, decimal StockValue, decimal MovingAverageCost)> items, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        foreach (var (itemId, value, cost) in items)
        {
            ItemCosts[itemId] = (value, cost);
        }
        return Task.CompletedTask;
    }

    public Task SetCloseYearMonthAsync(string? closeYearMonth, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        CloseYearMonth = closeYearMonth;
        return Task.CompletedTask;
    }

    public Task<CostAdjustmentRow?> FindDraftAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Documents.LastOrDefault(d => d.Status == CostAdjustmentStatus.Draft)?.ToRow());

    public Task<CostAdjustmentRow?> FindCostAdjustmentAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Documents.SingleOrDefault(d => d.Id == id)?.ToRow());

    public Task<IReadOnlyList<CostAdjustmentLineRow>> GetLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CostAdjustmentLineRow>>([.. Lines.Where(l => l.DocumentId == id).OrderBy(l => l.Seq).Select(l => l.ToRow())]);

    public Task<IReadOnlyList<CostAdjustmentRow>> SearchAsync(
        string? yearMonth, string? status, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CostAdjustmentRow>>([.. Documents
            .Where(d => (yearMonth is null || d.YearMonth == yearMonth) && (status is null || d.Status == status))
            .OrderByDescending(d => d.Id).Select(d => d.ToRow())]);

    public Task DeleteDraftsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var drafts = Documents.Where(d => d.Status == CostAdjustmentStatus.Draft).Select(d => d.Id).ToHashSet();
        Lines.RemoveAll(l => drafts.Contains(l.DocumentId));
        Documents.RemoveAll(d => drafts.Contains(d.Id));
        return Task.CompletedTask;
    }

    public Task<long> InsertDraftAsync(
        string adjustNo, string yearMonth, IReadOnlyList<CostAdjustmentLineValues> lines, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var id = _nextId++;
        Documents.Add(new Document(id, adjustNo, yearMonth) { CalculatedBy = user });
        var seq = 0;
        foreach (var l in lines.OrderBy(l => Code(l.ItemId), StringComparer.Ordinal))
        {
            Lines.Add(new Line(_nextId++, id, ++seq, l) { AdjustAmt = l.CalcAdjustAmt, UpdatedAt = Stamp() });
        }
        return Task.FromResult(id);
    }

    public Task<bool> UpdateLineAsync(
        long id, long lineId, decimal adjustAmt, string? editReason, DateTimeOffset expectedUpdatedAt, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var line = Lines.SingleOrDefault(l => l.DocumentId == id && l.Id == lineId);
        if (line is null || line.UpdatedAt != expectedUpdatedAt)
        {
            return Task.FromResult(false);
        }
        line.AdjustAmt = adjustAmt;
        line.EditReason = editReason;
        line.UpdatedAt = Stamp();
        return Task.FromResult(true);
    }

    public Task ConfirmAsync(
        long id, IReadOnlyDictionary<long, long> diffWarehouses, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var document = Documents.Single(d => d.Id == id);
        document.Status = CostAdjustmentStatus.Confirmed;
        document.ConfirmedBy = user;
        foreach (var line in Lines.Where(l => l.DocumentId == id && diffWarehouses.ContainsKey(l.Values.ItemId)))
        {
            line.DiffWarehouseId = diffWarehouses[line.Values.ItemId];
        }
        return Task.CompletedTask;
    }

    public Task CancelConfirmedAsync(string yearMonth, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        foreach (var d in Documents.Where(d => d.YearMonth == yearMonth && d.Status == CostAdjustmentStatus.Confirmed))
        {
            d.Status = CostAdjustmentStatus.Cancelled;
            d.CancelledBy = user;
        }
        return Task.CompletedTask;
    }

    // Item 1 is A, 2 is B; warehouse 10 is W1, 20 is W2
    public static string Code(long itemId) => itemId == 1 ? "A" : "B";

    public static string Warehouse(long warehouseId) => warehouseId == 10 ? "W1" : "W2";

    private DateTimeOffset Stamp() => DateTimeOffset.UnixEpoch.AddSeconds(++_clock);

    public sealed class Movement(long id, DateOnly date, long itemId, long warehouseId, string type, decimal qty)
    {
        public long Id { get; } = id;

        public DateOnly Date { get; } = date;

        public long ItemId { get; } = itemId;

        public long WarehouseId { get; } = warehouseId;

        public string Type { get; } = type;

        public decimal Qty { get; } = qty;

        public decimal Prc { get; set; }

        public decimal Amount { get; set; }

        public long? ParentId { get; init; }

        public decimal? PeriodAvgPrc { get; set; }

        public decimal? PeriodAvgAmt { get; set; }
    }

    public sealed class Document(long id, string adjustNo, string yearMonth)
    {
        public long Id { get; } = id;

        public string AdjustNo { get; } = adjustNo;

        public string YearMonth { get; } = yearMonth;

        public string Status { get; set; } = CostAdjustmentStatus.Draft;

        public string CalculatedBy { get; init; } = "";

        public string? ConfirmedBy { get; set; }

        public string? CancelledBy { get; set; }

        public CostAdjustmentRow ToRow() => new(
            Id, AdjustNo, YearMonth, Status, DateTimeOffset.UnixEpoch, CalculatedBy, ConfirmedBy is null ? null : DateTimeOffset.UnixEpoch,
            ConfirmedBy, CancelledBy is null ? null : DateTimeOffset.UnixEpoch, CancelledBy);
    }

    public sealed class Line(long id, long documentId, int seq, CostAdjustmentLineValues values)
    {
        public long Id { get; } = id;

        public long DocumentId { get; } = documentId;

        public int Seq { get; } = seq;

        public CostAdjustmentLineValues Values { get; } = values;

        public decimal AdjustAmt { get; set; }

        public string? EditReason { get; set; }

        public long? DiffWarehouseId { get; set; }

        public DateTimeOffset UpdatedAt { get; set; }

        public CostAdjustmentLineRow ToRow() => new(
            Id, Values.ItemId, Code(Values.ItemId), "Item " + Code(Values.ItemId), Values.IssueQty, Values.MovingAvgAmt, Values.PeriodAvgPrc,
            Values.PeriodAvgAmt, Values.CalcAdjustAmt, AdjustAmt, EditReason, Values.EndingQty,
            DiffWarehouseId is { } w ? Warehouse(w) : null, UpdatedAt);
    }
}
