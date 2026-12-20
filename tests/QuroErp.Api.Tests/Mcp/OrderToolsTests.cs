using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Api.Mcp;
using QuroErp.Api.Mcp.Tools;
using QuroErp.Application.Bc.Roles;
using QuroErp.Application.Common.DocumentConfirm;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Mm.Vendors;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Mm.PurchaseOrders;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Auth;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Api.Tests.Mcp;

/// <summary>
/// sales_order_status and purchase_order_status over /mcp (TASK-CORE-144, BC-UT-693): orders through their REST list and one-order
/// APIs with the caller's authentication, ordered, shipped, billed, received and invoiced quantities with what is left, the order
/// screen permission (Common-E-007 without data, so no purchase prices for a sales role) and company isolation (BC-BR-693).
/// </summary>
public sealed class OrderToolsTests : IDisposable
{
    private const string ProtocolVersion = "2025-06-18";

    /// <summary>Company of the JWT user (MAIN, role admin with every screen) and of the API key (role manager).</summary>
    private const long UserCompany = ApiFactory.CompanyId;
    private const long KeyCompany = ApiFactory.ApiKeyCompanyId;

    private readonly ApiFactory _factory = new();
    private readonly PartnerToolsTests.PartnerStore _partners = new();
    private readonly OrderStore _orders = new();
    private WebApplicationFactory<Program>? _host;

