using QuroErp.Domain.Common;

namespace QuroErp.Domain.Mm.PurchaseSimulations;

/// <summary>An item the simulation can order: bc_item with its reorder point and on-hand quantity of all warehouses (MM-BR-501, 506).</summary>
public sealed record SimulationItem(long ItemId, string ItemCd, string? ItemName, string? ItemClass, decimal ReorderPoint, decimal OnhandQty);

/// <summary>A sales invoice line quantity: invoice date, type (IV, CM), status (VO is void) and dn_qty (MM-BR-502).</summary>
public sealed record SimulationSale(long ItemId, DateOnly DnDt, string? Type, string? Status, decimal DnQty);

/// <summary>
/// An order line that is not closed: a sales order line (ordered so_qty, done ship_qty, MM-BR-503) or a purchase order line
/// (ordered po_qty, done received quantity, MM-BR-504).
/// </summary>
public sealed record SimulationOpenLine(long ItemId, decimal OrderedQty, decimal DoneQty);

/// <summary>
/// One row of the source list (MM-BR-502~506). SalesTotalQty = M2 + M1 + M0. OffsetRopQty is the base quantity (MM-BR-505),
/// AvailableQty = OnhandQty + OpenPoQty − OpenSoQty, DiffQty = OffsetRopQty − AvailableQty and
/// EstimatedPoQty = max(0, ceil(DiffQty)) (MM-BR-506).
/// </summary>
public sealed record SimulationSource(
    long ItemId, string ItemCd, string? ItemName, string? ItemClass, decimal M2Qty, decimal M1Qty, decimal M0Qty, decimal SalesTotalQty,
    decimal OpenSoQty, decimal OpenPoQty, decimal RopQty, decimal OffsetRopQty, decimal OnhandQty, decimal AvailableQty, decimal DiffQty,
    decimal EstimatedPoQty);

/// <summary>A line to order: the item and the quantity the user keeps or changes (MM-BR-507).</summary>
public sealed record SimulationOrderLine(long ItemId, decimal OrderQty);

/// <summary>The first day of each sales month and today, the last day counted (MM-BR-502).</summary>
public sealed record SalesMonths(DateOnly M2From, DateOnly M1From, DateOnly M0From, DateOnly Today);

/// <summary>
/// Purchase simulation rules (MM-UC-002, docs/business-rules/MM/purchase-simulation.md): the source list calculation, the
/// order and save checks and the export filter. The purchase order itself follows PoEntryRules (MM-BR-011~017).
/// </summary>
public static class PurchaseSimulationRules
{
    /// <summary>An order quantity is 0 or less (MM-BR-507). Arg: line number (1-based).</summary>
    public const string OrderQtyCode = "MM-E-507";

    /// <summary>No vendor or no line is chosen (MM-BR-508). Arg: field name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>Item types the simulation never orders: no stock of their own to replenish, or assembled (MM-BR-501).</summary>
    public static IReadOnlyList<string> ExcludedItemTypes { get; } = ["SERVICE", "KIT", "SET"];

    /// <summary>Item validity filters: Y in use (default), N not in use, ALL both (code DISPLAY_OPTIONS).</summary>
    public const string ValidFlagAll = "ALL";

    private const string CreditMemoType = "CM";
    private const string VoidStatus = "VO";

    /// <summary>The target of the simulation: a stock item (not Service, Kit or Set) with a reorder point above 0 (MM-BR-501).</summary>
    public static bool IsTarget(string? itemType, decimal? reorderPoint) =>
        itemType is not null && !ExcludedItemTypes.Contains(itemType) && reorderPoint > 0;

    /// <summary>The DISPLAY_OPTIONS value as a filter: null for ALL, else Y or N (default Y).</summary>
    public static string? ValidFlagFilter(string? validFlag)
    {
        var value = string.IsNullOrWhiteSpace(validFlag) ? "Y" : validFlag.Trim().ToUpperInvariant();
        return value == ValidFlagAll ? null : value;
    }

    /// <summary>The months before last, last and this month up to today, in the company time zone (MM-BR-502).</summary>
    public static SalesMonths MonthsOf(DateOnly today)
    {
        var m0 = new DateOnly(today.Year, today.Month, 1);
        return new SalesMonths(m0.AddMonths(-2), m0.AddMonths(-1), m0, today);
    }

    /// <summary>A sales line quantity as it counts in the sales figures: credit memos subtract, void counts 0 (MM-BR-502).</summary>
    public static decimal SalesQty(SimulationSale sale) =>
        sale.Status == VoidStatus ? 0m : sale.Type == CreditMemoType ? -Math.Abs(sale.DnQty) : sale.DnQty;

