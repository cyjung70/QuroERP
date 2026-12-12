using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Application.Bc.Roles;
using QuroErp.Contracts.Mm.Inventory;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Mm.Inventory;

/// <summary>
/// Inventory month closing API (MM-UC-008): any signed-in caller reads; the calculation, a line edit and the confirm need Full Access on
/// the month closing screen, the cancel on the closing cancel screen (MM-UC-030, MM-BR-415). The company has no stock movement.
/// </summary>
public class InventoryClosingApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact, Trait("Id", "MM-UT-406"), Trait("Rule", "MM-BR-406")]
    public async Task Get_AnySignedInCaller_SeesNoClosedMonthAndNoTarget()
    {
        var dto = await factory.NonAdmin().GetFromJsonAsync<InventoryClosingDto>(InventoryClosingRoutes.Base);

        dto.Should().Be(new InventoryClosingDto(null, null, null, false));
        (await factory.CreateClient().GetAsync(InventoryClosingRoutes.Base)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact, Trait("Id", "MM-UT-401"), Trait("Rule", "MM-BR-401")]
    public async Task Calculate_WithoutMovements_Is422MmE401()
    {
        var client = await factory.AdminAsync();

        using var response = await client.PostAsJsonAsync(InventoryClosingRoutes.Calculate, new CalculateClosingRequest("2026-10"));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("MM-E-401");
    }

    [Fact, Trait("Id", "MM-UT-403"), Trait("Rule", "MM-BR-403")]
    public async Task Cancel_WithoutAClosedMonth_Is409_AndAnUnknownDocumentIs404()
    {
        var client = await factory.AdminAsync();

        using var cancel = await client.PostAsJsonAsync(InventoryClosingRoutes.Cancel, new CancelClosingRequest("2026-10"));
        using var missing = await client.GetAsync(InventoryClosingRoutes.CostAdjustments + "/999");

        cancel.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await cancel.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-004");
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetFromJsonAsync<List<CostAdjustmentSummaryDto>>(InventoryClosingRoutes.CostAdjustments + "?status=DRAFT")).Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UC-030-T01"), Trait("Id", "MM-UT-415"), Trait("Rule", "MM-BR-415"), Trait("Id", "BC-UT-214")]
    public async Task TheClosingScreen_DoesNotCancel_AndTheCancelScreen_DoesNotClose()
    {
        await using (var closing = Granted(ScreenPaths.InventoryClosing))
        {
            var client = closing.NonAdmin();
            (await client.PostAsJsonAsync(InventoryClosingRoutes.Calculate, new CalculateClosingRequest("2026-10"))).StatusCode
                .Should().Be(HttpStatusCode.UnprocessableEntity);
            (await client.PostAsJsonAsync(InventoryClosingRoutes.Cancel, new CancelClosingRequest("2026-10"))).StatusCode
                .Should().Be(HttpStatusCode.Forbidden);
        }

        await using var cancelling = Granted(ScreenPaths.InventoryClosingCancel);
        cancelling.InventoryClosing.CloseYearMonth = "202611";
        var other = cancelling.NonAdmin();
        (await other.PostAsJsonAsync(InventoryClosingRoutes.Calculate, new CalculateClosingRequest("2026-11"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await other.PostAsJsonAsync(InventoryClosingRoutes.Close, new CloseInventoryRequest("2026-11", 1))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await other.PutAsJsonAsync(InventoryClosingRoutes.CostAdjustments + "/1/lines/2", new UpdateCostAdjustmentLineRequest(1, "x", DateTimeOffset.UnixEpoch)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var cancelled = await other.PostAsJsonAsync(InventoryClosingRoutes.Cancel, new CancelClosingRequest("2026-10"));

        cancelled.StatusCode.Should().Be(HttpStatusCode.OK);
        (await cancelled.Content.ReadFromJsonAsync<CancelClosingResult>()).Should().Be(new CancelClosingResult("2026-10"));
        cancelling.InventoryClosing.CloseYearMonth.Should().BeNull("October was the only closed month");
        cancelling.InventoryClosing.CancelledMonths.Should().Equal("202610");
    }

    [Fact, Trait("Id", "MM-UT-403"), Trait("Id", "MM-UT-404"), Trait("Rule", "MM-BR-403"), Trait("Rule", "MM-BR-404")]
    public async Task Cancel_OfAMonthThatIsNotTheLastClosedOne_Is409CommonE004_AndChangesNothing()
    {
        await using var fresh = new ApiFactory();
        fresh.InventoryClosing.CloseYearMonth = "202611";
        var client = await fresh.AdminAsync();

        using var earlier = await client.PostAsJsonAsync(InventoryClosingRoutes.Cancel, new CancelClosingRequest("2026-09"));
        using var target = await client.PostAsJsonAsync(InventoryClosingRoutes.Cancel, new CancelClosingRequest("2026-11"));
        using var bad = await client.PostAsJsonAsync(InventoryClosingRoutes.Cancel, new CancelClosingRequest("10/2026"));

        earlier.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await earlier.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-004");
        target.StatusCode.Should().Be(HttpStatusCode.Conflict, "November is the next target month, not a closed one");
        (await target.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-004");
        bad.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await bad.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-002");
        fresh.InventoryClosing.CloseYearMonth.Should().Be("202611");
        fresh.InventoryClosing.CancelledMonths.Should().BeEmpty();
        (await client.GetFromJsonAsync<InventoryClosingDto>(InventoryClosingRoutes.Base))!.LastClosedMonth.Should().Be("2026-10");
    }

    // A fresh host whose API key role (manager) has Full Access on one screen
    private static ApiFactory Granted(string path)
    {
        var fresh = new ApiFactory();
        fresh.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(path, true)));
        return fresh;
    }
}
