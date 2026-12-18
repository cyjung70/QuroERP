using System.Globalization;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Mm.Inventory;

/// <summary>The closing balance of one item + warehouse in the month before the target month (MM-BR-006, MM-BR-409).</summary>
public sealed record ClosingOpening(long ItemId, string ItemCd, long WarehouseId, string WarehouseCode, decimal Qty, decimal Amt);

/// <summary>
/// One movement of the target month. OriginalIncrease: the original movement (itself, or the one a reversal cancels) added stock, so
/// a stock count reversal stays on its original's side (MM-BR-410). OriginalPeriodAvgPrc: the confirmed month average price of the
/// issue a sales return (RT) gives back, null when that issue is in the target month (MM-BR-410).
/// </summary>
public sealed record ClosingMovement(
    long Id, long ItemId, string ItemCd, long WarehouseId, string WarehouseCode, string MovType, decimal Qty, decimal Prc, decimal Amount,
    bool OriginalIncrease, decimal? OriginalPeriodAvgPrc = null);

/// <summary>One mm_monthly_inventory row: quantities of the item + warehouse, amounts at the month average (MM-BR-006, MM-BR-402).</summary>
public sealed record MonthlyInventoryRow(
    long ItemId, string ItemCd, long WarehouseId, string WarehouseCode, decimal BasQty, decimal BasAmt, decimal PeriodAvgPrc,
    decimal RcptQty, decimal RcptAmt, decimal IssueQty, decimal IssueAmt, decimal BalQty, decimal BalAmt);

/// <summary>
/// The computed values of one cost adjustment line (MM-BR-417): issue qty = −Σqty, moving average cost = −Σamount, month average
/// cost = −Σperiod_avg_amt of the item's decreasing movements, the computed adjustment = month average cost − moving average cost,
/// and the item's closing qty over all warehouses.
/// </summary>
public sealed record CostAdjustmentLineValues(
    long ItemId, decimal IssueQty, decimal MovingAvgAmt, decimal PeriodAvgPrc, decimal PeriodAvgAmt, decimal CalcAdjustAmt, decimal EndingQty);

/// <summary>The month average of one movement: the item's price and the movement's amount at it (MM-BR-412).</summary>
public sealed record PeriodAverage(decimal Prc, decimal Amt);

/// <summary>The result of a closing calculation: the month rows, the month average of every movement, and the cost adjustment lines.</summary>
public sealed record ClosingCalculation(
    IReadOnlyList<MonthlyInventoryRow> Rows, IReadOnlyDictionary<long, PeriodAverage> PeriodAverages, IReadOnlyList<CostAdjustmentLineValues> Lines);

/// <summary>The month total average adjustment of one item + warehouse: the change of its stock value, signed (base currency).</summary>
public sealed record StockAdjustment(long ItemId, long WarehouseId, decimal Amt);

/// <summary>A stock reconciliation difference (MM-BR-605): an item + warehouse, or an item over all warehouses (empty warehouse code).</summary>
public sealed record StockReconciliationDiff(string ItemCd, string WarehouseCode, decimal OnHandQty, decimal LedgerQty);

/// <summary>Cost adjustment document status (MM-BR-419): DRAFT → CONFIRMED → CANCELLED.</summary>
public static class CostAdjustmentStatus
{
    public const string Draft = "DRAFT";
    public const string Confirmed = "CONFIRMED";
    public const string Cancelled = "CANCELLED";

    public static IReadOnlyList<string> All { get; } = [Draft, Confirmed, Cancelled];
}

/// <summary>
/// Inventory month closing (MM closing.md, MM-UC-008): the target month, the checks before it, and the month total average cost
/// (MM-BR-401~421). Every value is computed here; the services only read and write it.
/// </summary>
public static class MonthlyClosing
{
    /// <summary>No stock movement, so there is no month to close (MM-BR-401).</summary>
    public const string NoMovementCode = "MM-E-401";

    /// <summary>Only a month before the current month can be closed (MM-BR-402). Arg: the month (YYYY-MM).</summary>
    public const string FutureMonthCode = "MM-E-402";

    /// <summary>An item + warehouse ends the month below zero (MM-BR-407). Arg: item / warehouse / qty list.</summary>
    public const string NegativeEndingCode = "MM-E-407";

    /// <summary>On-hand and ledger differ (MM-BR-408, MM-BR-605). Arg: item / warehouse / on-hand / ledger list.</summary>
    public const string ReconciliationCode = "MM-E-408";

