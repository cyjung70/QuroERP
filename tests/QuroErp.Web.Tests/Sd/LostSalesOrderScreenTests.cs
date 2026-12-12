using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Pages.Sd.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.Reports;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>Lost sales order screen /sd/report-lost-sales-order (SD-UC-008, SD-UC-009, TASK-SD-013) against a fake API.</summary>
public class LostSalesOrderScreenTests : BunitContext
{
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string Today = TodayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly string WeekAgo = TodayDate.AddDays(-7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly string Defaults = $"itemType=INVENTORY&validFlag=Y&fromDt={WeekAgo}&toDt={Today}";

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public LostSalesOrderScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddSingleton<IQuroConfirm>(new FakeConfirm());
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(Configure);
        Services.AddHttpClient<LostSalesOrderApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UC-008-T02"), Trait("Rule", "SD-BR-962")]
    public void Summary_SendsTheDefaultConditions_AndShowsOneRowPerItemClass()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-lost-sales-order-search-from-dt]").GetAttribute("value").Should().Be(WeekAgo);
        page.Find("[data-testid=report-lost-sales-order-search-to-dt]").GetAttribute("value").Should().Be(Today);
        page.Find("[data-testid=report-lost-sales-order-search-item-cd]").HasAttribute("readonly").Should().BeTrue();

