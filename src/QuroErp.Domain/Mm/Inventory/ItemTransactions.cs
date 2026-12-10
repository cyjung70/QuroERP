namespace QuroErp.Domain.Mm.Inventory;

/// <summary>The document types of the item transaction report (MM-BR-819), in the order a day shows them.</summary>
public static class ItemTransactionTypes
{
    public const string PurchaseOrder = "PO";
    public const string GoodsReceipt = "GR";
    public const string UnplannedReceipt = "UR";
    public const string StockTransfer = "TR";
    public const string SalesOrder = "SO";
    public const string Shipment = "SH";
    public const string SalesInvoice = "IV";
    public const string CreditMemo = "CM";
    public const string StockCount = "CT";

    /// <summary>The nine types.</summary>
    public static IReadOnlyList<string> All { get; } =
        [PurchaseOrder, GoodsReceipt, UnplannedReceipt, StockTransfer, SalesOrder, Shipment, SalesInvoice, CreditMemo, StockCount];
}

/// <summary>
/// A document line of the item as stored: Qty is the stored quantity (a Credit Memo's is negative, SD-BR-201; a stock count's is
/// the difference), Amount the stored line amount. A shipment line has no amount: Amount is null and Price and DcRate give it
/// (SD-BR-005). A stock transfer line comes twice: Outbound for the sending warehouse, not Outbound for the receiving one.
/// CurrencyCode is null for a document in the base currency only (receipts without currency, transfers, counts).
/// </summary>
public sealed record ItemTransactionLine(
    string Type, long DocId, string? DocNo, DateOnly DocDt, string? PartnerName, string? WarehouseCode, string? CurrencyCode,
    decimal Qty, decimal? Amount, bool Outbound = false, decimal Price = 0m, decimal DcRate = 0m);

/// <summary>A report row: one document (one side of a transfer) with the item's quantity in stock direction and its amount.</summary>
public sealed record ItemTransaction(
    string Type, long DocId, string? DocNo, DateOnly DocDt, string? PartnerName, string? WarehouseCode, string? CurrencyCode,
    decimal Qty, decimal Amount);

/// <summary>The period of the report: both days included (MM-UC-025-T08).</summary>
public sealed record ItemTransactionPeriod(DateOnly From, DateOnly To);

/// <summary>Item transaction report (MM-UC-025, MM-BR-819). Read only.</summary>
public static class ItemTransactionRules
{
    /// <summary>MM-BR-819: the default period is the last 120 days up to today.</summary>
    public const int DefaultDays = 120;

    /// <summary>The given days, or the default: from = to − 120 days, to = today.</summary>
    public static ItemTransactionPeriod PeriodOf(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var end = to ?? today;
        return new ItemTransactionPeriod(from ?? end.AddDays(-DefaultDays), end);
    }

    /// <summary>
    /// MM-BR-819: one row per document (per side of a transfer) with the sum of the item's lines, newest day first. Quantity is in
    /// stock direction: receipts, unplanned receipts and Credit Memos +, shipments and invoices −, orders +, a transfer − on the
    /// sending warehouse and + on the receiving one, a count its difference. Amount is the document amount, positive. A day's rows
    /// go by type (<see cref="ItemTransactionTypes.All"/>), then number, the sending side of a transfer first.
    /// </summary>
    public static IReadOnlyList<ItemTransaction> Build(IEnumerable<ItemTransactionLine> lines) =>
        [
            .. lines
                .GroupBy(l => (l.Type, l.DocId, l.Outbound))
                .Select(g =>
                {
                    var first = g.First();
                    return new ItemTransaction(
                        first.Type, first.DocId, first.DocNo, first.DocDt, first.PartnerName, first.WarehouseCode, first.CurrencyCode,
                        g.Sum(l => SignedQty(l)), Math.Abs(g.Sum(AmountOf)));
                })
                .OrderByDescending(r => r.DocDt)
                .ThenBy(r => Order(r.Type))
                .ThenByDescending(r => r.DocNo, StringComparer.Ordinal)
                .ThenBy(r => r.Qty)
                .ThenBy(r => r.DocId),
        ];

    /// <summary>MM-BR-819: the stored quantity in stock direction.</summary>
    public static decimal SignedQty(ItemTransactionLine line) => line.Type switch
    {
        ItemTransactionTypes.Shipment or ItemTransactionTypes.SalesInvoice => -line.Qty,
        // Stored negative (SD-BR-201): a Credit Memo returns stock to the books, so +
        ItemTransactionTypes.CreditMemo => Math.Abs(line.Qty),
        ItemTransactionTypes.StockTransfer => line.Outbound ? -Math.Abs(line.Qty) : Math.Abs(line.Qty),
        _ => line.Qty,
    };

    // A shipment line amount is qty × price × (1 + discount rate / 100), the order line's formula (SD-BR-005), not rounded here
    private static decimal AmountOf(ItemTransactionLine line) =>
        line.Amount ?? line.Qty * line.Price * (1m + line.DcRate / 100m);

    private static int Order(string type)
    {
        var index = ItemTransactionTypes.All.ToList().IndexOf(type);
        return index < 0 ? int.MaxValue : index;
    }
}