    /// <summary>The month's movements changed after the calculation; calculate again (MM-BR-418).</summary>
    public const string ChangedCode = "MM-E-418";

    /// <summary>The cost adjustment is not a DRAFT of the target month (MM-BR-419).</summary>
    public const string NotDraftCode = "MM-E-419";

    /// <summary>The inventory setting does not allow editing the adjustment amount (MM-BR-420).</summary>
    public const string EditNotAllowedCode = "MM-E-420";

    /// <summary>An edited adjustment amount needs a reason (MM-BR-420).</summary>
    public const string ReasonRequiredCode = "MM-E-421";

    /// <summary>The adjustment of an item whose closing qty is 0 or less cannot be edited (MM-BR-421). Arg: item code.</summary>
    public const string NoEndingQtyCode = "MM-E-422";

    /// <summary>The longest edit reason (MM-BR-420).</summary>
    public const int MaxReasonLength = 200;

    /// <summary>
    /// MM-BR-401: the target month is close_year_month, or the month of the earliest movement when no month is closed yet.
    /// </summary>
    /// <exception cref="DomainException">MM-E-401 when no month is closed and there is no movement.</exception>
    public static string TargetMonth(string? closeYearMonth, DateOnly? earliestMovementDt) =>
        NextTargetMonth(closeYearMonth, earliestMovementDt) ?? throw new DomainException(NoMovementCode);

    /// <returns>The target month (YYYYMM), or null when no month is closed and there is no movement (MM-BR-406).</returns>
    public static string? NextTargetMonth(string? closeYearMonth, DateOnly? earliestMovementDt) =>
        closeYearMonth ?? earliestMovementDt?.ToString("yyyyMM", CultureInfo.InvariantCulture);

    /// <returns>The last closed month (YYYYMM), the month before close_year_month, or null (MM-BR-406).</returns>
    public static string? LastClosedMonth(string? closeYearMonth) => closeYearMonth is null ? null : Previous(closeYearMonth);

    /// <summary>MM-BR-402: a month before the current month only.</summary>
    /// <exception cref="DomainException">MM-E-402 for the current month or a later one.</exception>
    public static void EnsurePastMonth(string yearMonth, DateOnly today)
    {
        if (LastDay(yearMonth) >= new DateOnly(today.Year, today.Month, 1))
        {
            throw new DomainException(FutureMonthCode, Display(yearMonth));
        }
    }

    /// <summary>MM-BR-408: the stock reconciliation must have no difference.</summary>
    /// <exception cref="DomainException">MM-E-408 with "item / warehouse: on-hand, ledger" of every difference.</exception>
    public static void EnsureReconciled(IReadOnlyCollection<StockReconciliationDiff> diffs)
    {
        if (diffs.Count > 0)
        {
            throw new DomainException(ReconciliationCode, string.Join(", ", diffs.Select(d =>
                string.Create(CultureInfo.InvariantCulture, $"{d.ItemCd} / {d.WarehouseCode}: {d.OnHandQty}, {d.LedgerQty}"))));
        }
    }

    /// <summary>MM-BR-407: whatever the negative stock mode is, no item + warehouse may end the month below zero.</summary>
    /// <exception cref="DomainException">MM-E-407 with "item / warehouse: qty" of every negative row.</exception>
    public static void EnsureNoNegativeEnding(IEnumerable<MonthlyInventoryRow> rows)
    {
        var negative = rows.Where(r => r.BalQty < 0).OrderBy(r => r.ItemCd, StringComparer.Ordinal)
            .ThenBy(r => r.WarehouseCode, StringComparer.Ordinal).ToList();
        if (negative.Count > 0)
        {
            throw new DomainException(NegativeEndingCode, string.Join(", ", negative.Select(r =>
                string.Create(CultureInfo.InvariantCulture, $"{r.ItemCd} / {r.WarehouseCode}: {r.BalQty}"))));
        }
    }

    /// <summary>
    /// MM-BR-410: the movements that make the month's receipts of the price: receipts (GR, UR, BP, DR) and their reversals, a stock
    /// count increase and its reversal, a price difference (PV) and a vendor return (VR) at their own amounts. Transfers (TR, LT) and
    /// sales returns (RT) are not receipts.
    /// </summary>
    public static bool IsPriceReceipt(ClosingMovement movement)
    {
        ArgumentNullException.ThrowIfNull(movement);
        return movement.MovType switch
        {
            MovementType.PriceVariance or MovementType.VendorReturn => true,
            MovementType.StockTransfer or MovementType.LocationTransfer or MovementType.Return => false,
            MovementType.GoodsReceipt or MovementType.UnplannedReceipt or MovementType.SetAssembly or MovementType.DisassemblyReceipt
                or MovementType.StockCount => movement.OriginalIncrease,
            _ => false,
        };
    }

