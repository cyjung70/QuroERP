using System.Text.Json.Serialization;

namespace QuroErp.Contracts.Common.Home;

public static class HomeRoutes
{
    /// <summary>GET: the home KPI cards and step counts (app-shell.md 7.1). Every signed-in user may call it.</summary>
    public const string Summary = "api/home/summary";
}

/// <summary>
/// The home summary (app-shell.md 7.1), computed on every request. A value is null when the screen it belongs to is not
/// assigned to the caller's role; the home then hides that card or badge. Amounts are in the base currency, rounded to its decimals.
/// </summary>
/// <param name="PeriodFrom">The first day of this month in the company time zone.</param>
/// <param name="PeriodTo">Today in the company time zone.</param>
/// <param name="SalesOrderBaseAmt">Base currency total of the sales orders dated in the period (/sd/sales-order).</param>
/// <param name="OpenSalesOrders">Open sales orders by status (/sd/sales-order).</param>
/// <param name="NegativeStock">Item and warehouse pairs whose on-hand quantity is below zero (/mm/report-item-list).</param>
/// <param name="ApOpenInvoices">Supplier invoices waiting for payment (/mm/supplier-invoice).</param>
/// <param name="Steps">Documents waiting at each process step (confirmed documents only, BC-BR-602).</param>
/// <param name="PendingConfirm">Draft documents waiting for confirmation (app-shell.md 8.1, BC-BR-611).</param>
public sealed record HomeSummaryDto(
    string BaseCurrencyCode,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    decimal? SalesOrderBaseAmt,
    HomeOpenSalesOrdersDto? OpenSalesOrders,
    int? NegativeStock,
    HomeApOpenInvoicesDto? ApOpenInvoices,
    HomeStepCountsDto Steps,
    HomePendingConfirmDto PendingConfirm);

/// <summary>
/// Draft (confirm status DR) documents per business (app-shell.md 8.1, BC-BR-611), each null when the document's screen menu is
/// not assigned to the caller's role; the home then hides that cell.
/// </summary>
/// <param name="SalesOrders">Draft sales orders (/sd/sales-order).</param>
/// <param name="Shipments">Draft shipments (/sd/shipment).</param>
/// <param name="GoodsReceipts">Draft goods receipts (/mm/goods-receipt).</param>
/// <param name="SupplierInvoices">Draft supplier invoices and debit memos (/mm/supplier-invoice).</param>
public sealed record HomePendingConfirmDto(int? SalesOrders, int? Shipments, int? GoodsReceipts, int? SupplierInvoices);

/// <summary>Open sales orders by status: SO entered, RE shipping in progress.</summary>
public sealed record HomeOpenSalesOrdersDto([property: JsonPropertyName("SO")] int So, [property: JsonPropertyName("RE")] int Re);

/// <summary>Supplier invoices with status OP or PA: how many, and their balance in the base currency.</summary>
public sealed record HomeApOpenInvoicesDto(int Count, decimal BaseAmt);

/// <summary>
/// Documents waiting at each process step (app-shell.md 7.2), each null without the step's screen. The sales order step has no
/// count.
/// </summary>
/// <param name="PurchaseOrder">Draft (DR) purchase orders waiting for approval.</param>
/// <param name="GoodsReceipt">Approved or partly received (PO, RE) purchase orders.</param>
/// <param name="SupplierInvoice">Goods receipts with a line that still has a quantity to match.</param>
/// <param name="ApPayment">Supplier invoices with status OP or PA.</param>
/// <param name="Shipment">Sales orders with status SO or RE.</param>
/// <param name="SalesInvoice">Shipments with a quantity still to bill.</param>
/// <param name="ArReceipt">Sales invoices with status OP or PA.</param>
public sealed record HomeStepCountsDto(
    int? PurchaseOrder,
    int? GoodsReceipt,
    int? SupplierInvoice,
    int? ApPayment,
    int? Shipment,
    int? SalesInvoice,
    int? ArReceipt);
