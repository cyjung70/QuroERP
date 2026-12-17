using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Mm.UnplannedReceipts;
using QuroErp.Contracts.Mm.UnplannedReceipts;

namespace QuroErp.Api.Tests.Mm.UnplannedReceipts;

/// <summary>
/// /api/mm/unplanned-receipts/line-uploads access and response shape (MM-UC-024, api.md upload "check only"). The file rules and
/// the database behaviour are covered by the Domain tests and the UnplannedReceiptLineUploadServiceTests on real PostgreSQL; here
/// the items come from a fake repository: BOLT (inventory) and SVC (Service) in warehouse MAIN (1).
/// </summary>
public class UnplannedReceiptLineUploadApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Upload_WithoutTheScreen_Returns403()
    {
        using var file = new MultipartFormDataContent { { new StringContent("BOLT,1,1"), UnplannedReceiptRoutes.LineUploadFormField, "lines.csv" } };

        using var response = await factory.NonAdmin().PostAsync(
            $"{UnplannedReceiptRoutes.Base}/{UnplannedReceiptRoutes.LineUploads}?warehouseId=1", file);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Upload_WithoutSignIn_Returns401()
    {
        using var file = new MultipartFormDataContent { { new StringContent("BOLT,1,1"), UnplannedReceiptRoutes.LineUploadFormField, "lines.csv" } };

        using var response = await factory.CreateClient().PostAsync(
            $"{UnplannedReceiptRoutes.Base}/{UnplannedReceiptRoutes.LineUploads}?warehouseId=1", file);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact, Trait("Id", "MM-UC-024-T01"), Trait("Id", "MM-UT-211")]
    public async Task Upload_GoodFile_Returns200_WithRowCountLinesAndNoError()
    {
        using var response = await UploadAsync("BOLT,2,10.5\n\nbolt,1,0\n");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("rowCount").GetInt32().Should().Be(2);
        json.GetProperty("errors").GetArrayLength().Should().Be(0);
        json.GetProperty("lines").EnumerateArray().Select(l => (l.GetProperty("lineNo").GetInt32(), l.GetProperty("itemCd").GetString(),
            l.GetProperty("urQty").GetDecimal(), l.GetProperty("urAmt").GetDecimal(), l.GetProperty("warehouseId").GetInt64()))
            .Should().Equal((1, "BOLT", 2m, 10.5m, 1L), (3, "BOLT", 1m, 0m, 1L));
    }

    [Fact, Trait("Id", "MM-UC-024-T02"), Trait("Id", "MM-UC-024-T04"), Trait("Id", "MM-UT-210")]
    public async Task Upload_MissingItemTextQtyAndServiceItem_Returns200_WithTheErrorRowsAndMmE210_AndNoLine()
    {
        using var response = await UploadAsync("BOLT,1,1\nNOPE,1,1\nBOLT,x,1\n\nSVC,1,1\n");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("rowCount").GetInt32().Should().Be(4);
        json.GetProperty("lines").GetArrayLength().Should().Be(0);
        json.GetProperty("code").GetString().Should().Be("MM-E-210");
        Errors(json).Should().Equal((2, "itemCd", "NOPE", "NOT_FOUND"), (3, "urQty", "x", "QTY"), (5, "itemCd", "SVC", "NOT_STOCK"));
    }

    [Fact, Trait("Id", "MM-UC-024-T02"), Trait("Id", "MM-UT-209")]
    public async Task Upload_RowWithoutThreeColumns_HasNoColumn_AndTheWholeRowAsValue()
    {
        using var response = await UploadAsync("BOLT,2\nBOLT,1,-1\n");

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("rowCount").GetInt32().Should().Be(2);
        json.GetProperty("code").GetString().Should().Be("MM-E-210");
        Errors(json).Should().Equal((1, null, "BOLT,2", "FORMAT"), (2, "urAmt", "-1", "AMOUNT"));
    }

    [Fact, Trait("Id", "MM-UC-024-T03"), Trait("Rule", "MM-BR-209")]
    public async Task Upload_OverAThousandLines_Returns400_MmE209_WithMaxBytesAndLines()
    {
        using var response = await UploadAsync(string.Join("\n", Enumerable.Repeat("BOLT,1,1", 1001)));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("code").GetString().Should().Be("MM-E-209");
        problem.GetProperty("args").EnumerateArray().Select(a => a.GetRawText().Trim('"')).Should().Equal("1048576", "1000");
    }

    private async Task<HttpResponseMessage> UploadAsync(string text)
    {
        var items = new FakeItems();
        await using var host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IUnplannedReceiptLineUploadRepository>(items)));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = (await factory.AdminAsync()).DefaultRequestHeaders.Authorization;
        using var file = new MultipartFormDataContent { { new StringContent(text), UnplannedReceiptRoutes.LineUploadFormField, "lines.csv" } };
        var response = await client.PostAsync($"{UnplannedReceiptRoutes.Base}/{UnplannedReceiptRoutes.LineUploads}?warehouseId=1", file);
        await response.Content.LoadIntoBufferAsync();
        return response;
    }

    private static IEnumerable<(int Row, string? Column, string? Value, string? Reason)> Errors(JsonElement json) =>
        json.GetProperty("errors").EnumerateArray().Select(e => (e.GetProperty("row").GetInt32(),
            e.GetProperty("column").ValueKind == JsonValueKind.Null ? null : e.GetProperty("column").GetString(),
            e.GetProperty("value").GetString(), e.GetProperty("reason").GetString()));

    private sealed class FakeItems : IUnplannedReceiptLineUploadRepository
    {
        private static readonly UnplannedReceiptItemRow[] Items =
            [new(11, "BOLT", "Bolt", "INVENTORY", "EA", "Y"), new(12, "SVC", "Repair", "SERVICE", "EA", "Y")];

        public Task<IReadOnlyList<UnplannedReceiptItemRow>> FindItemsAsync(
            IReadOnlyCollection<string> itemCds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<UnplannedReceiptItemRow>>([.. Items.Where(i => itemCds.Contains(i.ItemCd))]);
    }
}
