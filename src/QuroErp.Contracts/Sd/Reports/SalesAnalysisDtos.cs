namespace QuroErp.Contracts.Sd.Reports;

/// <summary>
/// Sales analysis routes: one route per view of the screen (SD-UC-011 to SD-UC-018, SD-UC-022), each also as PDF and XLSX.
/// </summary>
public static class SalesAnalysisRoutes
{
    public const string Customer = "api/sd/reports/sales-by-customer";

    public const string CustomerDetail = "api/sd/reports/sales-by-customer-detail";

    public const string Item = "api/sd/reports/sales-by-item";

    public const string Item2 = "api/sd/reports/sales-by-item-2";

    public const string ItemCustomer = "api/sd/reports/sales-by-item-customer";

    public const string ItemDetail = "api/sd/reports/sales-by-item-detail";

    public const string Rep = "api/sd/reports/sales-by-rep";

    public const string RepDetail = "api/sd/reports/sales-by-rep-detail";

    public const string Class = "api/sd/reports/sales-by-class";

    public const string PdfSuffix = ".pdf";

    public const string XlsxSuffix = ".xlsx";

    /// <summary>Every view route, in the order of the screen's view list.</summary>
    public static IReadOnlyList<string> All { get; } = [Customer, CustomerDetail, Item, Item2, ItemCustomer, ItemDetail, Rep, RepDetail, Class];
}

/// <summary>
/// Sales analysis conditions; each view reads the ones it uses (SD-BR-951 to SD-BR-959, SD-BR-965). FromDt and ToDt are the
/// document date period: without them the view's default in the company time zone (today; 7 days ago for the item views; 120 days
/// ago for the details). Year is the item class view's year (this year by default). CName is the start of the customer name.
/// CustomerIds are the customers of the customer detail (one or more). ItemType, ItemClass and ValidFlag (Y or N, anything else
/// every item) limit the items; ItemCd is the start of the item code; ItemId is the item of the item detail.
/// </summary>
public sealed class SalesAnalysisQuery
{
    public DateOnly? FromDt { get; init; }

    public DateOnly? ToDt { get; init; }

    public int? Year { get; init; }

    public string? CName { get; init; }

    public IReadOnlyList<long>? CustomerIds { get; init; }

    public string? ItemType { get; init; }

    public string? ItemClass { get; init; }

    public string? ValidFlag { get; init; }

    public string? ItemCd { get; init; }

    public long? ItemId { get; init; }
}

/// <summary>
/// SD-BR-952: a customer and document type (IV invoice, CM Credit Memo), the net supply amount in the base currency (SD-BR-981)
/// and the customer's sales rep.
/// </summary>
public sealed record SalesByCustomerRowDto(long CustomerId, string CName, string Type, decimal Amount, string? Rep);

/// <summary>SD-BR-953: a document of a customer, its amount and the customer's running total, in the base currency.</summary>
public sealed record SalesByCustomerDetailRowDto(
    long SalesInvoiceId, long CustomerId, string CName, DateOnly DnDt, string DnNo, string Type, decimal Amount, decimal RunningAmt);

/// <summary>
/// SD-BR-956: an item class (null: items without a class) with the order qty and amount, the net sales qty and amount and the
/// difference (order − net sales).
/// </summary>
public sealed record SalesByItemRowDto(
    string? ItemClass, decimal SoQty, decimal SoAmt, decimal SalesQty, decimal SalesAmt, decimal DiffQty, decimal DiffAmt);

/// <summary>SD-BR-957: an item with its not-in-use mark, current stock and net sales qty and amount.</summary>
public sealed record SalesByItem2RowDto(
    long ItemId, string? ItemClass, bool Inactive, string ItemCd, string? ItemName, decimal OnhandQty, decimal SalesQty, decimal SalesAmt);

/// <summary>SD-BR-958: a sales line with its item and customer.</summary>
public sealed record SalesByItemCustomerRowDto(
    long SalesInvoiceLineId, string? ItemClass, string? ItemCd, string? ItemName, decimal Qty, decimal Amount, string CName, DateOnly DnDt,
    string DnNo);

/// <summary>SD-BR-959: a sales line of one item. Price is in the document currency (CurrencyCode); Amount in the base currency.</summary>
public sealed record SalesByItemDetailRowDto(
    long SalesInvoiceLineId, string? ItemClass, string? ItemCd, DateOnly DnDt, string DnNo, string CName, decimal Qty, decimal Price,
    string CurrencyCode, decimal Amount);

/// <summary>SD-BR-954: a sales rep (null: invoices without a sales rep) and the net amount.</summary>
public sealed record SalesByRepRowDto(string? Rep, decimal Amount);

/// <summary>SD-BR-955: a document of a sales rep, or the sales rep's subtotal (Subtotal true, no document).</summary>
public sealed record SalesByRepDetailRowDto(
    string? Rep, string? CName, long? SalesInvoiceId, string? DnNo, DateOnly? DnDt, decimal Amount, bool Subtotal);

/// <summary>
/// SD-BR-965: an item class with the sales and credit (positive) of each month, January first (12 each), and the year's totals.
/// TotalActual = TotalSales − TotalCredit.
/// </summary>
public sealed record SalesByClassRowDto(
    string? ItemClass, decimal TotalSales, decimal TotalCredit, decimal TotalActual, IReadOnlyList<decimal> Sales, IReadOnlyList<decimal> Credit);