    /// <summary>The quantity still open on a line: max(0, ordered − done) (MM-BR-503, MM-BR-504).</summary>
    public static decimal OpenQty(SimulationOpenLine line) => Math.Max(0m, line.OrderedQty - line.DoneQty);

    /// <summary>Base quantity = ceil(reorder point × (1 + offset / 100)); offset is a percentage, 0 by default (MM-BR-505).</summary>
    public static decimal OffsetRop(decimal reorderPoint, decimal offset) => Math.Ceiling(reorderPoint * (1m + offset / 100m));

    /// <summary>Recommended order = max(0, ceil(base − (on hand + open PO − open SO))) (MM-BR-506).</summary>
    public static decimal EstimatedPoQty(decimal offsetRop, decimal onhandQty, decimal openPoQty, decimal openSoQty) =>
        Math.Max(0m, Math.Ceiling(offsetRop - (onhandQty + openPoQty - openSoQty)));

    /// <summary>
    /// The source list: one row per item, in the order of <paramref name="items"/>. Sales outside the three months or after
    /// today are not counted.
    /// </summary>
    public static IReadOnlyList<SimulationSource> Calculate(
        IReadOnlyList<SimulationItem> items, IReadOnlyList<SimulationSale> sales, IReadOnlyList<SimulationOpenLine> salesOrderLines,
        IReadOnlyList<SimulationOpenLine> purchaseOrderLines, decimal offset, DateOnly today)
    {
        var months = MonthsOf(today);
        var salesByItem = sales.Where(s => s.DnDt >= months.M2From && s.DnDt <= months.Today).ToLookup(s => s.ItemId);
        var openSo = salesOrderLines.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(OpenQty));
        var openPo = purchaseOrderLines.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(OpenQty));
        return [.. items.Select(item =>
        {
            var itemSales = salesByItem[item.ItemId].ToList();
            var m2 = itemSales.Where(s => s.DnDt < months.M1From).Sum(SalesQty);
            var m1 = itemSales.Where(s => s.DnDt >= months.M1From && s.DnDt < months.M0From).Sum(SalesQty);
            var m0 = itemSales.Where(s => s.DnDt >= months.M0From).Sum(SalesQty);
            var so = openSo.GetValueOrDefault(item.ItemId);
            var po = openPo.GetValueOrDefault(item.ItemId);
            var baseQty = OffsetRop(item.ReorderPoint, offset);
            var available = item.OnhandQty + po - so;
            return new SimulationSource(
                item.ItemId, item.ItemCd, item.ItemName, item.ItemClass, m2, m1, m0, m2 + m1 + m0, so, po, item.ReorderPoint, baseQty,
                item.OnhandQty, available, baseQty - available, EstimatedPoQty(baseQty, item.OnhandQty, po, so));
        })];
    }

    /// <summary>The rows the export holds: recommended quantity above 0 (MM-BR-509).</summary>
    public static IReadOnlyList<SimulationSource> ExportRows(IReadOnlyList<SimulationSource> rows) => [.. rows.Where(r => r.EstimatedPoQty > 0)];

    /// <summary>
    /// A purchase order needs a vendor and at least one line, and every line a quantity above 0 (MM-BR-507, MM-BR-508,
    /// MM-BR-513). Nothing is created when a check fails.
    /// </summary>
    /// <exception cref="DomainException">Common-E-005 (VendorId or Lines); MM-E-507 with the line number.</exception>
    public static void EnsureOrderable(long? vendorId, IReadOnlyList<SimulationOrderLine> lines)
    {
        if (vendorId is not > 0)
        {
            throw new DomainException(RequiredCode, "VendorId");
        }
        if (lines.Count == 0)
        {
            throw new DomainException(RequiredCode, "Lines");
        }
        foreach (var (line, seq) in lines.Select((l, i) => (l, i + 1)))
        {
            if (line.OrderQty <= 0)
            {
                throw new DomainException(OrderQtyCode, seq);
            }
        }
    }

    /// <summary>
    /// A simulation to save keeps at least one line; an order quantity may be 0 (not ordered) but not negative (MM-BR-510, 512).
    /// </summary>
    /// <exception cref="DomainException">Common-E-005 (Lines) when <paramref name="requireLines"/> and there is none; MM-E-507 with the line number.</exception>
    public static void EnsureSavable(IReadOnlyList<decimal> orderQtys, bool requireLines)
    {
        if (requireLines && orderQtys.Count == 0)
        {
            throw new DomainException(RequiredCode, "Lines");
        }
        foreach (var (qty, seq) in orderQtys.Select((q, i) => (q, i + 1)))
        {
            if (qty < 0)
            {
                throw new DomainException(OrderQtyCode, seq);
            }
        }
    }
}
