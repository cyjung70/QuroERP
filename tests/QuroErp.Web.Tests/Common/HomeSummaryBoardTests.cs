using System.Globalization;
using Bunit;
using FluentAssertions;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Home;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages;

namespace QuroErp.Web.Tests.Common;

/// <summary>
/// Home phase 2: KPI cards and step waiting counts from GET /api/home/summary (TASK-CORE-039, app-shell.md 7). A null value (no
/// permission) hides its card or badge, cards open their screen, and a badge hides at 0 and shows 99+ above 99.
/// </summary>
public class HomeSummaryBoardTests : BunitContext
{
    private static readonly string[] FlowPaths =
    [
        "/mm/purchase-order", "/mm/goods-receipt", "/mm/supplier-invoice", "/mm/ap-payment",
        "/sd/sales-order", "/sd/shipment", "/sd/sales-invoice", "/sd/ar-receipt",
    ];

    private static readonly AuthMenu[] FlowMenus =
        [.. FlowPaths.Select((p, i) => new AuthMenu($"G9XX{i:00}", p, p, "mm", "G9XX", "Y", "P"))];

    private static readonly HomeStepCountsDto NoCounts = new(null, null, null, null, null, null, null);

    private static readonly HomePendingConfirmDto NoPending = new(null, null, null, null);

    private static readonly HomeSummaryDto Full = new(
        "KRW", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 12), 1_250_000m, new HomeOpenSalesOrdersDto(12, 3), 2,
        new HomeApOpenInvoicesDto(4, 335_050m), new HomeStepCountsDto(0, 5, 100, 99, 15, null, 1), NoPending);

    public HomeSummaryBoardTests()
    {
        UseCulture("ko");
        Services.AddWebLocalization();
        Services.AddCompanyTime();
    }

    private static void UseCulture(string name) =>
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(name);

    private IRenderedComponent<HomeBoard> RenderBoard(HomeSummaryDto? summary, IReadOnlyList<AuthMenu>? menus = null, int? decimals = 0) =>
        Render<HomeBoard>(p => p.Add(x => x.UserName, "Kim").Add(x => x.Menus, menus ?? FlowMenus)
            .Add(x => x.Summary, summary).Add(x => x.AmountDecimals, decimals));

    [Fact, Trait("Id", "CORE-039-WT-01")]
    public void Cards_ShowTheFourValues_AndEachLinksToItsScreen()
    {
        var home = RenderBoard(Full);

        home.FindAll("[data-testid=home-kpis] > a").Select(a => (a.GetAttribute("data-testid"), a.GetAttribute("href"))).Should().Equal(
            ("home-kpi-sales-order-amt", "/sd/sales-order"),
            ("home-kpi-open-sales-orders", "/sd/sales-order"),
            ("home-kpi-negative-stock", "/mm/report-item-list"),
            ("home-kpi-ap-open-invoices", "/mm/supplier-invoice"));
        Value(home, "home-kpi-sales-order-amt").Should().Be("1,250,000 KRW");
        home.Find("[data-testid=home-kpi-sales-order-amt] .home-kpi-label").TextContent.Should().Be("이번 달 수주 금액");
        Value(home, "home-kpi-open-sales-orders").Should().Be("15");
        home.Find("[data-testid=home-kpi-open-sales-orders] .home-kpi-detail").TextContent.Should().Be("입력 12 · 출하 중 3");
        Value(home, "home-kpi-negative-stock").Should().Be("2");
        Value(home, "home-kpi-ap-open-invoices").Should().Be("4");
        home.Find("[data-testid=home-kpi-ap-open-invoices] .home-kpi-detail").TextContent.Should().Be("335,050 KRW");
    }

    [Fact, Trait("Id", "CORE-039-WT-02")]
    public void ANullValue_HidesItsCard_AndAllNullHidesTheCardRow()
    {
        var some = RenderBoard(Full with { SalesOrderBaseAmt = null, OpenSalesOrders = null, ApOpenInvoices = null });
        var none = RenderBoard(new HomeSummaryDto("KRW", Full.PeriodFrom, Full.PeriodTo, null, null, null, null, NoCounts, NoPending));

        some.FindAll("[data-testid^=home-kpi-]").Select(e => e.GetAttribute("data-testid")).Should().Equal("home-kpi-negative-stock");
        none.FindAll("[data-testid=home-kpis]").Should().BeEmpty();
        none.FindAll(".home-step-count").Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-039-WT-03")]
    public void AUsdCompany_ShowsTwoDecimals_InEnglish()
    {
        UseCulture("en");

        var home = RenderBoard(Full with { BaseCurrencyCode = "USD", SalesOrderBaseAmt = 1_234.5m }, decimals: 2);

        Value(home, "home-kpi-sales-order-amt").Should().Be("1,234.50 USD");
        home.Find("[data-testid=home-kpi-sales-order-amt] .home-kpi-label").TextContent.Should().Be("Sales orders this month");
        home.Find("[data-testid=home-kpi-open-sales-orders] .home-kpi-detail").TextContent.Should().Be("Entered 12 · Shipping 3");
    }

    [Fact, Trait("Id", "CORE-039-WT-04")]
    public void StepBadges_HideAtZeroAndNull_ShowTheCount_And99PlusAbove99()
    {
        var home = RenderBoard(Full);

        home.FindAll(".home-step-count").Select(b => (b.GetAttribute("data-testid"), b.TextContent)).Should().Equal(
            ("home-step-goods-receipt-count", "5"),
            ("home-step-supplier-invoice-count", "99+"),
            ("home-step-ap-payment-count", "99"),
            ("home-step-shipment-count", "15"),
            ("home-step-ar-receipt-count", "1"));
        home.Find("[data-testid=home-step-supplier-invoice-count]").GetAttribute("title").Should().Be("대기 100건");
        // The badge sits in the step link; the sales order step has no count
        home.Find("[data-testid=home-step-goods-receipt]").QuerySelector(".home-step-count").Should().NotBeNull();
        home.FindAll("[data-testid=home-step-sales-order-count], [data-testid=home-step-purchase-order-count]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-039-WT-05")]
    public void AStepWithoutPermission_ShowsNoBadge()
    {
        var home = RenderBoard(Full, [FlowMenus[1]]);

        home.FindAll(".home-step-count").Select(b => b.GetAttribute("data-testid")).Should().Equal("home-step-goods-receipt-count");
    }

    [Theory, Trait("Id", "CORE-039-UT-11")]
    [InlineData(null, null)]
    [InlineData(0, null)]
    [InlineData(1, "1")]
    [InlineData(99, "99")]
    [InlineData(100, "99+")]
    [InlineData(12345, "99+")]
    public void BadgeText_IsNoneAtZero_TheNumberUpTo99_Then99Plus(int? count, string? expected)
    {
        HomeSteps.BadgeText(count).Should().Be(expected);
    }

    private static string Value(IRenderedComponent<HomeBoard> home, string testId) =>
        home.Find($"[data-testid={testId}] .home-kpi-value").TextContent;
}
