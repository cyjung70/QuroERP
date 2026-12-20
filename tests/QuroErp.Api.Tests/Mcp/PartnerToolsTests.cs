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
using QuroErp.Application.Bc.Roles;
using QuroErp.Application.Mm.Vendors;
using QuroErp.Application.Sd.Customers;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;
using QuroErp.Domain.Mm.Vendors;
using QuroErp.Domain.Sd.Customers;

namespace QuroErp.Api.Tests.Mcp;

/// <summary>
/// partner_search and partner_get over /mcp (TASK-CORE-141, BC-UT-693): customers and vendors through their REST APIs with the
/// caller's authentication, the customer and vendor screen permissions per role (deniedRoles, Common-E-007), company isolation
/// and one row cap over both roles (BC-BR-693, BC-BR-695).
/// </summary>
public sealed class PartnerToolsTests : IDisposable
{
    private const string ProtocolVersion = "2025-06-18";

    /// <summary>Company of the JWT user (MAIN, role admin with every screen) and of the API key (role manager).</summary>
    private const long UserCompany = ApiFactory.CompanyId;
    private const long KeyCompany = ApiFactory.ApiKeyCompanyId;

    private static readonly string[] SummaryFields = ["partnerCode", "partnerName", "role", "phone", "email", "validFlag"];
    private static readonly string[] DetailFields = [.. SummaryFields, "address", "contact", "contact2", "currencyCode", "terms"];

    private readonly ApiFactory _factory = new();
    private readonly PartnerStore _store = new();
    private WebApplicationFactory<Program>? _host;

    public void Dispose()
    {
        _host?.Dispose();
        _factory.Dispose();
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task Search_BothRoles_CustomersAndVendors_OnlyTheListedFields()
    {
        _store.AddCustomer(UserCompany, "ACME RETAIL");
        _store.AddCustomer(UserCompany, "BETA SHOP");
        _store.AddVendor(UserCompany, "ACME SUPPLY");
        _store.AddVendor(UserCompany, "ZETA PARTS");

        var result = await CallToolAsync(await UserClientAsync(), PartnerTools.SearchTool, new { query = "acme" });

        result.GetProperty("truncated").GetBoolean().Should().BeFalse();
        result.GetProperty("deniedRoles").GetArrayLength().Should().Be(0);
        var items = result.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => (i.GetProperty("partnerCode").GetString(), i.GetProperty("role").GetString()))
            .Should().Equal(("ACME RETAIL", PartnerTools.Customer), ("ACME SUPPLY", PartnerTools.Vendor));
        foreach (var item in items)
        {
            item.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(SummaryFields);
        }
        var customer = items[0];
        customer.GetProperty("partnerName").GetString().Should().Be("ACME RETAIL");
        customer.GetProperty("phone").GetString().Should().Be("555-ACME RETAIL");
        customer.GetProperty("email").GetString().Should().Be("acme-retail@example.com");
        customer.GetProperty("validFlag").GetString().Should().Be("Y");
    }

