using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Contracts.Mm.SupplierInvoices;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Validation.DocumentRules;

namespace QuroErp.Api.Tests.Common.Validation;

/// <summary>
/// Save APIs run the shared document rule set before anything is read (validation.md 4, TASK-CORE-111): every cell error at once
/// in the 400 extension "errors" (BC-BR-683), lengths and decimals from the data dictionary and line items of the company
/// (BC-BR-681).
/// </summary>
public class FieldErrorApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly DateOnly Today = new(2026, 12, 17);

    [Fact, Trait("Id", "BC-UT-681"), Trait("Id", "BC-UT-683")]
    public async Task SalesOrder_WithTooLongRemarks_AndAnItemNotInTheCompany_Returns400WithBothErrors_AfterOneItemLookup()
    {
        var client = await factory.AdminAsync();
        var calls = factory.CodeExistence.Calls.GetValueOrDefault(CodeFields.ItemId);
        var request = new SaveSalesOrderRequest(
            1, Today, null, null, null, null, null, "REP", null, null, null, null, null, null, null, null, "10001", null, null, null,
            new string('r', 201),
            [new(null, 999, null, 1m, 10m, null, null), new(null, 1, null, 1m, 10m, null, null)], null);

        using var response = await client.PostAsJsonAsync(SalesOrderRoutes.Base, request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be("Validation.MaxLength");
        var errors = problem.GetProperty("errors").EnumerateArray().Select(Error).ToList();
        errors.Should().Equal(
            (0, "remarks", new string('r', 201), "Validation.MaxLength", "200"),
            (1, "itemId", "999", "Validation.CodeNotFound", ""));
        factory.CodeExistence.Calls[CodeFields.ItemId].Should().Be(calls + 1);
    }

    [Fact, Trait("Id", "BC-UT-681"), Trait("Id", "BC-UT-683")]
    public async Task GoodsReceipt_WithTooLongReferenceNumber_Returns400WithTheHeaderCell()
    {
        var client = await factory.AdminAsync();
        var request = new SaveGoodsReceiptRequest(1, Today, null, new string('9', 21), null, null, null, [new(null, 2, null, null, 1m, 5m, null)], null);

        using var response = await client.PostAsJsonAsync(GoodsReceiptRoutes.Base, request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var errors = (await response.ReadProblemAsync()).GetProperty("errors").EnumerateArray().Select(Error).ToList();
        errors.Should().Equal((0, "refNo", new string('9', 21), "Validation.MaxLength", "20"));
    }

    [Fact, Trait("Id", "BC-UT-681"), Trait("Id", "BC-UT-683")]
    public async Task SupplierInvoice_WithAQuantityOverItsDecimals_Returns400WithBcE423OnTheLine()
    {
        var client = await factory.AdminAsync();
        var request = new SaveSupplierInvoiceRequest(
            1, "INV-1", Today, null, null, 1.12345678901m, false, null, [new(null, 5, 1m), new(null, 6, 1.234m)], null);

        using var response = await client.PostAsJsonAsync(SupplierInvoiceRoutes.Base, request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var errors = (await response.ReadProblemAsync()).GetProperty("errors").EnumerateArray().Select(Error).ToList();
        errors.Should().Equal(
            (0, "exchangeRate", "1.12345678901", "Validation.Scale", "10"),
            (2, "qty", "1.234", "BC-E-423", "qty,2"));
    }

    private static (int Row, string? Column, string? Value, string? Reason, string Args) Error(JsonElement e) => (
        e.GetProperty("row").GetInt32(), e.GetProperty("column").GetString(), e.GetProperty("value").GetString(),
        e.GetProperty("reason").GetString(), string.Join(",", e.GetProperty("args").EnumerateArray().Select(a => a.ToString())));
}
