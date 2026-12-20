using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Api.Mcp;
using QuroErp.Api.Mcp.Tools;
using QuroErp.Contracts.Bc.Items;

namespace QuroErp.Api.Tests.Mcp;

/// <summary>
/// The MCP tool stock_on_hand (TASK-CORE-143, mcp-server.md 3장) end to end: tools/call on /mcp, whose REST calls go back to the
/// same test server with the caller's own credentials. On-hand keys come from InMemoryOnHandRepository (BOLT item 1, MILK item 2
/// with Lots, both in MAIN warehouse 1); the items are created here so their ids are 1 and 2.
/// </summary>
public class StockOnHandToolTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string ProtocolVersion = "2025-06-18";

    [Fact, Trait("Id", "CORE-143-IT-01"), Trait("Rule", "BC-BR-695")]
    public async Task ItemInTwoWarehouses_GivesARowPerWarehouse()
    {
        using var host = await McpHostAsync();

        var result = await CallToolAsync(await AdminAsync(host), new { itemCode = "BOLT" });

        result.GetProperty("isError").GetBoolean().Should().BeFalse();
        var content = result.GetProperty("structuredContent");
        content.GetProperty("truncated").GetBoolean().Should().BeFalse();
        content.GetProperty("total").GetInt32().Should().Be(2);
        Rows(content).Should().Equal(
            ("BOLT", "CONSIGN", "*", "*", null, 4m),
            ("BOLT", "MAIN", "*", "*", null, 12m));
        var first = content.GetProperty("items")[0];
        first.GetProperty("itemName").GetString().Should().Be("Hex Bolt");
        first.GetProperty("unit").GetString().Should().Be("EA");
        first.GetProperty("warehouseName").GetString().Should().Be("Consignment");
        first.GetProperty("onHandQty").ValueKind.Should().Be(JsonValueKind.Number);
    }

    [Fact, Trait("Id", "CORE-143-IT-02")]
    public async Task LotManagedItemInAWarehouse_GivesARowPerLotWithTheExpiryDate()
    {
        using var host = await McpHostAsync();

        var result = await CallToolAsync(await AdminAsync(host), new { itemCode = "milk", warehouseCode = "MAIN" });

        result.GetProperty("isError").GetBoolean().Should().BeFalse();
        Rows(result.GetProperty("structuredContent")).Should().Equal(
            ("MILK", "MAIN", "*", "L1", "2027-02-01", 5m),
            ("MILK", "MAIN", "*", "L2", "2027-03-01", 3m));
    }

    [Fact, Trait("Id", "CORE-143-IT-03"), Trait("Rule", "BC-BR-695")]
    public async Task OverTheLimit_IsCutAndTruncated()
    {
        using var host = await McpHostAsync();

        var result = await CallToolAsync(await AdminAsync(host), new { itemCode = "BOLT", limit = 1 });

        var content = result.GetProperty("structuredContent");
        content.GetProperty("items").GetArrayLength().Should().Be(1);
        content.GetProperty("truncated").GetBoolean().Should().BeTrue();
        content.GetProperty("total").GetInt32().Should().Be(2);
    }

    [Fact, Trait("Id", "CORE-143-IT-04"), Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task WithoutTheInventoryStatementScreen_IsToolErrorCommonE007WithoutData()
    {
        using var host = await McpHostAsync();
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(Contracts.Common.Auth.AuthRoutes.ApiKeyHeader, ApiFactory.ApiKey);

        var result = await CallToolAsync(client, new { itemCode = "BOLT" });

        result.GetProperty("isError").GetBoolean().Should().BeTrue();
        var content = result.GetProperty("structuredContent");
        content.GetProperty("code").GetString().Should().Be("Common-E-007");
        content.TryGetProperty("items", out _).Should().BeFalse();
    }

    [Theory, Trait("Id", "CORE-143-IT-05"), Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    [InlineData("OTHER", null)]
    [InlineData("NOPE", null)]
    [InlineData("BOLT", "NOPE")]
    public async Task UnknownOrAnotherCompanysCode_IsAnEmptyResultNotAnError(string itemCode, string? warehouseCode)
    {
        using var host = await McpHostAsync();

        var result = await CallToolAsync(await AdminAsync(host), new { itemCode, warehouseCode });

        result.GetProperty("isError").GetBoolean().Should().BeFalse();
        var content = result.GetProperty("structuredContent");
        content.GetProperty("items").GetArrayLength().Should().Be(0);
        content.GetProperty("truncated").GetBoolean().Should().BeFalse();
    }

    [Fact, Trait("Id", "CORE-143-IT-06"), Trait("Id", "BC-UT-691"), Trait("Rule", "BC-BR-691")]
    public async Task ToolsList_HasStockOnHand_ReadOnly()
    {
        using var host = await McpHostAsync();

        var response = await RpcAsync(await AdminAsync(host), "tools/list", new { });

        var tool = response.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Single(t => t.GetProperty("name").GetString() == StockTools.StockOnHandTool);
        tool.GetProperty("inputSchema").GetProperty("required").EnumerateArray().Select(e => e.GetString()).Should().Equal("itemCode");
        tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean().Should().BeTrue();
    }

    private static IEnumerable<(string, string, string, string, string?, decimal)> Rows(JsonElement content) =>
        content.GetProperty("items").EnumerateArray().Select(r => (
            r.GetProperty("itemCode").GetString()!,
            r.GetProperty("warehouseCode").GetString()!,
            r.GetProperty("locationCode").GetString()!,
            r.GetProperty("lotNo").GetString()!,
            r.GetProperty("expiryDate").ValueKind == JsonValueKind.Null ? null : r.GetProperty("expiryDate").GetString(),
            r.GetProperty("onHandQty").GetDecimal()));

    /// <summary>
    /// A host whose MCP REST client calls this test server. Creates the items BOLT (id 1) and MILK (id 2) of the on-hand fake
    /// once per factory; the tests of a class run one after another.
    /// </summary>
    private async Task<WebApplicationFactory<Program>> McpHostAsync()
    {
        WebApplicationFactory<Program>? host = null;
        host = factory.WithWebHostBuilder(b => b
            .UseSetting("Mcp:RestBaseUrl", "http://localhost")
            .ConfigureTestServices(services => services.AddHttpClient(McpOptions.RestClientName)
                .ConfigurePrimaryHttpMessageHandler(() => host!.Server.CreateHandler())));

        var admin = await AdminAsync(host);
        foreach (var code in new[] { "BOLT", "MILK" })
        {
            var existing = await admin.GetFromJsonAsync<ItemListDto>($"{ItemRoutes.Base}?itemCd={code}");
            if (existing!.Items.Any(i => i.ItemCd == code))
            {
                continue;
            }
            using var created = await admin.PostAsJsonAsync(ItemRoutes.Base, new CreateItemRequest { ItemCd = code, ItemName = code, ItemClass = "PART" });
            created.EnsureSuccessStatusCode();
        }
        return host;
    }

    /// <summary>A client of <paramref name="host"/> with the shared admin token (JWT).</summary>
    private async Task<HttpClient> AdminAsync(WebApplicationFactory<Program> host)
    {
        var token = (await factory.AdminAsync()).DefaultRequestHeaders.Authorization;
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = token;
        return client;
    }

    /// <summary>tools/call of stock_on_hand; the JSON-RPC result.</summary>
    private static async Task<JsonElement> CallToolAsync(HttpClient client, object arguments) =>
        (await RpcAsync(client, "tools/call", new { name = StockTools.StockOnHandTool, arguments })).GetProperty("result");

    /// <summary>Sends one JSON-RPC request and reads the response, as JSON or as the data line of an event stream.</summary>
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
        return JsonDocument.Parse(json).RootElement.Clone();
    }
}
