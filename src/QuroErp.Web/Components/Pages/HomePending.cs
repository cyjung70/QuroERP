using QuroErp.Contracts.Common.Home;

namespace QuroErp.Web.Components.Pages;

/// <summary>One cell of the home's waiting-for-confirmation area (app-shell.md 8.1): the drafts of one business and its review grid.</summary>
/// <param name="Id">The test id suffix, e.g. <c>sales-order</c>: the cell is <c>home-pending-{Id}</c>.</param>
/// <param name="Path">The review grid the count opens (review-grid.md 1).</param>
/// <param name="ResourceKey">The cell's name.</param>
/// <param name="Count">The number of drafts.</param>
public sealed record HomePendingCell(string Id, string Path, string ResourceKey, int Count)
{
    public string TestId => $"home-pending-{Id}";
}

/// <summary>The cells of the waiting-for-confirmation area in their fixed order (app-shell.md 8.1).</summary>
public static class HomePending
{
    /// <summary>
    /// The cells to show: a count the summary leaves null (the document screen's menu is not assigned to the user) has no cell.
    /// An empty list hides the whole area.
    /// </summary>
    public static IReadOnlyList<HomePendingCell> Cells(HomePendingConfirmDto? pending)
    {
        if (pending is null)
        {
            return [];
        }
        var cells = new List<HomePendingCell>(4);
        Add(cells, "sales-order", "/sd/sales-order-review", "Home.Pending.SalesOrder", pending.SalesOrders);
        Add(cells, "shipment", "/sd/shipment-review", "Home.Pending.Shipment", pending.Shipments);
        Add(cells, "goods-receipt", "/mm/goods-receipt-review", "Home.Pending.GoodsReceipt", pending.GoodsReceipts);
        Add(cells, "supplier-invoice", "/mm/supplier-invoice-review", "Home.Pending.SupplierInvoice", pending.SupplierInvoices);
        return cells;
    }

    private static void Add(List<HomePendingCell> cells, string id, string path, string resourceKey, int? count)
    {
        if (count is { } value)
        {
            cells.Add(new HomePendingCell(id, path, resourceKey, value));
        }
    }
}
