using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// GET /api/mm/reports/item-transactions (TASK-MM-037, MM-UC-025): the screen permission, the rows newest first and the
/// conditions. The rules are covered by ItemTransactionTests and on real PostgreSQL by ItemTransactionRepositoryTests.
/// </summary>
public class ItemTransactionApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Route = ItemTransactionRoutes.Base;

    [Fact, Trait("Id", "MM-UC-025-T07"), Trait("Id", "MM-UC-025-T02"), Trait("Rule", "MM-BR-819")]
    public async Task Rows_AreNewestFirst_InStockDirection()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<ItemTransactionRowDto>>($"{Route}?itemId=1&from=2026-11-01&to=2026-11-30");

        rows!.Select(r => (r.DocType, r.DocNo, r.WarehouseCode, r.Qty, r.Amount)).Should().Equal(
            ("TR", "TR-0001", "MAIN", -2m, 0m), ("TR", "TR-0001", "SUB", 2m, 0m), ("SH", "SH-0001", "MAIN", -3m, 60m),
            ("IV", "IV-0001", "MAIN", -3m, 60m), ("PO", "PO-0001", "MAIN", 10m, 100m));
    }

    [Fact, Trait("Id", "MM-UC-025-T08"), Trait("Rule", "MM-BR-819")]
    public async Task Period_IncludesBothDays()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<ItemTransactionRowDto>>($"{Route}?itemId=1&from=2026-11-10&to=2026-11-15");

        rows!.Select(r => r.DocType).Should().Equal("TR", "TR", "SH", "IV");
    }

    [Fact, Trait("Id", "MM-UT-819"), Trait("Rule", "MM-BR-819")]
    public async Task WithoutAnItem_Returns400_AndFromAfterTo_Returns400()
    {
        var client = await factory.AdminAsync();

        using var noItem = await client.GetAsync(Route);
        using var reversed = await client.GetAsync($"{Route}?itemId=1&from=2026-11-30&to=2026-11-01");

        noItem.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await noItem.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-005");
        reversed.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await reversed.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-002");
    }

    [Fact, Trait("Id", "MM-UT-819")]
    public async Task AnItemOfNoCompany_HasNoRows()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<ItemTransactionRowDto>>($"{Route}?itemId=99&from=2026-11-01&to=2026-11-30");

        rows.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { $"{Route}?itemId=1", $"{Route}{ItemTransactionRoutes.PdfSuffix}?itemId=1" })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