    /// <summary>
    /// MM-BR-409~412, MM-BR-417: the month total average price of every item, the month average amount of every movement, the month
    /// rows of every item + warehouse and the cost adjustment lines. Nothing is saved.
    /// </summary>
    /// <param name="openings">The closing rows of the month before (none when no month is closed).</param>
    /// <param name="movements">The month's movements in date and id order.</param>
    /// <param name="previousPrices">The last confirmed month average price of each item (MM-BR-411).</param>
    /// <param name="priceDecimals">The MM unit price decimals of the base currency's country (MM-BR-412).</param>
    /// <param name="amountDecimals">The base currency decimals (MM-BR-412).</param>
    public static ClosingCalculation Calculate(
        IReadOnlyCollection<ClosingOpening> openings, IReadOnlyList<ClosingMovement> movements,
        IReadOnlyDictionary<long, decimal> previousPrices, int priceDecimals, int amountDecimals)
    {
        ArgumentNullException.ThrowIfNull(openings);
        ArgumentNullException.ThrowIfNull(movements);
        ArgumentNullException.ThrowIfNull(previousPrices);
        var averages = new Dictionary<long, PeriodAverage>();
        var rows = new List<MonthlyInventoryRow>();
        var lines = new List<CostAdjustmentLineValues>();
        var openingsByItem = openings.ToLookup(o => o.ItemId);
        var movementsByItem = movements.ToLookup(m => m.ItemId);

        foreach (var itemId in openings.Select(o => o.ItemId).Concat(movements.Select(m => m.ItemId)).Distinct().Order())
        {
            var itemOpenings = openingsByItem[itemId].ToList();
            var itemMovements = movementsByItem[itemId].ToList();
            var price = Price(itemOpenings, itemMovements, previousPrices.TryGetValue(itemId, out var previous) ? previous : null, priceDecimals);

            foreach (var m in itemMovements)
            {
                var amount = IsPriceReceipt(m)
                    ? m.Amount
                    : Math.Round(m.Qty * (m.MovType == MovementType.Return ? m.OriginalPeriodAvgPrc ?? price : price), amountDecimals, MidpointRounding.AwayFromZero);
                averages[m.Id] = new PeriodAverage(price, amount);
            }

            var itemRows = Rows(itemId, itemOpenings, itemMovements, averages, price);
            rows.AddRange(itemRows);

            // MM-BR-417: the decreasing movements valued at the month average; transfers net to zero for the item
            var valued = itemMovements.Where(m => !IsPriceReceipt(m) && m.MovType is not (MovementType.StockTransfer or MovementType.LocationTransfer)).ToList();
            if (valued.Count > 0)
            {
                var movingAvgAmt = -valued.Sum(m => m.Amount);
                var periodAvgAmt = -valued.Sum(m => averages[m.Id].Amt);
                lines.Add(new CostAdjustmentLineValues(
                    itemId, -valued.Sum(m => m.Qty), movingAvgAmt, price, periodAvgAmt, periodAvgAmt - movingAvgAmt, itemRows.Sum(r => r.BalQty)));
            }
        }
        return new ClosingCalculation(rows, averages, lines);
    }

