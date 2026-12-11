using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Domain.Mm.GoodsReceipts;

/// <summary>A line of the chosen goods receipt with an item, as stored: what the back order list reads (MM-BR-151).</summary>
public sealed record BackOrderReceiptLine(long ItemId, string? ItemCd, string? ItemName, string? ItemType, decimal GrQty);

/// <summary>
/// A sales order line of one of the receipt's items, as stored (MM-BR-151). ShipQty is the line's shipped qty total (SD-BR-012).
/// </summary>
public sealed record BackOrderOrderLine(
    long ItemId, long CustomerId, string CustomerName, long SalesOrderId, string SoNo, DateOnly? SoDt, string? Status, decimal SoQty,
    decimal ShipQty);

/// <summary>
/// One order waiting for a received item: the item with its received qty, the customer and order, and the qty still to ship of
/// the order's lines of that item (MM-BR-151). SalesOrderPath opens the order screen (MM-BR-152).
/// </summary>
public sealed record BackOrderRow(
    long ItemId, string? ItemCd, string? ItemName, decimal GrQty, long CustomerId, string CustomerName, long SalesOrderId, string SoNo,
    DateOnly? SoDt, decimal BoQty, string SalesOrderPath);

/// <summary>Back order list of a goods receipt (MM-BR-151, MM-BR-152).</summary>
public static class BackOrderList
{
    /// <summary>The address of the sales order screen (app-shell.md 3.3: a document number in the address opens it).</summary>
    public const string SalesOrderScreen = "/sd/sales-order";

    /// <summary>The goods receipt number condition is empty. Arg: the condition name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>The goods receipt number as entered: trimmed and in upper case, or null when empty (MM-UC-007 condition).</summary>
    public static string? NormalizeGrNo(string? grNo) => string.IsNullOrWhiteSpace(grNo) ? null : grNo.Trim().ToUpperInvariant();

    /// <summary>
    /// MM-BR-151: for each Inventory item of the receipt's lines, the orders not CL whose lines of that item have a remaining qty
    /// (order qty − shipped qty) total above 0, one row per item, customer and order. The received qty is the item's total on the
    /// receipt. Rows are by item code, customer name and order number, so an item's rows sit together.
    /// </summary>
    public static IReadOnlyList<BackOrderRow> Build(IEnumerable<BackOrderReceiptLine> receiptLines, IEnumerable<BackOrderOrderLine> orderLines)
    {
        var items = receiptLines
            .Where(l => l.ItemType == ItemStock.Inventory)
            .GroupBy(l => l.ItemId)
            .ToDictionary(g => g.Key, g => (g.First().ItemCd, g.First().ItemName, GrQty: g.Sum(l => l.GrQty)));

        return [.. orderLines
            .Where(l => items.ContainsKey(l.ItemId) && l.Status != SalesOrderStatus.Closed)
            .GroupBy(l => (l.ItemId, l.SalesOrderId))
            .Select(g => (Line: g.First(), BoQty: g.Sum(l => l.SoQty - l.ShipQty)))
            .Where(x => x.BoQty > 0)
            .Select(x =>
            {
                var l = x.Line;
                var item = items[l.ItemId];
                return new BackOrderRow(
                    l.ItemId, item.ItemCd, item.ItemName, item.GrQty, l.CustomerId, l.CustomerName, l.SalesOrderId, l.SoNo, l.SoDt, x.BoQty,
                    SalesOrderPath(l.SoNo));
            })
            .OrderBy(r => r.ItemCd, StringComparer.Ordinal)
            .ThenBy(r => r.ItemId)
            .ThenBy(r => r.CustomerName, StringComparer.Ordinal)
            .ThenBy(r => r.CustomerId)
            .ThenBy(r => r.SoNo, StringComparer.Ordinal)
            .ThenBy(r => r.SalesOrderId)];
    }

    /// <summary>MM-BR-152: the address that opens the order on the sales order screen.</summary>
    public static string SalesOrderPath(string soNo) => $"{SalesOrderScreen}/{Uri.EscapeDataString(soNo)}";
}
