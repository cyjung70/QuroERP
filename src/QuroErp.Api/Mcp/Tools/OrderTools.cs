using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Localization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Mm.PurchaseOrders;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mcp.Tools;

/// <summary>
/// Order progress tools <c>sales_order_status</c> and <c>purchase_order_status</c> (TASK-CORE-144, mcp-server.md 3장): an order
/// number, or a partner code and period, through the REST order list, then each order through the one-order API. Prices and
/// amounts come only when the caller has the order screen: without it the tool answers the error Common-E-007 and no data, so a
/// sales role never gets purchase prices (BC-BR-693). Another company's number or code is an empty result, never an error.
/// </summary>
[McpServerToolType]
public static class OrderTools
{
    public const string SalesOrderStatusTool = "sales_order_status";
    public const string PurchaseOrderStatusTool = "purchase_order_status";

    [McpServerTool(Name = SalesOrderStatusTool, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Progress of sales orders: by sales order number, or by customer code and order date period. Returns order number, "
        + "customer, status and per line the ordered, shipped and billed quantities with what is left, price and amount. Newest first.")]
    public static async Task<CallToolResult> SalesOrderStatusAsync(
        IQuroRestClient rest,
        McpRowLimit rowLimit,
        IStringLocalizer<ApiResource> localizer,
        [Description("Sales order number (exact). When given, the other conditions are not used.")] string? soNo = null,
        [Description("Customer code, which is the customer name (exact). Empty: every customer.")] string? customerCode = null,
        [Description("First order date (yyyy-MM-dd). Empty: no lower bound.")] DateOnly? fromDate = null,
        [Description("Last order date (yyyy-MM-dd). Empty: no upper bound.")] DateOnly? toDate = null,
        [Description("Most orders to return. Default 50, at most 200.")] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var query = await ListQueryAsync(
            rest, localizer, ScreenPaths.SalesOrder, PartnerTools.Customer, "soNo", "customerId", soNo, customerCode, fromDate, toDate,
            cancellationToken);
        if (query.Error is { } queryError)
        {
            return McpToolResults.Error(queryError);
        }
        if (query.Path is not { } path)
        {
            return McpToolResults.Ok(new McpListResult<McpSalesOrderStatus>([], false, 0));
        }

        var list = await rest.GetAsync<List<SalesOrderSummaryDto>>(path, cancellationToken);
        if (list.Error is { } listError)
        {
            return McpToolResults.Error(listError);
        }
        var rows = list.Value ?? [];
        return await ReadOrdersAsync<SalesOrderSummaryDto, SalesOrderDto, McpSalesOrderStatus>(
            rest, rowLimit, limit, rows, query.Number, s => s.SoNo, s => s.Id, SalesOrderRoutes.Base, SalesOrderRoutes.MaxListSize,
            McpSalesOrderStatus.From, cancellationToken);
    }

    [McpServerTool(Name = PurchaseOrderStatusTool, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Progress of purchase orders: by purchase order number, or by vendor code and order date period. Returns order number, "
        + "vendor, status and per line the ordered, received and invoiced quantities with what is left, price and amount. Newest first.")]
    public static async Task<CallToolResult> PurchaseOrderStatusAsync(
        IQuroRestClient rest,
        McpRowLimit rowLimit,
        IStringLocalizer<ApiResource> localizer,
        [Description("Purchase order number (exact). When given, the other conditions are not used.")] string? poNo = null,
        [Description("Vendor code, which is the vendor name (exact). Empty: every vendor.")] string? vendorCode = null,
        [Description("First order date (yyyy-MM-dd). Empty: no lower bound.")] DateOnly? fromDate = null,
        [Description("Last order date (yyyy-MM-dd). Empty: no upper bound.")] DateOnly? toDate = null,
        [Description("Most orders to return. Default 50, at most 200.")] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var query = await ListQueryAsync(
            rest, localizer, ScreenPaths.PurchaseOrder, PartnerTools.Vendor, "poNo", "vendorId", poNo, vendorCode, fromDate, toDate,
            cancellationToken);
        if (query.Error is { } queryError)
        {
            return McpToolResults.Error(queryError);
        }
        if (query.Path is not { } path)
        {
            return McpToolResults.Ok(new McpListResult<McpPurchaseOrderStatus>([], false, 0));
        }

        var list = await rest.GetAsync<List<PurchaseOrderSummaryDto>>(path, cancellationToken);
        if (list.Error is { } listError)
        {
            return McpToolResults.Error(listError);
        }
        var rows = list.Value ?? [];
        return await ReadOrdersAsync<PurchaseOrderSummaryDto, PurchaseOrderDto, McpPurchaseOrderStatus>(
            rest, rowLimit, limit, rows, query.Number, s => s.PoNo, s => s.Id, PurchaseOrderRoutes.Base, PurchaseOrderRoutes.MaxListSize,
            McpPurchaseOrderStatus.From, cancellationToken);
    }

