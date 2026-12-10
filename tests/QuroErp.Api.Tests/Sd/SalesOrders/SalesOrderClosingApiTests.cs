using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Sd.SalesOrders;

namespace QuroErp.Api.Tests.Sd.SalesOrders;

/// <summary>
/// /api/sd/sales-order-closing (TASK-SD-009, SD-UC-005): close a period, list the closings, cancel the last one, and the screen
/// permission (BC-BR-214). The rules are covered by SalesOrderClosingTests and the SQL by SalesOrderClosingRepositoryTests on real
/// PostgreSQL. Each test uses its own host, so the closings of one test do not reach another.
/// </summary>
public class SalesOrderClosingApiTests
{
    private const string Base = SalesOrderClosingRoutes.Base;
    private const string Close = Base + "/" + SalesOrderClosingRoutes.Close;
    private const string Cancel = Base + "/" + SalesOrderClosingRoutes.Cancel;

    private static readonly DateOnly Nov1 = new(2026, 11, 1);
    private static readonly DateOnly Nov30 = new(2026, 11, 30);

    [Fact, Trait("Id", "SD-UC-005-T01"), Trait("Id", "SD-UT-013"), Trait("Rule", "SD-BR-013")]
    public async Task Close_SetsTheOrdersOfThePeriodToCl_AndRecordsTheClosing()
    {
        await using var factory = new ApiFactory();
        var orders = factory.SalesOrderClosings;
        orders.AddOrder(1, Nov1, "SO", (10m, 0m));
        orders.AddOrder(2, Nov30, "RE", (10m, 4m));
        orders.AddOrder(3, new(2026, 11, 15), "CL", (10m, 10m));
        orders.AddOrder(4, new(2026, 12, 1), "SO", (10m, 0m));
        var client = await factory.AdminAsync();

        using var response = await client.PostAsJsonAsync(Close, new CloseSalesOrdersRequest(null, Nov30));
        var result = await response.Content.ReadFromJsonAsync<CloseSalesOrdersResult>();
        var list = await client.GetFromJsonAsync<List<SalesOrderClosingDto>>(Base);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        result!.ClosedCount.Should().Be(2);
        new[] { 1L, 2, 3, 4 }.Select(orders.StatusOf).Should().Equal("CL", "CL", "CL", "SO");
        list!.Should().ContainSingle().Which.Should().Be(new SalesOrderClosingDto(result.ClosingId, null, Nov30, list[0].CreatedAt, ApiFactory.UserId));
    }

    [Fact, Trait("Id", "SD-UC-005-T01"), Trait("Id", "SD-UT-013"), Trait("Rule", "SD-BR-013")]
    public async Task Close_TheNextPeriod_StartsTheDayAfterTheLastClosing_AndTheListIsLatestFirst()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();
        await client.PostAsJsonAsync(Close, new CloseSalesOrdersRequest(null, new(2026, 10, 31)));

        using var next = await client.PostAsJsonAsync(Close, new CloseSalesOrdersRequest(Nov1, Nov30));
        var list = await client.GetFromJsonAsync<List<SalesOrderClosingDto>>(Base);

