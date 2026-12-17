using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Contracts.Mm.PurchaseOrders;
using QuroErp.Contracts.Mm.SupplierInvoices;
using QuroErp.Contracts.Sd.SalesInvoices;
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

    [Fact, Trait("Id", "BC-UT-545"), Trait("Rule", "BC-BR-545")]
    public async Task SalesInvoice_WithALineTaxAmount_Returns400BcE545OnThatLine()
    {
        var client = await factory.AdminAsync();
        var request = Invoice([Line(), Line() with { TaxAmt = 1.00m }]);

        using var response = await client.PostAsJsonAsync(SalesInvoiceRoutes.Base, request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be("BC-E-545");
        problem.GetProperty("errors").EnumerateArray().Select(Error).Should().Equal((2, "taxAmt", "1.00", "BC-E-545", ""));
    }

    [Fact, Trait("Id", "BC-UT-545"), Trait("Rule", "BC-BR-545")]
    public async Task SalesInvoice_WithAHeaderTaxAmount_Returns400BcE545OnTheHeader()
    {
        var client = await factory.AdminAsync();
        var request = Invoice([Line()]) with { TaxAmt = 10m };

        using var response = await client.PostAsJsonAsync(SalesInvoiceRoutes.Base, request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.ReadProblemAsync()).GetProperty("errors").EnumerateArray().Select(Error).Should().Equal((0, "taxAmt", "10", "BC-E-545", ""));
    }

    [Fact, Trait("Id", "BC-UT-545"), Trait("Rule", "BC-BR-545")]
    public async Task PurchaseOrder_WithALineTaxAmount_Returns400BcE545()
    {
        var client = await factory.AdminAsync();
        var request = new SavePurchaseOrderRequest(
            1, Today, "USD", null, null, null, null, null, null, null, [new(null, 1, null, 1m, 10m, 0m, null, null, null) { TaxAmt = 0.8m }], null);

        using var response = await client.PostAsJsonAsync(PurchaseOrderRoutes.Base, request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.ReadProblemAsync()).GetProperty("errors").EnumerateArray().Select(Error).Should().Equal((1, "taxAmt", "0.8", "BC-E-545", ""));
    }

    [Fact, Trait("Id", "BC-UT-545"), Trait("Rule", "BC-BR-545")]
    public async Task SalesOrder_WithALineTaxAmount_Returns400BcE545_WithTheOtherCellErrors()
    {
        var client = await factory.AdminAsync();
        var request = new SaveSalesOrderRequest(
            1, Today, null, null, null, null, null, "REP", null, null, null, null, null, null, null, null, "10001", null, null, null,
            new string('r', 201), [new(null, 1, null, 1m, 10m, null, null) { TaxAmt = 0.8m }], null);

        using var response = await client.PostAsJsonAsync(SalesOrderRoutes.Base, request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.ReadProblemAsync()).GetProperty("errors").EnumerateArray().Select(Error).Should().Equal(
            (0, "remarks", new string('r', 201), "Validation.MaxLength", "200"),
            (1, "taxAmt", "0.8", "BC-E-545", ""));
    }

    private static SaveSalesInvoiceRequest Invoice(IReadOnlyList<SaveSalesInvoiceLineRequest> lines) => new(
        1, Today, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, lines, null);

    private static SaveSalesInvoiceLineRequest Line() => new(null, 1, null, 1m, 10m, null, null, null, null, null, null, null);

    private static (int Row, string? Column, string? Value, string? Reason, string Args) Error(JsonElement e) => (
        e.GetProperty("row").GetInt32(), e.GetProperty("column").GetString(), e.GetProperty("value").GetString(),
        e.GetProperty("reason").GetString(), string.Join(",", e.GetProperty("args").EnumerateArray().Select(a => a.ToString())));
}