    /// <summary>
    /// MM-BR-418: the document's lines are the computed lines: the same items with the same issue qty, moving average cost, month
    /// average price, month average cost and computed adjustment.
    /// </summary>
    public static bool SameLines(IReadOnlyCollection<CostAdjustmentLineValues> saved, IReadOnlyCollection<CostAdjustmentLineValues> computed)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(computed);
        if (saved.Count != computed.Count)
        {
            return false;
        }
        var byItem = computed.ToDictionary(l => l.ItemId);
        return saved.All(s => byItem.TryGetValue(s.ItemId, out var c)
            && s.IssueQty == c.IssueQty && s.MovingAvgAmt == c.MovingAvgAmt && s.PeriodAvgPrc == c.PeriodAvgPrc
            && s.PeriodAvgAmt == c.PeriodAvgAmt && s.CalcAdjustAmt == c.CalcAdjustAmt);
    }

    /// <summary>
    /// MM-BR-421: an edited line puts its difference (computed − edited adjustment) into the closing amount of the item's warehouse
    /// with the most closing qty (the first warehouse code on a tie). The ledger's month average amounts stay as computed.
    /// </summary>
    /// <param name="edited">Item id, computed adjustment and edited adjustment of every line.</param>
    /// <returns>The rows with the differences added, and the warehouse that took the difference of every edited item.</returns>
    public static (IReadOnlyList<MonthlyInventoryRow> Rows, IReadOnlyDictionary<long, long> DiffWarehouses) ApplyAdjustments(
        IReadOnlyList<MonthlyInventoryRow> rows, IEnumerable<(long ItemId, decimal CalcAdjustAmt, decimal AdjustAmt)> edited)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(edited);
        var result = rows.ToList();
        var warehouses = new Dictionary<long, long>();
        foreach (var (itemId, calc, adjust) in edited.Where(e => e.CalcAdjustAmt != e.AdjustAmt))
        {
            var index = result.Select((r, i) => (Row: r, Index: i)).Where(x => x.Row.ItemId == itemId)
                .OrderByDescending(x => x.Row.BalQty).ThenBy(x => x.Row.WarehouseCode, StringComparer.Ordinal)
                .Select(x => (int?)x.Index).FirstOrDefault()
                ?? throw new InvalidOperationException($"Item {itemId} has no month row.");
            result[index] = result[index] with { BalAmt = result[index].BalAmt + calc - adjust };
            warehouses[itemId] = result[index].WarehouseId;
        }
        return (result, warehouses);
    }

    /// <summary>
    /// The month total average adjustment of every item + warehouse (posting-events.md 5.1, MonthClosed): how much the closing changes
    /// the stock value, signed. It is Σ (month average amount − amount) of the warehouse's movements (a price receipt adds nothing,
    /// transfers move the change between warehouses), plus the difference (computed − edited adjustment) of an edited line in the
    /// warehouse that took it (MM-BR-421). Over an item the amounts add up to −(its adjustment). Zero amounts are left out.
    /// </summary>
    /// <param name="movements">The month's movements.</param>
    /// <param name="averages">The month average of every movement (<see cref="ClosingCalculation.PeriodAverages"/>).</param>
    /// <param name="diffWarehouses">The warehouse that took the difference of every edited item (<see cref="ApplyAdjustments"/>).</param>
    /// <param name="edited">Item id, computed adjustment and edited adjustment of every line.</param>
    public static IReadOnlyList<StockAdjustment> StockAdjustments(
        IReadOnlyList<ClosingMovement> movements, IReadOnlyDictionary<long, PeriodAverage> averages,
        IReadOnlyDictionary<long, long> diffWarehouses, IEnumerable<(long ItemId, decimal CalcAdjustAmt, decimal AdjustAmt)> edited)
    {
        ArgumentNullException.ThrowIfNull(movements);
        ArgumentNullException.ThrowIfNull(averages);
        ArgumentNullException.ThrowIfNull(diffWarehouses);
        ArgumentNullException.ThrowIfNull(edited);
        var amounts = new Dictionary<(long ItemId, long WarehouseId), decimal>();
        foreach (var m in movements.Where(m => averages.ContainsKey(m.Id)))
        {
            amounts[(m.ItemId, m.WarehouseId)] = amounts.GetValueOrDefault((m.ItemId, m.WarehouseId)) + averages[m.Id].Amt - m.Amount;
        }
        foreach (var (itemId, calc, adjust) in edited.Where(e => e.CalcAdjustAmt != e.AdjustAmt))
        {
            if (diffWarehouses.TryGetValue(itemId, out var warehouseId))
            {
                amounts[(itemId, warehouseId)] = amounts.GetValueOrDefault((itemId, warehouseId)) + calc - adjust;
            }
        }
        return [.. amounts.Where(a => a.Value != 0).OrderBy(a => a.Key.ItemId).ThenBy(a => a.Key.WarehouseId)
            .Select(a => new StockAdjustment(a.Key.ItemId, a.Key.WarehouseId, a.Value))];
    }

    /// <summary>MM-BR-420, MM-BR-421: an adjustment amount can be edited only when the setting allows it and the item ends above zero.</summary>
    /// <param name="reason">Required when the amount differs from the computed one.</param>
    /// <exception cref="DomainException">MM-E-420 setting off, MM-E-421 no reason, MM-E-422 closing qty 0 or less.</exception>
    public static void EnsureEditable(bool allowEdit, decimal calcAdjustAmt, decimal adjustAmt, string? reason, decimal endingQty, string itemCd)
    {
        if (!allowEdit)
        {
            throw new DomainException(EditNotAllowedCode);
        }
        if (adjustAmt != calcAdjustAmt && string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException(ReasonRequiredCode);
        }
        if (endingQty <= 0)
        {
            throw new DomainException(NoEndingQtyCode, itemCd);
        }
    }

    /// <summary>The first day of a YYYYMM month.</summary>
    public static DateOnly FirstDay(string yearMonth) =>
        DateOnly.TryParseExact(yearMonth + "01", "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : throw new ArgumentException($"'{yearMonth}' is not YYYYMM.", nameof(yearMonth));

    public static DateOnly LastDay(string yearMonth) => FirstDay(yearMonth).AddMonths(1).AddDays(-1);

    public static string Next(string yearMonth) => FirstDay(yearMonth).AddMonths(1).ToString("yyyyMM", CultureInfo.InvariantCulture);

    public static string Previous(string yearMonth) => FirstDay(yearMonth).AddMonths(-1).ToString("yyyyMM", CultureInfo.InvariantCulture);

    /// <summary>YYYYMM as the API shows it: YYYY-MM.</summary>
    public static string Display(string yearMonth) => FirstDay(yearMonth).ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <returns>YYYYMM of a YYYY-MM or YYYYMM value, or null when it is neither.</returns>
    public static string? Parse(string? value)
    {
        var text = value?.Trim().Replace("-", "", StringComparison.Ordinal);
        return text is { Length: 6 }
            && DateOnly.TryParseExact(text + "01", "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            ? text
            : null;
    }

    // MM-BR-409, MM-BR-411: (opening + receipts) / (opening qty + receipt qty) over all warehouses. At 0 or less: the last confirmed
    // price, else receipts / receipt qty, else the month's last moving average cost
    private static decimal Price(
        IReadOnlyList<ClosingOpening> openings, IReadOnlyList<ClosingMovement> movements, decimal? previous, int priceDecimals)
    {
        var receipts = movements.Where(IsPriceReceipt).ToList();
        var rcptQty = receipts.Sum(m => m.Qty);
        var rcptAmt = receipts.Sum(m => m.Amount);
        var qty = openings.Sum(o => o.Qty) + rcptQty;
        decimal price;
        if (qty > 0)
        {
            price = (openings.Sum(o => o.Amt) + rcptAmt) / qty;
        }
        else if (previous is { } last)
        {
            price = last;
        }
        else if (rcptQty != 0)
        {
            price = rcptAmt / rcptQty;
        }
        else
        {
            price = movements.LastOrDefault(m => !MovementType.IsAmountOnly(m.MovType))?.Prc ?? 0m;
        }
        return Math.Round(price, priceDecimals, MidpointRounding.AwayFromZero);
    }

    // MM-BR-006: quantities per item + warehouse, amounts at the month average; a row with only zeros is left out
    private static List<MonthlyInventoryRow> Rows(
        long itemId, IReadOnlyList<ClosingOpening> openings, IReadOnlyList<ClosingMovement> movements, Dictionary<long, PeriodAverage> averages, decimal price)
    {
        var codes = openings.Select(o => (o.WarehouseId, o.ItemCd, o.WarehouseCode))
            .Concat(movements.Select(m => (m.WarehouseId, m.ItemCd, m.WarehouseCode)))
            .GroupBy(x => x.WarehouseId).ToDictionary(g => g.Key, g => g.First());
        var rows = new List<MonthlyInventoryRow>();
        foreach (var (warehouseId, (_, itemCd, warehouseCode)) in codes.OrderBy(c => c.Value.WarehouseCode, StringComparer.Ordinal))
        {
            var opening = openings.Where(o => o.WarehouseId == warehouseId).ToList();
            var month = MonthlyInventory.Roll(
                opening.Sum(o => o.Qty), opening.Sum(o => o.Amt),
                movements.Where(m => m.WarehouseId == warehouseId).Select(m => (m.MovType, m.Qty, averages[m.Id].Amt)));
            if (month is { BasQty: 0, BasAmt: 0, RcptQty: 0, RcptAmt: 0, IssueQty: 0, IssueAmt: 0 })
            {
                continue;
            }
            rows.Add(new MonthlyInventoryRow(
                itemId, itemCd, warehouseId, warehouseCode, month.BasQty, month.BasAmt, price,
                month.RcptQty, month.RcptAmt, month.IssueQty, month.IssueAmt, month.BalQty, month.BalAmt));
        }
        return rows;
    }
}