        next.StatusCode.Should().Be(HttpStatusCode.OK);
        list!.Select(c => (c.FromDt, c.CloseDt)).Should().Equal(((DateOnly?)Nov1, Nov30), (null, new DateOnly(2026, 10, 31)));
    }

    [Fact, Trait("Id", "SD-UC-005-T02")]
    public async Task Close_WithoutACloseDate_Returns422_AndClosesNothing()
    {
        await using var factory = new ApiFactory();
        factory.SalesOrderClosings.AddOrder(1, Nov1, "SO");
        var client = await factory.AdminAsync();

        using var response = await client.PostAsJsonAsync(Close, new CloseSalesOrdersRequest(Nov1, null));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var problem = await response.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be("Common-E-005");
        problem.GetProperty("args")[0].GetString().Should().Be("closeDt");
        factory.SalesOrderClosings.StatusOf(1).Should().Be("SO");
        factory.SalesOrderClosings.ClosingCount.Should().Be(0);
    }

    [Fact, Trait("Id", "SD-UC-005-T04"), Trait("Id", "SD-UT-013"), Trait("Rule", "SD-BR-013")]
    public async Task Close_APeriodThatDoesNotFollowTheLastClosing_Returns422_SdE013()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();
        await client.PostAsJsonAsync(Close, new CloseSalesOrdersRequest(null, Nov30));

        using var overlap = await client.PostAsJsonAsync(Close, new CloseSalesOrdersRequest(Nov1, new(2026, 12, 31)));
        using var backwards = await client.PostAsJsonAsync(Close, new CloseSalesOrdersRequest(new(2026, 12, 1), Nov30));

        overlap.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var problem = await overlap.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be("SD-E-013");
        problem.GetProperty("args")[2].GetString().Should().Be("2026-12-01");
        backwards.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        factory.SalesOrderClosings.ClosingCount.Should().Be(1);
    }

    [Fact, Trait("Id", "SD-UT-014"), Trait("Rule", "SD-BR-014")]
    public async Task Cancel_ReopensTheOrdersByShippedQty_AndRemovesTheClosing()
    {
        await using var factory = new ApiFactory();
        var orders = factory.SalesOrderClosings;
        orders.AddOrder(1, Nov1, "SO", (10m, 0m));
        orders.AddOrder(2, Nov1, "RE", (10m, 4m));
        orders.AddOrder(3, Nov1, "CL", (10m, 10m));
        var client = await factory.AdminAsync();
        var closing = await (await client.PostAsJsonAsync(Close, new CloseSalesOrdersRequest(null, Nov30)))
            .Content.ReadFromJsonAsync<CloseSalesOrdersResult>();

        using var response = await client.PostAsJsonAsync(Cancel, new CancelSalesOrderClosingRequest(closing!.ClosingId));
        var result = await response.Content.ReadFromJsonAsync<CancelSalesOrderClosingResult>();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        result!.ReopenedCount.Should().Be(2);
        new[] { 1L, 2, 3 }.Select(orders.StatusOf).Should().Equal("SO", "RE", "CL");
        (await client.GetFromJsonAsync<List<SalesOrderClosingDto>>(Base)).Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-005-T03"), Trait("Id", "SD-UT-014"), Trait("Rule", "SD-BR-014")]
    public async Task Cancel_OfAClosingThatIsNotTheLast_Returns409_AndChangesNothing()
    {
        await using var factory = new ApiFactory();
        var orders = factory.SalesOrderClosings;
        orders.AddOrder(1, new(2026, 10, 15), "SO");
        var client = await factory.AdminAsync();
        var october = await (await client.PostAsJsonAsync(Close, new CloseSalesOrdersRequest(null, new(2026, 10, 31))))
            .Content.ReadFromJsonAsync<CloseSalesOrdersResult>();
        await client.PostAsJsonAsync(Close, new CloseSalesOrdersRequest(Nov1, Nov30));

        using var response = await client.PostAsJsonAsync(Cancel, new CancelSalesOrderClosingRequest(october!.ClosingId));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await response.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be("SD-E-014");
        problem.GetProperty("args")[0].GetString().Should().Be("2026-11-30");
        orders.StatusOf(1).Should().Be("CL");
        orders.ClosingCount.Should().Be(2);
    }

    [Fact, Trait("Id", "SD-UC-005-T02"), Trait("Id", "SD-UC-005-T04")]
    public async Task Cancel_WithoutAClosing_Returns422_AndOfAnUnknownClosing_Returns404()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var missing = await client.PostAsJsonAsync(Cancel, new CancelSalesOrderClosingRequest(null));
        using var unknown = await client.PostAsJsonAsync(Cancel, new CancelSalesOrderClosingRequest(999));

        missing.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await missing.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-005");
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await unknown.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-006");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        await using var factory = new ApiFactory();
        factory.SalesOrderClosings.AddOrder(1, Nov1, "SO");
        var client = factory.NonAdmin();

        var responses = new[]
        {
            await client.GetAsync(Base),
            await client.PostAsJsonAsync(Close, new CloseSalesOrdersRequest(null, Nov30)),
            await client.PostAsJsonAsync(Cancel, new CancelSalesOrderClosingRequest(1)),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Forbidden);
        (await factory.CreateClient().GetAsync(Base)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        factory.SalesOrderClosings.StatusOf(1).Should().Be("SO");
    }
}
