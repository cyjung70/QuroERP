using System.Collections.Concurrent;
using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Api.Mcp;
using QuroErp.Application.Bc.Items;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Bc.Items;

namespace QuroErp.Api.Tests.Mcp;

/// <summary>
/// item_search and item_get over /mcp (TASK-CORE-140): the tools call the item REST API with the caller's authentication,
/// return only the listed fields (never prices or costs), keep company isolation and cap the rows (BC-BR-693, BC-BR-695).
/// </summary>
public sealed class ItemToolsTests(ApiFactory factory) : IClassFixture<ApiFactory>, IDisposable
{
    private const string ProtocolVersion = "2025-06-18";

    /// <summary>Company of the JWT user (MAIN) and of the API key.</summary>
    private const long UserCompany = ApiFactory.CompanyId;
    private const long KeyCompany = ApiFactory.ApiKeyCompanyId;

    private static readonly string[] SummaryFields = ["itemCode", "itemName", "unit", "itemType", "validFlag"];
    private static readonly string[] DetailFields = [.. SummaryFields, "itemClass", "lotManaged", "barcode"];
    private static readonly string[] PriceFields = ["usdPrc", "soUsdPrc", "mvgCost", "stkVal", "onhandQty", "prc", "price", "cost"];

    private readonly CompanyItemRepository _items = new();
    private WebApplicationFactory<Program>? _host;