    public void Dispose()
    {
        _host?.Dispose();
        _factory.Dispose();
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task SalesOrder_PartlyShippedAndBilled_LinesWithWhatIsLeft()
    {
        var customer = _partners.AddCustomer(UserCompany, "ACME RETAIL");
        _orders.AddSalesOrder(UserCompany, "SO2612-0001", customer, "ACME RETAIL", new DateOnly(2026, 12, 1),
            (10m, 6m, 4m, 2.5m), (3m, 3m, 3m, 7m));

        var result = await CallToolAsync(await UserClientAsync(), OrderTools.SalesOrderStatusTool, new { soNo = " so2612-0001 " });

        result.GetProperty("truncated").GetBoolean().Should().BeFalse();
        var order = result.GetProperty("items").EnumerateArray().Single();
        order.GetProperty("soNo").GetString().Should().Be("SO2612-0001");
        order.GetProperty("customerCode").GetString().Should().Be("ACME RETAIL");
        order.GetProperty("status").GetString().Should().Be("RE");
        order.GetProperty("soDt").GetString().Should().Be("2026-12-01");
        order.GetProperty("totalAmt").GetDecimal().Should().Be(46m);
        var lines = order.GetProperty("lines").EnumerateArray().ToList();
        lines.Select(l => (
                l.GetProperty("orderQty").GetDecimal(), l.GetProperty("shippedQty").GetDecimal(), l.GetProperty("billedQty").GetDecimal(),
                l.GetProperty("openShipQty").GetDecimal(), l.GetProperty("openBillQty").GetDecimal()))
            .Should().Equal((10m, 6m, 4m, 4m, 6m), (3m, 3m, 3m, 0m, 0m));
        lines[0].GetProperty("price").GetDecimal().Should().Be(2.5m);
        lines[0].GetProperty("amount").GetDecimal().Should().Be(25m);
        lines[0].GetProperty("itemCode").GetString().Should().Be("ITEM1");
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-695")]
    public async Task SalesOrder_ByCustomerAndPeriod_NewestFirst_CutAtTheLimit()
    {
        var acme = _partners.AddCustomer(UserCompany, "ACME RETAIL");
        var beta = _partners.AddCustomer(UserCompany, "BETA SHOP");
        _orders.AddSalesOrder(UserCompany, "SO2611-0001", acme, "ACME RETAIL", new DateOnly(2026, 11, 20), (1m, 0m, 0m, 1m));
        _orders.AddSalesOrder(UserCompany, "SO2612-0001", acme, "ACME RETAIL", new DateOnly(2026, 12, 1), (1m, 0m, 0m, 1m));
        _orders.AddSalesOrder(UserCompany, "SO2612-0002", acme, "ACME RETAIL", new DateOnly(2026, 12, 2), (1m, 0m, 0m, 1m));
        _orders.AddSalesOrder(UserCompany, "SO2612-0003", acme, "ACME RETAIL", new DateOnly(2026, 12, 3), (1m, 0m, 0m, 1m));
        _orders.AddSalesOrder(UserCompany, "SO2612-0004", beta, "BETA SHOP", new DateOnly(2026, 12, 4), (1m, 0m, 0m, 1m));

        var result = await CallToolAsync(await UserClientAsync(), OrderTools.SalesOrderStatusTool,
            new { customerCode = "acme retail", fromDate = "2026-12-01", toDate = "2026-12-31", limit = 2 });

        result.GetProperty("items").EnumerateArray().Select(o => o.GetProperty("soNo").GetString())
            .Should().Equal("SO2612-0003", "SO2612-0002");
        result.GetProperty("truncated").GetBoolean().Should().BeTrue();
        result.GetProperty("total").GetInt32().Should().Be(3);
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task PurchaseOrder_PartlyReceived_LinesWithWhatIsLeft()
    {
        var vendor = _partners.AddVendor(UserCompany, "ACME SUPPLY");
        _orders.AddPurchaseOrder(UserCompany, "PO2612-0001", vendor, "ACME SUPPLY", new DateOnly(2026, 12, 1),
            (10m, 4m, 1m, 3m), (5m, 0m, 0m, 2m));

        var result = await CallToolAsync(await UserClientAsync(), OrderTools.PurchaseOrderStatusTool, new { vendorCode = "ACME SUPPLY" });

        var order = result.GetProperty("items").EnumerateArray().Single();
        order.GetProperty("poNo").GetString().Should().Be("PO2612-0001");
        order.GetProperty("vendorCode").GetString().Should().Be("ACME SUPPLY");
        order.GetProperty("status").GetString().Should().Be("PO");
        var lines = order.GetProperty("lines").EnumerateArray().ToList();
        lines.Select(l => (
                l.GetProperty("orderQty").GetDecimal(), l.GetProperty("receivedQty").GetDecimal(), l.GetProperty("invoicedQty").GetDecimal(),
                l.GetProperty("openReceiptQty").GetDecimal(), l.GetProperty("openInvoiceQty").GetDecimal()))
            .Should().Equal((10m, 4m, 1m, 6m, 9m), (5m, 0m, 0m, 5m, 5m));
        lines[0].GetProperty("price").GetDecimal().Should().Be(3m);
        lines[0].GetProperty("amount").GetDecimal().Should().Be(30m);
    }

    [Fact, Trait("Id", "BC-UT-693")]
    public async Task PurchaseOrderRest_OneOrder_LinesCarryTheInvoicedQuantity()
    {
        var vendor = _partners.AddVendor(UserCompany, "ACME SUPPLY");
        var id = _orders.AddPurchaseOrder(UserCompany, "PO2612-0001", vendor, "ACME SUPPLY", new DateOnly(2026, 12, 1), (10m, 4m, 1m, 3m));

        var order = await (await UserClientAsync()).GetFromJsonAsync<PurchaseOrderDto>($"{PurchaseOrderRoutes.Base}/{id}");

        order!.Lines.Single().ReceivedQty.Should().Be(4m);
        order.Lines.Single().InvoicedQty.Should().Be(1m);
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task SalesRole_SalesOrdersOnly_PurchaseOrderToolErrorWithoutPrices()
    {
        _factory.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.SalesOrder, false)));
        var customer = _partners.AddCustomer(KeyCompany, "ACME RETAIL");
        var vendor = _partners.AddVendor(KeyCompany, "ACME SUPPLY");
        _orders.AddSalesOrder(KeyCompany, "SO2612-0001", customer, "ACME RETAIL", new DateOnly(2026, 12, 1), (2m, 1m, 0m, 9.75m));
        _orders.AddPurchaseOrder(KeyCompany, "PO2612-0001", vendor, "ACME SUPPLY", new DateOnly(2026, 12, 1), (2m, 0m, 0m, 123.45m));
        var client = KeyClient();

        var sales = await CallToolAsync(client, OrderTools.SalesOrderStatusTool, new { soNo = "SO2612-0001" });
        var (byNumber, byNumberIsError) = await CallToolRawAsync(client, OrderTools.PurchaseOrderStatusTool, new { poNo = "PO2612-0001" });
        var (byVendor, byVendorIsError) = await CallToolRawAsync(client, OrderTools.PurchaseOrderStatusTool, new { vendorCode = "NO SUCH VENDOR" });

        sales.GetProperty("items")[0].GetProperty("lines")[0].GetProperty("price").GetDecimal().Should().Be(9.75m);
        foreach (var (result, isError) in new[] { (byNumber, byNumberIsError), (byVendor, byVendorIsError) })
        {
            isError.Should().BeTrue();
            result.GetProperty("code").GetString().Should().Be("Common-E-007");
            result.TryGetProperty("items", out _).Should().BeFalse();
            result.GetRawText().Should().NotContain("123.45").And.NotContain("PO2612");
        }
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task NoSalesOrderScreen_IsToolErrorCommonE007WithoutData()
    {
        var customer = _partners.AddCustomer(KeyCompany, "ACME RETAIL");
        _orders.AddSalesOrder(KeyCompany, "SO2612-0001", customer, "ACME RETAIL", new DateOnly(2026, 12, 1), (2m, 1m, 0m, 9.75m));

        var (result, isError) = await CallToolRawAsync(KeyClient(), OrderTools.SalesOrderStatusTool, new { soNo = "SO2612-0001" });

        isError.Should().BeTrue();
        result.GetProperty("code").GetString().Should().Be("Common-E-007");
        result.GetRawText().Should().NotContain("SO2612");
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task AnotherCompanysNumberOrCode_IsNotFound_NotAnError()
    {
        var secretCustomer = _partners.AddCustomer(UserCompany, "SECRET CUSTOMER");
        var secretVendor = _partners.AddVendor(UserCompany, "SECRET VENDOR");
        _orders.AddSalesOrder(UserCompany, "SO2612-0009", secretCustomer, "SECRET CUSTOMER", new DateOnly(2026, 12, 1), (1m, 0m, 0m, 5m));
        _orders.AddPurchaseOrder(UserCompany, "PO2612-0009", secretVendor, "SECRET VENDOR", new DateOnly(2026, 12, 1), (1m, 0m, 0m, 5m));
        _factory.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.SalesOrder, false)));
        _factory.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.PurchaseOrder, false)));
        var client = KeyClient();

        var results = new[]
        {
            await CallToolAsync(client, OrderTools.SalesOrderStatusTool, new { soNo = "SO2612-0009" }),
            await CallToolAsync(client, OrderTools.SalesOrderStatusTool, new { customerCode = "SECRET CUSTOMER" }),
            await CallToolAsync(client, OrderTools.PurchaseOrderStatusTool, new { poNo = "PO2612-0009" }),
            await CallToolAsync(client, OrderTools.PurchaseOrderStatusTool, new { vendorCode = "SECRET VENDOR" }),
            await CallToolAsync(client, OrderTools.PurchaseOrderStatusTool, new { }),
        };

        foreach (var result in results)
        {
            result.GetProperty("items").GetArrayLength().Should().Be(0);
            result.GetProperty("truncated").GetBoolean().Should().BeFalse();
        }
    }

    [Fact, Trait("Id", "BC-UT-691"), Trait("Rule", "BC-BR-691")]
    public async Task ToolsList_HasBothOrderToolsWithTheirArguments_ReadOnly()
    {
        var tools = (await RpcAsync(await UserClientAsync(), "tools/list", new { })).GetProperty("result").GetProperty("tools")
            .EnumerateArray().ToList();

        var sales = tools.Single(t => t.GetProperty("name").GetString() == OrderTools.SalesOrderStatusTool);
        var purchase = tools.Single(t => t.GetProperty("name").GetString() == OrderTools.PurchaseOrderStatusTool);
        sales.GetProperty("inputSchema").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo("soNo", "customerCode", "fromDate", "toDate", "limit");
        purchase.GetProperty("inputSchema").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo("poNo", "vendorCode", "fromDate", "toDate", "limit");
        sales.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean().Should().BeTrue();
        purchase.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean().Should().BeTrue();
    }

    private WebApplicationFactory<Program> Host()
    {
        if (_host is not null)
        {
            return _host;
        }
        var customers = DispatchProxy.Create<ICustomerRepository, PartnerToolsTests.CustomersProxy>();
        ((PartnerToolsTests.CustomersProxy)(object)customers).Store = _partners;
        var vendors = DispatchProxy.Create<IVendorRepository, PartnerToolsTests.VendorsProxy>();
        ((PartnerToolsTests.VendorsProxy)(object)vendors).Store = _partners;
        var salesOrders = DispatchProxy.Create<ISalesOrderRepository, SalesOrdersProxy>();
        ((SalesOrdersProxy)(object)salesOrders).Store = _orders;
        var purchaseOrders = DispatchProxy.Create<IPurchaseOrderRepository, PurchaseOrdersProxy>();
        ((PurchaseOrdersProxy)(object)purchaseOrders).Store = _orders;
        var confirmations = DispatchProxy.Create<IDocumentConfirmRepository, ConfirmationsProxy>();
        WebApplicationFactory<Program>? host = null;
        host = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Mcp:RestBaseUrl", "http://localhost");
            b.ConfigureTestServices(services =>
            {
                services.AddSingleton(customers);
                services.AddSingleton(vendors);
                services.AddSingleton(salesOrders);
                services.AddSingleton(purchaseOrders);
                services.AddSingleton(confirmations);
                // The tools' REST calls go to this in-memory host
                services.AddHttpClient(McpOptions.RestClientName).ConfigurePrimaryHttpMessageHandler(() => host!.Server.CreateHandler());
            });
        });
        return _host = host;
    }

    /// <summary>The API key caller: role manager in company 3, with only the screens a test grants.</summary>
    private HttpClient KeyClient()
    {
        var client = Host().CreateClient();
        client.DefaultRequestHeaders.Add(AuthRoutes.ApiKeyHeader, ApiFactory.ApiKey);
        return client;
    }

    /// <summary>The admin user (every screen) signed in on company MAIN.</summary>
    private async Task<HttpClient> UserClientAsync()
    {
        var client = Host().CreateClient();
        using var login = await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(ApiFactory.CompanyCode, ApiFactory.UserId, ApiFactory.Password));
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken);
        return client;
    }

    private static async Task<JsonElement> CallToolAsync(HttpClient client, string tool, object arguments)
    {
        var (result, isError) = await CallToolRawAsync(client, tool, arguments);
        isError.Should().BeFalse(result.GetRawText());
        return result;
    }

    /// <summary>The structured content of a tools/call and whether it is a tool error.</summary>
    private static async Task<(JsonElement Result, bool IsError)> CallToolRawAsync(HttpClient client, string tool, object arguments)
    {
        var result = (await RpcAsync(client, "tools/call", new { name = tool, arguments })).GetProperty("result");
        var isError = result.TryGetProperty("isError", out var flag) && flag.GetBoolean();
        return (result.GetProperty("structuredContent").Clone(), isError);
    }

    private static async Task<JsonElement> RpcAsync(HttpClient client, string method, object parameters)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, McpOptions.Path)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method, @params = parameters }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", ProtocolVersion);
        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        var json = response.Content.Headers.ContentType?.MediaType == "text/event-stream"
            ? body.Split('\n').Select(l => l.TrimEnd('\r')).Last(l => l.StartsWith("data:", StringComparison.Ordinal))["data:".Length..]
            : body;
        var root = JsonDocument.Parse(json).RootElement.Clone();
        root.TryGetProperty("error", out var error).Should().BeFalse(error.ToString());
        return root;
    }

    /// <summary>
    /// Sales and purchase orders kept per company: the REST APIs see only the caller's company, like the real repositories. A line is
    /// (qty, shipped or received, billed or invoiced, price); its amount is qty × price.
    /// </summary>
    public sealed class OrderStore
    {
        private static readonly DateTimeOffset Created = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        private readonly ConcurrentDictionary<long, (long CompanyId, SalesOrderRow Row, IReadOnlyList<SalesOrderLineRow> Lines)> _sales = new();
        private readonly ConcurrentDictionary<long, (long CompanyId, PurchaseOrderRow Row, IReadOnlyList<PurchaseOrderLineRow> Lines)> _purchases = new();
        private long _nextId = 1000;

        public long AddSalesOrder(
            long companyId, string soNo, long customerId, string customerName, DateOnly soDt, params (decimal Qty, decimal Shipped, decimal Billed, decimal Price)[] lines)
        {
            var id = Interlocked.Increment(ref _nextId);
            var rows = lines.Select((l, i) => new SalesOrderLineRow(
                id * 10 + i, i + 1, i + 1, $"ITEM{i + 1}", $"Item {i + 1}", l.Qty, l.Price, l.Qty * l.Price, null, 0, null, 1, l.Qty * l.Price, 0,
                l.Shipped, l.Billed, null, "EA")).ToList();
            var total = rows.Sum(r => r.SoAmt);
            var status = lines.Sum(l => l.Shipped) == 0 ? "SO" : "RE";
            var shipTo = new SalesOrderShipTo(null, null, null, null, null, null, null, null, null, null);
            _sales[id] = (companyId, new SalesOrderRow(
                id, soNo, status, customerId, customerName, soDt, soDt, soDt, "USD", 1, "SHIP_THEN_BILL", null, null, null, shipTo, null, null,
                total, 0, total, total, Created, Created, "test", "test"), rows);
            return id;
        }

        public long AddPurchaseOrder(
            long companyId, string poNo, long vendorId, string vendorName, DateOnly poDt, params (decimal Qty, decimal Received, decimal Invoiced, decimal Price)[] lines)
        {
            var id = Interlocked.Increment(ref _nextId);
            var rows = lines.Select((l, i) => new PurchaseOrderLineRow(
                id * 10 + i, i + 1, i + 1, $"ITEM{i + 1}", $"Item {i + 1}", l.Qty, l.Price, l.Qty * l.Price, 0, 0, l.Qty * l.Price, 1,
                l.Qty * l.Price, 0, poDt, null, l.Received, "EA", null, l.Invoiced)).ToList();
            var total = rows.Sum(r => r.PoAmt);
            _purchases[id] = (companyId, new PurchaseOrderRow(
                id, poNo, "PO", vendorId, vendorName, poDt, "USD", 1, null, poDt, null, null, null, null, total, 0, total, total, 0, null, null,
                null, null, null, null, lines.Sum(l => l.Received), Created, Created, "test", "test"), rows);
            return id;
        }

        public IReadOnlyList<SalesOrderRow> SearchSales(SalesOrderSearchQuery q, int limit, long companyId) =>
            [.. _sales.Values.Where(s => s.CompanyId == companyId).Select(s => s.Row)
                .Where(r => (q.SoNo is null || r.SoNo.StartsWith(q.SoNo, StringComparison.Ordinal))
                    && (q.CustomerId is null || r.CustomerId == q.CustomerId)
                    && (q.FromDt is null || r.SoDt >= q.FromDt) && (q.ToDt is null || r.SoDt <= q.ToDt))
                .OrderByDescending(r => r.SoDt).ThenByDescending(r => r.SoNo, StringComparer.Ordinal).Take(limit)];

        public IReadOnlyList<PurchaseOrderRow> SearchPurchases(PurchaseOrderSearchQuery q, int limit, long companyId) =>
            [.. _purchases.Values.Where(s => s.CompanyId == companyId).Select(s => s.Row)
                .Where(r => (q.PoNo is null || r.PoNo.StartsWith(q.PoNo, StringComparison.Ordinal))
                    && (q.VendorId is null || r.VendorId == q.VendorId)
                    && (q.FromDt is null || r.PoDt >= q.FromDt) && (q.ToDt is null || r.PoDt <= q.ToDt))
                .OrderByDescending(r => r.PoDt).ThenByDescending(r => r.PoNo, StringComparer.Ordinal).Take(limit)];

        public SalesOrderRow? FindSales(long id, long companyId) => _sales.TryGetValue(id, out var s) && s.CompanyId == companyId ? s.Row : null;

        public IReadOnlyList<SalesOrderLineRow> SalesLines(long id, long companyId) =>
            _sales.TryGetValue(id, out var s) && s.CompanyId == companyId ? s.Lines : [];

        public PurchaseOrderRow? FindPurchase(long id, long companyId) =>
            _purchases.TryGetValue(id, out var p) && p.CompanyId == companyId ? p.Row : null;

        public IReadOnlyList<PurchaseOrderLineRow> PurchaseLines(long id, long companyId) =>
            _purchases.TryGetValue(id, out var p) && p.CompanyId == companyId ? p.Lines : [];
    }

    /// <summary>Only the reads the sales order REST API makes answer.</summary>
    public class SalesOrdersProxy : DispatchProxy
    {
        public OrderStore Store { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name switch
        {
            nameof(ISalesOrderRepository.SearchAsync) => Task.FromResult(Store.SearchSales((SalesOrderSearchQuery)args![0]!, (int)args[1]!, (long)args[2]!)),
            nameof(ISalesOrderRepository.FindAsync) => Task.FromResult(Store.FindSales((long)args![0]!, (long)args[2]!)),
            nameof(ISalesOrderRepository.FindLinesAsync) => Task.FromResult(Store.SalesLines((long)args![0]!, (long)args[1]!)),
            nameof(ISalesOrderRepository.HasShipmentOrInvoiceAsync) => Task.FromResult(true),
            _ => throw new NotSupportedException(targetMethod.Name),
        };
    }

    /// <summary>Only the reads the purchase order REST API makes answer.</summary>
    public class PurchaseOrdersProxy : DispatchProxy
    {
        public OrderStore Store { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name switch
        {
            nameof(IPurchaseOrderRepository.SearchAsync) => Task.FromResult(Store.SearchPurchases((PurchaseOrderSearchQuery)args![0]!, (int)args[1]!, (long)args[2]!)),
            nameof(IPurchaseOrderRepository.FindAsync) => Task.FromResult(Store.FindPurchase((long)args![0]!, (long)args[2]!)),
            nameof(IPurchaseOrderRepository.FindLinesAsync) => Task.FromResult(Store.PurchaseLines((long)args![0]!, (long)args[1]!)),
            _ => throw new NotSupportedException(targetMethod.Name),
        };
    }

    /// <summary>No next document and no closed month: what canUnconfirm of a read asks.</summary>
    public class ConfirmationsProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name switch
        {
            nameof(IDocumentConfirmRepository.FindNextDocumentAsync) => Task.FromResult<NextDocument?>(null),
            nameof(IDocumentConfirmRepository.FindCloseYearMonthAsync) => Task.FromResult<string?>(null),
            _ => throw new NotSupportedException(targetMethod.Name),
        };
    }
}