    /// <summary>
    /// The order list path for the conditions, after the screen check. Path null: the partner code is not found (also another
    /// company's), so the result is empty without a list call. Number: the order number asked for, matched exactly afterwards.
    /// </summary>
    private static async Task<(string? Path, string? Number, McpToolError? Error)> ListQueryAsync(
        IQuroRestClient rest,
        IStringLocalizer localizer,
        string screenPath,
        string partnerRole,
        string numberParameter,
        string partnerParameter,
        string? number,
        string? partnerCode,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken cancellationToken)
    {
        // The order screen decides first, like the REST API's screen path policy: no screen, no data (BC-BR-693). This also keeps an
        // unknown partner code from answering an empty result to a caller without the screen
        var access = await rest.GetAsync<ScreenAccessResponse>("/" + AuthRoutes.ScreenAccessOf(screenPath), cancellationToken);
        if (access.Error is { } accessError)
        {
            return (null, null, accessError);
        }
        if (access.Value?.CanRead != true)
        {
            return (null, null, new McpToolError(ProblemCodes.Forbidden, localizer[ProblemCodes.Forbidden].Value));
        }

        var basePath = partnerRole == PartnerTools.Customer ? SalesOrderRoutes.Base : PurchaseOrderRoutes.Base;
        // Document numbers are upper case; the list matches the start of the number, the tool keeps the exact one
        var orderNo = number?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(orderNo))
        {
            return ($"/{basePath}?{numberParameter}={Uri.EscapeDataString(orderNo)}", orderNo, null);
        }

