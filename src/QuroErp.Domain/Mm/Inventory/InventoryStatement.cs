using System.Globalization;

namespace QuroErp.Domain.Mm.Inventory;

/// <summary>The column of the inventory statement a movement type adds to (MM-BR-657).</summary>
public enum InventoryStatementColumn
{
    /// <summary>GR: purchase receipts.</summary>
    Purchase,

    /// <summary>DN and GI: issues, shown positive.</summary>
    Sales,

    /// <summary>Every other type with a qty: UR, RT, BP, CT, TR, VR and the types the rule does not name (LT, BI, DA, DR).</summary>
    Other,
}

/// <summary>
/// The period of the inventory statement (MM-BR-657): the 1st of the report date's month to the report date. The opening balance is
/// the balance at the end of the previous month (MM-BR-604): the closing of the last closed month before the period plus the
/// movements after that month up to the day before the period.
/// </summary>
/// <param name="BaseYearMonth">The closed month (yyyyMM) whose closing rows are the base, or null when no month before the period is closed.</param>
/// <param name="BaseMonthEnd">The last day of the base month, or null with no base month: every movement before the period counts.</param>
public sealed record InventoryStatementPeriod(DateOnly From, DateOnly To, string? BaseYearMonth, DateOnly? BaseMonthEnd)
{
    /// <param name="reportDate">The report date (MM-BR-657, default today).</param>
    /// <param name="closeYearMonth">The company's last closed month (yyyyMM), or null when no month is closed.</param>
    public static InventoryStatementPeriod Of(DateOnly reportDate, string? closeYearMonth)
    {
        var from = new DateOnly(reportDate.Year, reportDate.Month, 1);
        var previousMonthEnd = from.AddDays(-1);
        if (string.IsNullOrWhiteSpace(closeYearMonth)
            || !DateOnly.TryParseExact(
                closeYearMonth.Trim() + "01", "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var closedMonth))
        {
            return new InventoryStatementPeriod(from, reportDate, null, null);
        }

        // A closed month on or after the period is not the base: the month before the period is closed then too
        var baseMonthEnd = closedMonth.AddMonths(1).AddDays(-1);
        if (baseMonthEnd > previousMonthEnd)
        {
            baseMonthEnd = previousMonthEnd;
        }
        return new InventoryStatementPeriod(from, reportDate, baseMonthEnd.ToString("yyyyMM", CultureInfo.InvariantCulture), baseMonthEnd);
    }
}

/// <summary>An item of the inventory statement with its item-level values (decision of TASK-MM-022: amounts are per item).</summary>
/// <param name="OpeningQty">The opening balance (MM-BR-604) of the chosen warehouse, or of all warehouses.</param>
/// <param name="StockAmt">The base month's closing amount plus the movement amounts up to the report date, all warehouses.</param>
/// <param name="SalesAmt">Invoice line supply amounts in the base currency in the period, Void left out.</param>
/// <param name="FobPrice">The standard purchase price (<c>bc_item.usd_prc</c>), null when not set.</param>
public sealed record InventoryStatementItem(
    long ItemId, string ItemCd, string? ItemName, string? ItemClass, decimal OpeningQty, decimal StockAmt, decimal SalesAmt, decimal? FobPrice);

/// <summary>The net qty of one movement type of an item in the period, reversals included (they carry the opposite sign).</summary>
public sealed record InventoryStatementMovement(long ItemId, string MovType, decimal Qty);

/// <summary>A row of the statement: an item class (summary) or an item (detail, MM-BR-658).</summary>
public sealed record InventoryStatementRow(
    string? ItemClass, long? ItemId, string? ItemCd, string? ItemName, decimal CarryOverQty, decimal PurchaseQty, decimal SalesQty,
    decimal DiffQty, decimal OnhandQty, decimal FobAmt, decimal StockAmt, decimal SalesAmt)
{
    /// <summary>Closing = opening + purchase − sales + other (MM-BR-657).</summary>
    public static decimal Closing(decimal opening, decimal purchase, decimal sales, decimal other) => opening + purchase - sales + other;

    public bool IsEmpty() =>
        CarryOverQty == 0 && PurchaseQty == 0 && SalesQty == 0 && DiffQty == 0 && OnhandQty == 0 && FobAmt == 0 && StockAmt == 0 && SalesAmt == 0;
}

/// <summary>Inventory statement (MM-UC-014, MM-UC-015): movement columns, closing and the rows by item class or by item.</summary>
public static class InventoryStatementRules
{
    /// <summary>A required condition is missing. Arg: its name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>
    /// The column a movement type adds to (MM-BR-657), or null for a movement without qty (PV). Types the rule does not name go to
    /// Other, so the closing always equals the ledger balance (MM-BR-659, decision of TASK-MM-022).
    /// </summary>
    public static InventoryStatementColumn? ColumnOf(string movType) => movType switch
    {
        MovementType.GoodsReceipt => InventoryStatementColumn.Purchase,
        MovementType.Delivery or MovementType.GoodsIssue => InventoryStatementColumn.Sales,
        MovementType.PriceVariance => null,
        _ => InventoryStatementColumn.Other,
    };

    /// <summary>One row per item (detail) or per item class (summary), rows with only zeros left out.</summary>
    /// <param name="detail">true for item rows ordered by item code, false for item class rows ordered by class.</param>
    public static IReadOnlyList<InventoryStatementRow> Build(
        IEnumerable<InventoryStatementItem> items, IEnumerable<InventoryStatementMovement> movements, bool detail)
    {
        var byItem = movements.GroupBy(m => m.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        var itemRows = items.Select(item =>
        {
            decimal purchase = 0m, sales = 0m, other = 0m;
            foreach (var m in byItem.GetValueOrDefault(item.ItemId) ?? [])
            {
                switch (ColumnOf(m.MovType))
                {
                    case InventoryStatementColumn.Purchase: purchase += m.Qty; break;
                    // Issues are negative movements, shown positive
                    case InventoryStatementColumn.Sales: sales -= m.Qty; break;
                    case InventoryStatementColumn.Other: other += m.Qty; break;
                }
            }
            var closing = InventoryStatementRow.Closing(item.OpeningQty, purchase, sales, other);
            return new InventoryStatementRow(
                item.ItemClass, item.ItemId, item.ItemCd, item.ItemName, item.OpeningQty, purchase, sales, other, closing,
                (item.FobPrice ?? 0m) * closing, item.StockAmt, item.SalesAmt);
        }).ToList();

        if (detail)
        {
            return [.. itemRows.Where(r => !r.IsEmpty()).OrderBy(r => r.ItemCd, StringComparer.Ordinal)];
        }
        return
        [
            .. itemRows.GroupBy(r => r.ItemClass ?? string.Empty)
                .Select(g => new InventoryStatementRow(
                    g.First().ItemClass, null, null, null, g.Sum(r => r.CarryOverQty), g.Sum(r => r.PurchaseQty), g.Sum(r => r.SalesQty),
                    g.Sum(r => r.DiffQty), g.Sum(r => r.OnhandQty), g.Sum(r => r.FobAmt), g.Sum(r => r.StockAmt), g.Sum(r => r.SalesAmt)))
                .Where(r => !r.IsEmpty())
                .OrderBy(r => r.ItemClass ?? string.Empty, StringComparer.Ordinal),
        ];
    }
}