    public void Dispose() => _host?.Dispose();

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task Search_ReturnsOnlyTheListedFields_NoPrices()
    {
        _items.Add(UserCompany, "BOLT-1", "Hex bolt", "INVENTORY");
        _items.Add(UserCompany, "BOLT-2", "Carriage bolt", "INVENTORY");
        _items.Add(UserCompany, "NUT-1", "Nut for bolts", "INVENTORY");
        _items.Add(UserCompany, "WASHER", "Washer", "INVENTORY");

        var result = await CallToolAsync(await UserClientAsync(), ItemTools.SearchTool, new { query = "bolt" });

        result.GetProperty("truncated").GetBoolean().Should().BeFalse();
        var items = result.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("itemCode").GetString()).Should().BeEquivalentTo("BOLT-1", "BOLT-2", "NUT-1");
        foreach (var item in items)
        {
            item.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(SummaryFields);
        }
        var bolt = items.Single(i => i.GetProperty("itemCode").GetString() == "BOLT-1");
        bolt.GetProperty("itemName").GetString().Should().Be("Hex bolt");
        bolt.GetProperty("unit").GetString().Should().Be("EA");
        bolt.GetProperty("itemType").GetString().Should().Be("INVENTORY");
        bolt.GetProperty("validFlag").GetString().Should().Be("Y");
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task Search_ByItemType()
    {
        _items.Add(UserCompany, "SVC-1", "Install service", "SERVICE");
        _items.Add(UserCompany, "SVC-2", "Install kit", "KIT");

        var result = await CallToolAsync(await UserClientAsync(), ItemTools.SearchTool, new { query = "install", itemType = "service" });

        result.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("itemCode").GetString()).Should().Equal("SVC-1");
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task Get_OneItem_WithClassLotAndBarcode_NoPrices()
    {
        _items.Add(UserCompany, "BOLT-10", "Bolt ten", "INVENTORY");
        _items.Add(UserCompany, "BOLT-1", "Hex bolt", "INVENTORY", lotManaged: true);

        var result = await CallToolAsync(await UserClientAsync(), ItemTools.GetTool, new { itemCode = "bolt-1" });

        var item = result.GetProperty("item");
        item.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(DetailFields);
        item.GetProperty("itemCode").GetString().Should().Be("BOLT-1");
        item.GetProperty("itemName").GetString().Should().Be("Hex bolt");
        item.GetProperty("itemClass").GetString().Should().Be("PART");
        item.GetProperty("lotManaged").GetBoolean().Should().BeTrue();
        item.GetProperty("barcode").GetString().Should().Be("UPC-BOLT-1");
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task Get_UnknownCode_IsItemNullAndNoError()
    {
        _items.Add(UserCompany, "BOLT-1", "Hex bolt", "INVENTORY");

        var (result, isError) = await CallToolRawAsync(await UserClientAsync(), ItemTools.GetTool, new { itemCode = "BOLT" });

        isError.Should().BeFalse();
        result.GetProperty("item").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task OtherCompanyItemCode_IsItemNull_AndNotInSearch()
    {
        _items.Add(UserCompany, "SECRET-1", "Other company item", "INVENTORY");
        _items.Add(KeyCompany, "OWN-1", "Own item", "INVENTORY");
        var keyClient = KeyClient();

        var (get, isError) = await CallToolRawAsync(keyClient, ItemTools.GetTool, new { itemCode = "SECRET-1" });
        var search = await CallToolAsync(keyClient, ItemTools.SearchTool, new { });

        isError.Should().BeFalse();
        get.GetProperty("item").ValueKind.Should().Be(JsonValueKind.Null);
        search.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("itemCode").GetString()).Should().Equal("OWN-1");
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-695")]
    public async Task MoreThan50Matches_Returns50AndTruncated()
    {
        for (var i = 1; i <= 51; i++)
        {
            _items.Add(UserCompany, $"P{i:000}", $"Part {i}", "INVENTORY");
        }

        var result = await CallToolAsync(await UserClientAsync(), ItemTools.SearchTool, new { query = "P" });

        result.GetProperty("items").GetArrayLength().Should().Be(50);
        result.GetProperty("truncated").GetBoolean().Should().BeTrue();
        result.GetProperty("total").GetInt32().Should().Be(51);
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task Responses_HaveNoPriceOrCostField()
    {
        _items.Add(UserCompany, "BOLT-1", "Hex bolt", "INVENTORY");
        var client = await UserClientAsync();

        var search = await CallToolAsync(client, ItemTools.SearchTool, new { query = "BOLT" });
        var get = await CallToolAsync(client, ItemTools.GetTool, new { itemCode = "BOLT-1" });

        var names = search.GetProperty("items")[0].EnumerateObject().Select(p => p.Name)
            .Concat(get.GetProperty("item").EnumerateObject().Select(p => p.Name)).ToList();
        names.Should().NotIntersectWith(PriceFields);
        (search.GetRawText() + get.GetRawText()).Should().NotContain("2.5").And.NotContain("12.5");
    }

    [Theory, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    [InlineData("en", "Searches items by part of the item code or name.", "Item code (exact).")]
    [InlineData("ko", "품목 코드나 이름 일부로 품목을 찾습니다.", "품목 코드 (정확히 같은 코드).")]
    public async Task ToolsList_DescriptionsInTheRequestLanguage(string language, string searchStart, string itemCodeText)
    {
        var client = await UserClientAsync();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);

        var tools = (await RpcAsync(client, "tools/list", new { })).GetProperty("result").GetProperty("tools").EnumerateArray().ToList();

        var search = tools.Single(t => t.GetProperty("name").GetString() == ItemTools.SearchTool);
        var get = tools.Single(t => t.GetProperty("name").GetString() == ItemTools.GetTool);
        search.GetProperty("description").GetString().Should().StartWith(searchStart);
        search.GetProperty("inputSchema").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo("query", "itemType", "limit");
        foreach (var property in search.GetProperty("inputSchema").GetProperty("properties").EnumerateObject())
        {
            property.Value.GetProperty("description").GetString().Should().NotBeNullOrEmpty();
        }
        get.GetProperty("inputSchema").GetProperty("properties").GetProperty("itemCode").GetProperty("description").GetString()
            .Should().Be(itemCodeText);
    }

    private WebApplicationFactory<Program> Host()
    {
        if (_host is not null)
        {
            return _host;
        }
        WebApplicationFactory<Program>? host = null;
        host = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Mcp:RestBaseUrl", "http://localhost");
            b.ConfigureTestServices(services =>
            {
                services.AddSingleton<IItemRepository>(_items);
                // The tools' REST calls go to this in-memory host
                services.AddHttpClient(McpOptions.RestClientName).ConfigurePrimaryHttpMessageHandler(() => host!.Server.CreateHandler());
            });
        });
        return _host = host;
    }

    private HttpClient KeyClient()
    {
        var client = Host().CreateClient();
        client.DefaultRequestHeaders.Add(AuthRoutes.ApiKeyHeader, ApiFactory.ApiKey);
        return client;
    }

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

    /// <summary>Items kept per company: the REST API sees only the caller's company, like the real repository.</summary>
    private sealed class CompanyItemRepository : IItemRepository
    {
        private static readonly DateTimeOffset Created = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        private readonly ConcurrentDictionary<long, (long CompanyId, ItemRow Row)> _rows = new();
        private long _nextId;

        public void Add(long companyId, string itemCd, string itemName, string itemType, bool lotManaged = false)
        {
            var id = Interlocked.Increment(ref _nextId);
            _rows[id] = (companyId, new ItemRow(
                id, itemCd, itemName, null, null, itemType, "EA", "PART", "Y", 2.5m, 4m, "UPC-" + itemCd, "A-1", 0, null, null, null, null, null,
                null, true, Item.VatTaxable, null, null, 1.25m, 10m, 12.5m, Created, "test", Created, "test", LotManaged: lotManaged));
        }

        private IEnumerable<ItemRow> Of(long companyId) => _rows.Values.Where(r => r.CompanyId == companyId).Select(r => r.Row);

        public Task<ItemRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(Of(companyId).SingleOrDefault(r => r.Id == id));

        public Task<(IReadOnlyList<ItemRow> Items, int Total)> SearchAsync(
            ItemSearch search, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            var matches = Of(companyId)
                .Where(r => string.IsNullOrEmpty(search.ItemCd) || r.ItemCd.StartsWith(search.ItemCd, StringComparison.OrdinalIgnoreCase))
                .Where(r => string.IsNullOrEmpty(search.Query) || r.ItemCd.Contains(search.Query, StringComparison.OrdinalIgnoreCase)
                    || r.ItemName?.Contains(search.Query, StringComparison.OrdinalIgnoreCase) == true)
                .Where(r => string.IsNullOrEmpty(search.ItemType) || r.ItemType == search.ItemType)
                .OrderBy(r => r.ItemClass, StringComparer.Ordinal).ThenBy(r => r.ItemCd, StringComparer.Ordinal)
                .ToList();
            return Task.FromResult<(IReadOnlyList<ItemRow>, int)>((matches.Skip(search.Offset).Take(search.Limit).ToList(), matches.Count));
        }

        public Task<IReadOnlyList<ItemBarcodeRow>> ListForBarcodeAsync(
            string itemClass, string? validFlag, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ItemBarcodeOwner>> FindBarcodeOwnersAsync(
            IReadOnlyCollection<string> upcCodes, IReadOnlyCollection<long> exceptIds, long companyId, IDbTransaction transaction,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SaveBarcodesAsync(
            IReadOnlyList<(long Id, string UpcCode)> barcodes, string updatedBy, long companyId, IDbTransaction transaction,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> CodeExistsAsync(string itemCd, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<string>> FindExistingCodesAsync(
            IReadOnlyCollection<string> itemCds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ItemRow?> FindAdjacentAsync(long id, bool forward, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<long> InsertAsync(Item item, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> UpdateAsync(
            Item item, DateTimeOffset expectedUpdatedAt, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> IsTypeLockedAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> IsInUseAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<byte[]?> FindImageAsync(string itemCd, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> SaveImageAsync(string itemCd, byte[]? image, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(long id, DateTimeOffset expectedUpdatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
