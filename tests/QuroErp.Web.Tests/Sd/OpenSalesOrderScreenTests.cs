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

/// <summary>Open sales order screen /sd/report-open-sales-order (SD-UC-006, SD-UC-007, TASK-SD-011) against a fake API.</summary>
public class OpenSalesOrderScreenTests : BunitContext
{
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string Today = TodayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly string WeekAgo = TodayDate.AddDays(-7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public OpenSalesOrderScreenTests()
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
        Services.AddHttpClient<OpenSalesOrderApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UC-006-T02"), Trait("Rule", "SD-BR-960")]
    public void Summary_SendsTheLast7DaysAndTheNameInUpperCase_AndShowsOneRowPerCustomer()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-open-sales-order-search-from-dt]").GetAttribute("value").Should().Be(WeekAgo);
        page.Find("[data-testid=report-open-sales-order-search-to-dt]").GetAttribute("value").Should().Be(Today);

        page.Field("report-open-sales-order-search-c-name").Change("al");
        page.Find("[data-testid=report-open-sales-order-toolbar-search]").Click();

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/api/sd/reports/open-sales-order?fromDt={WeekAgo}&toDt={Today}&cName=AL");
        Summary(page).Column("cName").Should().Equal("ALPHA TRADING", "BETA STORES");
        Summary(page).Text(0, "remainAmt").Should().Be("600.00");
        Summary(page).Headers.Select(h => h.Title).Should().ContainInOrder("고객", "수주 금액", "출하 금액", "남은 금액", "열기");
    }

    [Fact, Trait("Id", "SD-UT-961"), Trait("Rule", "SD-BR-961")]
    public void OpeningACustomerRow_ShowsThatCustomersDetail_WithTheSameConditions()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-open-sales-order-toolbar-search]").Click();
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(2));

        Summary(page).Click(1, QuroMultiGrid<OpenSalesOrderRow>.OpenField);

        page.WaitForAssertion(() => Detail(page).Rows.Should().HaveCount(1));
        _api.Queries.Last().Should().Be($"/api/sd/reports/open-sales-order-detail?fromDt={WeekAgo}&toDt={Today}&customerId=20");
        page.Find("[data-testid=report-open-sales-order-search-detail]").HasAttribute("checked").Should().BeTrue();
        page.Field("report-open-sales-order-search-customer").Value.Should().Be("BETA STORES");
        Detail(page).Text(0, "soNo").Should().Be("SO0000002");
        Detail(page).Text(0, "remainQty").Should().Be("1.000");
        Detail(page).Text(0, "soPrc").Should().Be("30.0000");
        Detail(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "고객", "품목 코드", "품목 이름", "수주 번호", "수주일", "납기일", "수주 수량", "출하 수량", "남은 수량", "단가", "통화", "남은 금액");
    }

    [Fact, Trait("Id", "SD-UT-961"), Trait("Rule", "SD-BR-961")]
    public void ShowDetailAlone_ShowsEveryCustomer_AndTurningItOff_GoesBackToTheCustomers()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=report-open-sales-order-search-detail]").Change(true);

        page.WaitForAssertion(() => Detail(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/api/sd/reports/open-sales-order-detail?fromDt={WeekAgo}&toDt={Today}");
        page.FindAll("[data-testid=report-open-sales-order-search-customer]").Should().BeEmpty();

        page.Find("[data-testid=report-open-sales-order-search-detail]").Change(false);

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(2));
        _api.Queries.Last().Should().Be($"/api/sd/reports/open-sales-order?fromDt={WeekAgo}&toDt={Today}");
    }

    [Fact, Trait("Id", "SD-UT-960"), Trait("Rule", "SD-BR-960")]
    public void ADate_IsRequired()
    {
        var page = RenderAs("admin");
        page.Field("report-open-sales-order-search-from-dt").Change("");

        page.Find("[data-testid=report-open-sales-order-toolbar-search]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=report-open-sales-order-message]").TextContent.Should().Contain("수주일 시작"));
        _api.Queries.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-969")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-open-sales-order-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-open-sales-order-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        page.Find("[data-testid=report-open-sales-order-toolbar-search]").Click();
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(2));
        page.Field("report-open-sales-order-search-c-name").Change("be");
        page.Find("[data-testid=report-open-sales-order-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/open-sales-order.pdf?fromDt={WeekAgo}&toDt={Today}"));
        page.FindAll("[data-testid=report-open-sales-order-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        page.Find("[data-testid=report-open-sales-order-toolbar-search]").Click();

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(2));
        Summary(page).Headers.Select(h => h.Title).Should().Contain(["Customer", "SO Amount", "Shipped Amount", "Remaining Amount", "Open"]);
        page.Markup.Should().Contain("Open Sales Orders").And.Contain("Show Detail").And.Contain("SO Date From");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-open-sales-order-toolbar-search]").Click();
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(2));
        Summary(page).Click(0, QuroMultiGrid<OpenSalesOrderRow>.OpenField);
        page.WaitForAssertion(() => Detail(page).Rows.Should().HaveCount(1));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-open-sales-order(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<OpenSalesOrderReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<OpenSalesOrderReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-open-sales-order-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<OpenSalesOrderRow> Summary(IRenderedComponent<OpenSalesOrderReport> page) =>
        page.DataGrid<OpenSalesOrderRow, OpenSalesOrderReport>("report-open-sales-order-grid");

    private static DataGridPage<OpenSalesOrderDetailRow> Detail(IRenderedComponent<OpenSalesOrderReport> page) =>
        page.DataGrid<OpenSalesOrderDetailRow, OpenSalesOrderReport>("report-open-sales-order-grid");

    /// <summary>ALPHA TRADING (10) and BETA STORES (20); SD qty 3 decimals, SD price 4, USD 2.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public List<string> Queries { get; } = [];

        public List<string> Files { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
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
            if (path == "/" + OpenSalesOrderRoutes.Summary)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new List<OpenSalesOrderRowDto>
                {
                    new(10, "ALPHA TRADING", 1000m, 400m, 600m),
                    new(20, "BETA STORES", 30m, 0m, 30m),
                }));
            }
            if (path == "/" + OpenSalesOrderRoutes.Detail)
            {
                Queries.Add(uri.PathAndQuery);
                var beta = new OpenSalesOrderDetailRowDto(
                    2, 20, "BETA STORES", "NUT", "Nut", "SO0000002", TodayDate, null, 1m, 0m, 1m, 30m, "USD", 30m);
                var alpha = new OpenSalesOrderDetailRowDto(
                    1, 10, "ALPHA TRADING", "BOLT", "Hex Bolt", "SO0000001", TodayDate, TodayDate.AddDays(14), 10m, 4m, 6m, 100m, "USD", 600m);
                return Task.FromResult(Json(uri.Query.Contains("customerId=20", StringComparison.Ordinal)
                    ? new List<OpenSalesOrderDetailRowDto> { beta }
                    : uri.Query.Contains("customerId=10", StringComparison.Ordinal) ? [alpha] : [alpha, beta]));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