        var parameters = new List<string>();
        // Names are stored trimmed in upper case (SD-BR-302, MM-BR-852)
        var code = partnerCode?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(code))
        {
            var found = await PartnerTools.FindIdAsync(rest, partnerRole, code, cancellationToken);
            if (found.Error is { } findError)
            {
                return (null, null, findError);
            }
            if (found.Value is not { } partnerId)
            {
                return (null, null, null);
            }
            parameters.Add(string.Create(CultureInfo.InvariantCulture, $"{partnerParameter}={partnerId}"));
        }
        if (fromDate is { } from)
        {
            parameters.Add("fromDt=" + from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        if (toDate is { } to)
        {
            parameters.Add("toDt=" + to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        var path = $"/{basePath}";
        return (parameters.Count == 0 ? path : path + "?" + string.Join('&', parameters), null, null);
    }

    /// <summary>
    /// The first <c>limit</c> orders of the list (newest first) read one by one. An order gone since the list (404) is left out.
    /// Truncated when more orders matched, or when the list itself was cut at its maximum size; total only when it is known.
    /// </summary>
    private static async Task<CallToolResult> ReadOrdersAsync<TSummary, TOrder, TResult>(
        IQuroRestClient rest,
        McpRowLimit rowLimit,
        int? limit,
        IReadOnlyList<TSummary> rows,
        string? number,
        Func<TSummary, string> orderNo,
        Func<TSummary, long> id,
        string basePath,
        int maxListSize,
        Func<TOrder, TResult> map,
        CancellationToken cancellationToken)
    {
        var candidates = number is null
            ? rows
            : [.. rows.Where(r => string.Equals(orderNo(r), number, StringComparison.OrdinalIgnoreCase)).Take(1)];
        var listCut = number is null && rows.Count >= maxListSize;
        var take = rowLimit.Resolve(limit);

        var items = new List<TResult>();
        foreach (var summary in candidates.Take(take))
        {
            var order = await rest.GetAsync<TOrder>($"/{basePath}/{id(summary).ToString(CultureInfo.InvariantCulture)}", cancellationToken);
            if (order.Error is { } error)
            {
                return McpToolResults.Error(error);
            }
            if (order.Value is { } value)
            {
                items.Add(map(value));
            }
        }
        var truncated = candidates.Count > take || listCut;
        return McpToolResults.Ok(new McpListResult<TResult>(items, truncated, listCut ? null : candidates.Count));
    }
}

/// <summary>
/// One order in <c>sales_order_status</c>. CustomerCode is the customer name (the customer's business key). Status is S500 (SO
/// entered, RE shipping, CL closed); ConfirmStatus DR draft or CF confirmed (BC-BR-601). TotalAmt is the order total with tax.
/// </summary>
public sealed record McpSalesOrderStatus(
    string SoNo,
    DateOnly SoDt,
    string Status,
    string ConfirmStatus,
    string? CustomerCode,
    string? CustomerName,
    string CurrencyCode,
    decimal TotalAmt,
    IReadOnlyList<McpSalesOrderLineStatus> Lines)
{
    public static McpSalesOrderStatus From(SalesOrderDto o) => new(
        o.SoNo, o.SoDt, o.Status, o.ConfirmStatus, o.CustomerName, o.CustomerName, o.CurrencyCode, o.TotSoAmt,
        [.. o.Lines.Select(McpSalesOrderLineStatus.From)]);
}

/// <summary>
/// One sales order line: ordered, shipped (SD-BR-165) and billed (invoiced, SD-BR-108) quantities. OpenShipQty = OrderQty −
/// ShippedQty and OpenBillQty = OrderQty − BilledQty, never below 0. Price is the line's unit price, Amount its amount (SD-BR-005).
/// </summary>
public sealed record McpSalesOrderLineStatus(
    int Seq,
    string? ItemCode,
    string? ItemName,
    string? Unit,
    decimal OrderQty,
    decimal ShippedQty,
    decimal BilledQty,
    decimal OpenShipQty,
    decimal OpenBillQty,
    decimal Price,
    decimal Amount)
{
    public static McpSalesOrderLineStatus From(SalesOrderLineDto l) => new(
        l.Seq, l.ItemCd, l.ItemName, l.Unit, l.SoQty, l.ShipQty, l.DnQty, Math.Max(0, l.SoQty - l.ShipQty), Math.Max(0, l.SoQty - l.DnQty),
        l.SoPrc, l.SoAmt);
}

/// <summary>
/// One order in <c>purchase_order_status</c>. VendorCode is the vendor name (the vendor's business key). Status is the purchase
/// order status (MM-BR-019). TotalAmt is the order total with tax.
/// </summary>
public sealed record McpPurchaseOrderStatus(
    string PoNo,
    DateOnly PoDt,
    string Status,
    string? VendorCode,
    string? VendorName,
    string CurrencyCode,
    decimal TotalAmt,
    IReadOnlyList<McpPurchaseOrderLineStatus> Lines)
{
    public static McpPurchaseOrderStatus From(PurchaseOrderDto o) => new(
        o.PoNo, o.PoDt, o.Status, o.VendorName, o.VendorName, o.CurrencyCode, o.TotPoAmt, [.. o.Lines.Select(McpPurchaseOrderLineStatus.From)]);
}

/// <summary>
/// One purchase order line: ordered, received and invoiced (on supplier invoices) quantities. OpenReceiptQty = OrderQty −
/// ReceivedQty and OpenInvoiceQty = OrderQty − InvoicedQty, never below 0. Price is the unit price, Amount the line amount after
/// discount (MM-BR-015).
/// </summary>
public sealed record McpPurchaseOrderLineStatus(
    int Seq,
    string? ItemCode,
    string? ItemName,
    string? Unit,
    DateOnly? DueDt,
    decimal OrderQty,
    decimal ReceivedQty,
    decimal InvoicedQty,
    decimal OpenReceiptQty,
    decimal OpenInvoiceQty,
    decimal Price,
    decimal Amount)
{
    public static McpPurchaseOrderLineStatus From(PurchaseOrderLineDto l) => new(
        l.Seq, l.ItemCd, l.ItemName, l.Unit, l.DueDt, l.PoQty, l.ReceivedQty, l.InvoicedQty, Math.Max(0, l.PoQty - l.ReceivedQty),
        Math.Max(0, l.PoQty - l.InvoicedQty), l.PoPrc, l.PoAmt);
}
