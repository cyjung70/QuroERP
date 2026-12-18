using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Common.Home;
using QuroErp.Application.Bc.Roles;
using QuroErp.Contracts.Common.Home;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Common.Home;

/// <summary>
/// GET /api/home/summary (TASK-CORE-039, app-shell.md 7.1): every signed-in user may call it, each value is null without its
/// screen, the period is this month in the company time zone and amounts keep the base currency decimals (KRW here). The rules are
/// covered by HomeSummaryServiceTests and the SQL on real PostgreSQL by HomeSummaryRepositoryTests.
/// </summary>
public class HomeSummaryApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private InMemoryHomeSummaryRepository Repository =>
        (InMemoryHomeSummaryRepository)factory.Services.GetRequiredService<IHomeSummaryRepository>();

    [Fact, Trait("Id", "CORE-039-AT-01")]
    public async Task Admin_GetsEveryCardAndStepCount_InTheBaseCurrencyDecimals()
    {
        var client = await factory.AdminAsync();

        var summary = await client.GetFromJsonAsync<HomeSummaryDto>(HomeRoutes.Summary);

        summary!.BaseCurrencyCode.Should().Be("KRW");
        // KRW has no decimals: 1,250,000.4 → 1,250,000; the USD invoice's balance is its share of the stored base total
        summary.SalesOrderBaseAmt.Should().Be(1_250_000m);
        summary.OpenSalesOrders.Should().Be(new HomeOpenSalesOrdersDto(12, 3));
        summary.NegativeStock.Should().Be(2);
        summary.ApOpenInvoices.Should().Be(new HomeApOpenInvoicesDto(2, 335_050m));
        summary.Steps.Should().Be(new HomeStepCountsDto(1, 4, 0, 2, 15, 7, 120));
        summary.PendingConfirm.Should().Be(new HomePendingConfirmDto(12, 3, 7, 2));
    }

    [Fact, Trait("Id", "CORE-039-AT-02")]
    public async Task ThePeriod_IsTheFirstOfThisMonthToToday_InTheCompanyTimeZone()
    {
        var client = await factory.AdminAsync();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Seoul")).DateTime);

        var summary = await client.GetFromJsonAsync<HomeSummaryDto>(HomeRoutes.Summary);

        (summary!.PeriodFrom, summary.PeriodTo).Should().Be((new DateOnly(today.Year, today.Month, 1), today));
        Repository.LastPeriod.Should().Be((summary.PeriodFrom, summary.PeriodTo));
    }

    [Fact, Trait("Id", "CORE-039-AT-03")]
    public async Task TheJson_UsesTheSpecFieldNames_WithTheOpenOrdersByStatusCode()
    {
        var client = await factory.AdminAsync();

        var json = await client.GetFromJsonAsync<JsonElement>(HomeRoutes.Summary);

        json.EnumerateObject().Select(p => p.Name).Should().Equal(
            "baseCurrencyCode", "periodFrom", "periodTo", "salesOrderBaseAmt", "openSalesOrders", "negativeStock", "apOpenInvoices", "steps",
            "pendingConfirm");
        json.GetProperty("pendingConfirm").EnumerateObject().Select(p => p.Name).Should().Equal(
            "salesOrders", "shipments", "goodsReceipts", "supplierInvoices");
        json.GetProperty("openSalesOrders").GetProperty("SO").GetInt32().Should().Be(12);
        json.GetProperty("openSalesOrders").GetProperty("RE").GetInt32().Should().Be(3);
        json.GetProperty("apOpenInvoices").GetProperty("count").GetInt32().Should().Be(2);
        json.GetProperty("steps").GetProperty("arReceipt").GetInt32().Should().Be(120);
    }

    [Fact, Trait("Id", "CORE-039-AT-04"), Trait("Id", "BC-UT-214")]
    public async Task ARoleWithoutTheScreens_Gets200_WithEveryValueNull()
    {
        // The API key's role (manager) has no menu
        using var response = await factory.NonAdmin().GetAsync(HomeRoutes.Summary);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var summary = (await response.Content.ReadFromJsonAsync<HomeSummaryDto>())!;
        summary.SalesOrderBaseAmt.Should().BeNull();
        summary.OpenSalesOrders.Should().BeNull();
        summary.NegativeStock.Should().BeNull();
        summary.ApOpenInvoices.Should().BeNull();
        summary.Steps.Should().Be(new HomeStepCountsDto(null, null, null, null, null, null, null));
        summary.PendingConfirm.Should().Be(new HomePendingConfirmDto(null, null, null, null));
        summary.BaseCurrencyCode.Should().Be("KRW");
    }

    [Fact, Trait("Id", "CORE-039-AT-05"), Trait("Id", "BC-UT-214")]
    public async Task ARoleWithSomeScreens_GetsOnlyTheirValues()
    {
        await using var fresh = new ApiFactory();
        fresh.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.ItemListReport, false)));
        fresh.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.ArReceipt, true)));

        var summary = await fresh.NonAdmin().GetFromJsonAsync<HomeSummaryDto>(HomeRoutes.Summary);

        summary!.NegativeStock.Should().Be(2);
        summary.SalesOrderBaseAmt.Should().BeNull();
        summary.OpenSalesOrders.Should().BeNull();
        summary.ApOpenInvoices.Should().BeNull();
        summary.Steps.Should().Be(new HomeStepCountsDto(null, null, null, null, null, null, 120));
        summary.PendingConfirm.Should().Be(new HomePendingConfirmDto(null, null, null, null));
    }

    [Fact, Trait("Id", "BC-UT-611")]
    public async Task PendingConfirm_ShowsOnlyTheDocumentsWhoseScreenTheRoleHas()
    {
        await using var fresh = new ApiFactory();
        fresh.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.SalesOrder, false)));
        fresh.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.GoodsReceipt, true)));

        var summary = await fresh.NonAdmin().GetFromJsonAsync<HomeSummaryDto>(HomeRoutes.Summary);

        summary!.PendingConfirm.Should().Be(new HomePendingConfirmDto(12, null, 7, null));
    }

    [Fact, Trait("Id", "CORE-039-AT-06")]
    public async Task WithoutSignIn_Returns401()
    {
        (await factory.CreateClient().GetAsync(HomeRoutes.Summary)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