        page.Find("[data-testid=report-lost-sales-order-toolbar-search]").Click();

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/api/sd/reports/lost-sales-order?{Defaults}");
        Summary(page).Column("itemClass").Should().Equal("EL", "HW");
        Summary(page).Text(1, "lostQty").Should().Be("6.000");
        Summary(page).Text(1, "lostAmt").Should().Be("600.00");
        Summary(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "품목군", "수주 수량", "수주 금액", "출하 수량", "출하 금액", "실주 수량", "실주 금액", "열기");
    }

    [Fact, Trait("Id", "SD-UT-963"), Trait("Rule", "SD-BR-963")]
    public void OpeningAnItemClassRow_ShowsThatClassesDetail_WithTheSameConditions()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-lost-sales-order-toolbar-search]").Click();
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(2));

        Summary(page).Click(1, QuroMultiGrid<LostSalesOrderRow>.OpenField);

        page.WaitForAssertion(() => Detail(page).Rows.Should().HaveCount(1));
        _api.Queries.Last().Should().Be($"/api/sd/reports/lost-sales-order-detail?itemType=INVENTORY&itemClass=HW&validFlag=Y&fromDt={WeekAgo}&toDt={Today}");
        page.Find("[data-testid=report-lost-sales-order-search-detail]").HasAttribute("checked").Should().BeTrue();
        page.Find("[data-testid=report-lost-sales-order-search-item-class]").GetAttribute("value").Should().Be("HW");
        Detail(page).Text(0, "soNo").Should().Be("SO0000001");
        Detail(page).Text(0, "lostQty").Should().Be("6.000");
        Detail(page).Text(0, "soPrc").Should().Be("100.0000");
        Detail(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "품목군", "품목 코드", "품목 이름", "수주 번호", "고객", "수주일", "납기일", "현재고", "수주 수량", "출하 수량", "실주 수량", "단가", "통화",
            "실주 금액");
    }

    [Fact, Trait("Id", "SD-UT-963"), Trait("Rule", "SD-BR-963")]
    public void ShowDetailAlone_ShowsEveryClass_WithTheItemCodePrefix_AndTurningItOff_GoesBackToTheClasses()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=report-lost-sales-order-search-detail]").Change(true);
        page.WaitForAssertion(() => Detail(page).Rows.Should().HaveCount(2));
        page.Field("report-lost-sales-order-search-item-cd").Change("bo");
        page.Find("[data-testid=report-lost-sales-order-toolbar-search]").Click();

        page.WaitForAssertion(() => _api.Queries.Should().HaveCount(2));
        _api.Queries.Should().Equal(
            $"/api/sd/reports/lost-sales-order-detail?{Defaults}",
            $"/api/sd/reports/lost-sales-order-detail?{Defaults}&itemCd=BO");

        page.Find("[data-testid=report-lost-sales-order-search-detail]").Change(false);

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(2));
        _api.Queries.Last().Should().Be($"/api/sd/reports/lost-sales-order?{Defaults}");
    }

    [Fact, Trait("Id", "SD-UT-962"), Trait("Rule", "SD-BR-962")]
    public void ADate_IsRequired()
    {
        var page = RenderAs("admin");
        page.Field("report-lost-sales-order-search-to-dt").Change("");

        page.Find("[data-testid=report-lost-sales-order-toolbar-search]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=report-lost-sales-order-message]").TextContent.Should().Contain("수주일 끝"));
        _api.Queries.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-969")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-lost-sales-order-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-lost-sales-order-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        page.Find("[data-testid=report-lost-sales-order-toolbar-search]").Click();
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(2));
        page.Find("[data-testid=report-lost-sales-order-search-item-class]").Change("HW");
        page.Find("[data-testid=report-lost-sales-order-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/lost-sales-order.pdf?{Defaults}"));
        page.FindAll("[data-testid=report-lost-sales-order-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        page.Find("[data-testid=report-lost-sales-order-toolbar-search]").Click();

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(2));
        Summary(page).Headers.Select(h => h.Title).Should().Contain(["Item Class", "SO Qty", "Shipped Amount", "Lost Qty", "Lost Amount", "Open"]);
        page.Markup.Should().Contain("Lost Sales Orders").And.Contain("Show Detail").And.Contain("SO Date From");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-lost-sales-order-toolbar-search]").Click();
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(2));
        Summary(page).Click(1, QuroMultiGrid<LostSalesOrderRow>.OpenField);
        page.WaitForAssertion(() => Detail(page).Rows.Should().HaveCount(1));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-lost-sales-order(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<LostSalesOrderReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<LostSalesOrderReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-lost-sales-order-search-item-class] option").Should().HaveCountGreaterThan(1));
        return page;
    }

    private static DataGridPage<LostSalesOrderRow> Summary(IRenderedComponent<LostSalesOrderReport> page) =>
        page.DataGrid<LostSalesOrderRow, LostSalesOrderReport>("report-lost-sales-order-grid");

    private static DataGridPage<LostSalesOrderDetailRow> Detail(IRenderedComponent<LostSalesOrderReport> page) =>
        page.DataGrid<LostSalesOrderDetailRow, LostSalesOrderReport>("report-lost-sales-order-grid");

    /// <summary>Item classes EL and HW; SD qty 3 decimals, SD price 4, USD 2.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public List<string> Queries { get; } = [];

        public List<string> Files { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            if (path.StartsWith("/api/codes/", StringComparison.Ordinal))
            {
                return Task.FromResult(Json(path["/api/codes/".Length..] switch
                {
                    "ITEM_CLASS" => new CodeItemDto[] { new("EL", "전기"), new("HW", "철물") },
                    "ITEM_TYPE" => [new("INVENTORY", "재고"), new("SERVICE", "서비스")],
                    "DISPLAY_OPTIONS" => [new("Y", "사용"), new("N", "미사용"), new("ALL", "전체")],
                    _ => [],
                }));
            }
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Task.FromResult(Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US")], [new CountryDecimalDto("US", "SD", 4)],
                    [new DecimalSettingDto("SD", 3, "HALF_UP")])));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal) || path.EndsWith(".xlsx", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + LostSalesOrderRoutes.Summary)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new List<LostSalesOrderRowDto>
                {
                    new("EL", 2m, 60m, 0m, 0m, 2m, 60m),
                    new("HW", 10m, 1000m, 4m, 400m, 6m, 600m),
                }));
            }
            if (path == "/" + LostSalesOrderRoutes.Detail)
            {
                Queries.Add(uri.PathAndQuery);
                var cable = new LostSalesOrderDetailRowDto(
                    2, "EL", "CABLE", "Cable", "SO0000002", "BETA STORES", TodayDate, null, 0m, 2m, 0m, 2m, 30m, "USD", 60m);
                var bolt = new LostSalesOrderDetailRowDto(
                    1, "HW", "BOLT", "Hex Bolt", "SO0000001", "ALPHA TRADING", TodayDate, TodayDate.AddDays(14), 25m, 10m, 4m, 6m, 100m, "USD",
                    600m);
                return Task.FromResult(Json(uri.Query.Contains("itemClass=HW", StringComparison.Ordinal)
                    ? new List<LostSalesOrderDetailRowDto> { bolt }
                    : [cable, bolt]));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