    [Theory, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    [InlineData("customer", "BETA SHOP")]
    [InlineData("VENDOR", "BETA PARTS")]
    public async Task Search_OneRole_OnlyThatRole(string role, string expected)
    {
        _store.AddCustomer(UserCompany, "BETA SHOP");
        _store.AddVendor(UserCompany, "BETA PARTS");

        var result = await CallToolAsync(await UserClientAsync(), PartnerTools.SearchTool, new { query = "beta", role });

        result.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("partnerCode").GetString()).Should().Equal(expected);
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-695")]
    public async Task Search_BothRoles_OneLimitOverTheMergedRows()
    {
        for (var i = 1; i <= 3; i++)
        {
            _store.AddCustomer(UserCompany, $"P{i}C");
            _store.AddVendor(UserCompany, $"P{i}V");
        }

        var result = await CallToolAsync(await UserClientAsync(), PartnerTools.SearchTool, new { query = "P", limit = 4 });

        result.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("partnerCode").GetString())
            .Should().Equal("P1C", "P1V", "P2C", "P2V");
        result.GetProperty("truncated").GetBoolean().Should().BeTrue();
        result.GetProperty("total").GetInt32().Should().Be(6);
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task CustomerScreenOnly_CustomersOnly_DeniedRolesVendor()
    {
        _factory.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.Customer, false)));
        _store.AddCustomer(KeyCompany, "ACME RETAIL");
        _store.AddVendor(KeyCompany, "ACME SUPPLY");
        var client = KeyClient();

        var search = await CallToolAsync(client, PartnerTools.SearchTool, new { query = "ACME" });
        var (vendor, vendorIsError) = await CallToolRawAsync(client, PartnerTools.GetTool, new { role = "VENDOR", partnerCode = "ACME SUPPLY" });
        var customer = await CallToolAsync(client, PartnerTools.GetTool, new { role = "CUSTOMER", partnerCode = "ACME RETAIL" });

        search.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("role").GetString()).Should().Equal(PartnerTools.Customer);
        search.GetProperty("deniedRoles").EnumerateArray().Select(r => r.GetString()).Should().Equal(PartnerTools.Vendor);
        vendorIsError.Should().BeTrue();
        vendor.GetProperty("code").GetString().Should().Be("Common-E-007");
        vendor.GetRawText().Should().NotContain("ACME SUPPLY");
        customer.GetProperty("item").GetProperty("partnerCode").GetString().Should().Be("ACME RETAIL");
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task NoPartnerScreen_IsToolErrorCommonE007WithoutData()
    {
        _store.AddCustomer(KeyCompany, "ACME RETAIL");
        _store.AddVendor(KeyCompany, "ACME SUPPLY");

        var (result, isError) = await CallToolRawAsync(KeyClient(), PartnerTools.SearchTool, new { query = "ACME" });

        isError.Should().BeTrue();
        result.GetProperty("code").GetString().Should().Be("Common-E-007");
        result.TryGetProperty("items", out _).Should().BeFalse();
        result.GetRawText().Should().NotContain("ACME");
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task Get_Customer_WithAddressContactCurrencyAndTerms()
    {
        _store.AddCustomer(UserCompany, "ACME RETAIL 2");
        _store.AddCustomer(UserCompany, "ACME RETAIL");

        var result = await CallToolAsync(await UserClientAsync(), PartnerTools.GetTool, new { role = "CUSTOMER", partnerCode = " acme retail " });

        var item = result.GetProperty("item");
        item.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(DetailFields);
        item.GetProperty("partnerCode").GetString().Should().Be("ACME RETAIL");
        item.GetProperty("role").GetString().Should().Be(PartnerTools.Customer);
        item.GetProperty("contact").GetString().Should().Be("Kim");
        item.GetProperty("currencyCode").GetString().Should().Be("USD");
        item.GetProperty("terms").GetString().Should().Be("NET_30");
        var address = item.GetProperty("address");
        address.GetProperty("addr1").GetString().Should().Be("1 Main St");
        address.GetProperty("city").GetString().Should().Be("Irvine");
        address.GetProperty("country").GetString().Should().Be("USA");
        address.TryGetProperty("state", out _).Should().BeTrue();
        address.GetProperty("zipCode").GetString().Should().Be("92618");
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task Get_Vendor()
    {
        _store.AddVendor(UserCompany, "ZETA PARTS");

        var result = await CallToolAsync(await UserClientAsync(), PartnerTools.GetTool, new { role = "vendor", partnerCode = "ZETA PARTS" });

        result.GetProperty("item").GetProperty("role").GetString().Should().Be(PartnerTools.Vendor);
        result.GetProperty("item").GetProperty("terms").GetString().Should().Be("NET_30");
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task Get_UnknownCodeOrOtherRole_IsItemNullAndNoError()
    {
        _store.AddCustomer(UserCompany, "ACME RETAIL");
        var client = await UserClientAsync();

        var (unknown, unknownIsError) = await CallToolRawAsync(client, PartnerTools.GetTool, new { role = "CUSTOMER", partnerCode = "ACME" });
        var (otherRole, otherRoleIsError) = await CallToolRawAsync(client, PartnerTools.GetTool, new { role = "VENDOR", partnerCode = "ACME RETAIL" });

        unknownIsError.Should().BeFalse();
        unknown.GetProperty("item").ValueKind.Should().Be(JsonValueKind.Null);
        otherRoleIsError.Should().BeFalse();
        otherRole.GetProperty("item").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task OtherCompanyCode_IsItemNull_AndNotInSearch()
    {
        _store.AddCustomer(UserCompany, "SECRET CUSTOMER");
        _store.AddVendor(UserCompany, "SECRET VENDOR");
        _store.AddCustomer(KeyCompany, "OWN CUSTOMER");
        _store.AddVendor(KeyCompany, "OWN VENDOR");
        _factory.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.Customer, false)));
        _factory.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.Vendor, true)));
        var client = KeyClient();

        var (customer, customerIsError) = await CallToolRawAsync(client, PartnerTools.GetTool, new { role = "CUSTOMER", partnerCode = "SECRET CUSTOMER" });
        var (vendor, vendorIsError) = await CallToolRawAsync(client, PartnerTools.GetTool, new { role = "VENDOR", partnerCode = "SECRET VENDOR" });
        var search = await CallToolAsync(client, PartnerTools.SearchTool, new { });

        customerIsError.Should().BeFalse();
        customer.GetProperty("item").ValueKind.Should().Be(JsonValueKind.Null);
        vendorIsError.Should().BeFalse();
        vendor.GetProperty("item").ValueKind.Should().Be(JsonValueKind.Null);
        search.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("partnerCode").GetString())
            .Should().Equal("OWN CUSTOMER", "OWN VENDOR");
    }

    [Theory, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    [InlineData(PartnerTools.SearchTool)]
    [InlineData(PartnerTools.GetTool)]
    public async Task UnknownRole_IsToolErrorCommonE002(string tool)
    {
        var client = await UserClientAsync();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");

        var (result, isError) = await CallToolRawAsync(client, tool, new { role = "EMPLOYEE", partnerCode = "X" });

        isError.Should().BeTrue();
        result.GetProperty("code").GetString().Should().Be(PartnerTools.InvalidRoleCode);
        result.GetProperty("message").GetString().Should().Be("'EMPLOYEE' is not a valid role code.");
    }

    [Fact, Trait("Id", "BC-UT-691"), Trait("Rule", "BC-BR-691")]
    public async Task ToolsList_HasBothPartnerToolsWithTheirArguments()
    {
        var tools = (await RpcAsync(await UserClientAsync(), "tools/list", new { })).GetProperty("result").GetProperty("tools")
            .EnumerateArray().ToList();

        var search = tools.Single(t => t.GetProperty("name").GetString() == PartnerTools.SearchTool);
        var get = tools.Single(t => t.GetProperty("name").GetString() == PartnerTools.GetTool);
        search.GetProperty("inputSchema").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo("query", "role", "limit");
        get.GetProperty("inputSchema").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo("role", "partnerCode");
        get.GetProperty("inputSchema").GetProperty("required").EnumerateArray().Select(r => r.GetString())
            .Should().BeEquivalentTo("role", "partnerCode");
    }

    private WebApplicationFactory<Program> Host()
    {
        if (_host is not null)
        {
            return _host;
        }
        var customers = DispatchProxy.Create<ICustomerRepository, CustomersProxy>();
        ((CustomersProxy)(object)customers).Store = _store;
        var vendors = DispatchProxy.Create<IVendorRepository, VendorsProxy>();
        ((VendorsProxy)(object)vendors).Store = _store;
        WebApplicationFactory<Program>? host = null;
        host = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Mcp:RestBaseUrl", "http://localhost");
            b.ConfigureTestServices(services =>
            {
                services.AddSingleton(customers);
                services.AddSingleton(vendors);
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
        var text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        // The text block carries the same JSON as the structured content (mcp-server.md 3장)
        JsonDocument.Parse(text).RootElement.GetRawText().Should().Be(result.GetProperty("structuredContent").GetRawText());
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

    /// <summary>Customers and vendors kept per company: the REST API sees only the caller's company, like the real repositories.</summary>
    public sealed class PartnerStore
    {
        private static readonly DateTimeOffset Created = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        private readonly ConcurrentDictionary<long, (long CompanyId, CustomerRow Row)> _customers = new();
        private readonly ConcurrentDictionary<long, (long CompanyId, VendorRow Row)> _vendors = new();
        private long _nextId;

        public long AddCustomer(long companyId, string name)
        {
            var id = Interlocked.Increment(ref _nextId);
            _customers[id] = (companyId, new CustomerRow(id, name, new CustomerFields(
                Contact: "Kim", Phone1: "555-" + name, Email: Email(name), Terms: "NET_30", ValidFlag: "Y", Addr1: "1 Main St", City: "Irvine",
                State: "CA", Country: "USA", ZipCode: "92618", CurrencyCode: "USD"), 0, null, Created, "test", Created, "test"));
            return id;
        }

        public long AddVendor(long companyId, string name)
        {
            var id = Interlocked.Increment(ref _nextId);
            _vendors[id] = (companyId, new VendorRow(id, name, new VendorFields(
                Contact: "Lee", Phone1: "555-" + name, Email: Email(name), Terms: "NET_30", ValidFlag: "Y", Addr1: "9 Dock Rd", City: "Busan",
                Country: "KOR", ZipCode: "48058"), 0, null, Created, "test", Created, "test"));
            return id;
        }

        public CustomerRow? FindCustomer(long id, long companyId) =>
            _customers.TryGetValue(id, out var c) && c.CompanyId == companyId ? c.Row : null;

        public VendorRow? FindVendor(long id, long companyId) => _vendors.TryGetValue(id, out var v) && v.CompanyId == companyId ? v.Row : null;

        public (IReadOnlyList<CustomerRow>, int) SearchCustomers(CustomerSearch search, long companyId) =>
            Page(_customers.Values.Where(c => c.CompanyId == companyId).Select(c => c.Row), r => r.CName, search.CName, search.Offset, search.Limit);

        public (IReadOnlyList<VendorRow>, int) SearchVendors(VendorSearch search, long companyId) =>
            Page(_vendors.Values.Where(v => v.CompanyId == companyId).Select(v => v.Row), r => r.VName, search.VName, search.Offset, search.Limit);

        private static (IReadOnlyList<T>, int) Page<T>(IEnumerable<T> rows, Func<T, string> name, string? contains, int offset, int limit)
        {
            var matches = rows.Where(r => string.IsNullOrEmpty(contains) || name(r).Contains(contains, StringComparison.OrdinalIgnoreCase))
                .OrderBy(name, StringComparer.Ordinal).ToList();
            return (matches.Skip(offset).Take(limit).ToList(), matches.Count);
        }

        private static string Email(string name) => name.ToLowerInvariant().Replace(' ', '-') + "@example.com";
    }

    /// <summary>Only the reads the customer REST API makes answer.</summary>
    public class CustomersProxy : DispatchProxy
    {
        public PartnerStore Store { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name switch
        {
            nameof(ICustomerRepository.FindAsync) => Task.FromResult(Store.FindCustomer((long)args![0]!, (long)args[2]!)),
            nameof(ICustomerRepository.SearchAsync) => Task.FromResult(Store.SearchCustomers((CustomerSearch)args![0]!, (long)args[1]!)),
            _ => throw new NotSupportedException(targetMethod.Name),
        };
    }

    /// <summary>Only the reads the vendor REST API makes answer.</summary>
    public class VendorsProxy : DispatchProxy
    {
        public PartnerStore Store { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name switch
        {
            nameof(IVendorRepository.FindAsync) => Task.FromResult(Store.FindVendor((long)args![0]!, (long)args[2]!)),
            nameof(IVendorRepository.SearchAsync) => Task.FromResult(Store.SearchVendors((VendorSearch)args![0]!, (long)args[1]!)),
            _ => throw new NotSupportedException(targetMethod.Name),
        };
    }
}
