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

/// <summary>
/// Monthly average sales screen /sd/report-monthly-average-sales (SD-UC-023, SD-UC-024, TASK-SD-028, TASK-SD-029) against a fake
/// API.
/// </summary>
public class MonthlyAverageSalesScreenTests : BunitContext
{
    private static readonly string Today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public MonthlyAverageSalesScreenTests()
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
        Services.AddHttpClient<MonthlyAverageSalesApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UC-023-T02"), Trait("Rule", "SD-BR-967")]
    public void Summary_SendsTodayAsTheReportDate_AndShowsOneRowPerClass_WithQtyAndAmountDecimals()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-monthly-average-sales-search-cur-dt]").GetAttribute("value").Should().Be(Today);
        page.FindAll("[data-testid=report-monthly-average-sales-search-item-class]").Should().BeEmpty();

        page.Find("[data-testid=report-monthly-average-sales-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/api/sd/reports/monthly-average-sales?curDt={Today}");
        Grid(page).Column("itemClass").Should().Equal("FR", "HW");
        Grid(page).Text(1, "avgQty").Should().Be("6.000");
        Grid(page).Text(1, "avgAmt").Should().Be("53.00");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "품목군", "올해 수량", "올해 금액", "월 평균 수량", "월 평균 금액", "2주 수량", "2주 금액", "1개월 수량", "1개월 금액", "2개월 수량",
            "2개월 금액", "3개월 수량", "3개월 금액", "1년 수량", "1년 금액", "열기");
        Grid(page).Headers.Select(h => h.Title).Should().NotContain("품목 코드");
    }

    [Fact, Trait("Id", "SD-UT-968"), Trait("Rule", "SD-BR-968")]
    public void OpeningAClassRow_ShowsItsItems_WithTheSameReportDate()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-monthly-average-sales-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));

        Grid(page).Click(1, QuroMultiGrid<MonthlyAverageSalesRow>.OpenField);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        page.WaitForAssertion(() => _api.Queries.Last().Should().Be($"/api/sd/reports/monthly-average-sales-detail?curDt={Today}&itemClass=HW"));
        page.Find("[data-testid=report-monthly-average-sales-search-detail]").HasAttribute("checked").Should().BeTrue();
        page.Find("[data-testid=report-monthly-average-sales-search-item-class]").GetAttribute("value").Should().Be("HW");
        Grid(page).Column("itemCd").Should().Equal("BOLT", "NUT");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("품목 코드", "품목 이름", "올해 수량", "1년 금액");
        Grid(page).Headers.Select(h => h.Title).Should().NotContain(["품목군", "열기"]);
    }

    [Fact, Trait("Id", "SD-UT-968"), Trait("Rule", "SD-BR-968")]
    public void ShowDetail_NeedsAnItemClass_AndTurningItOff_GoesBackToTheClasses()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-monthly-average-sales-search-detail]").Change(true);
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-monthly-average-sales-search-item-class] option").Should().HaveCountGreaterThan(1));

        page.Find("[data-testid=report-monthly-average-sales-toolbar-search]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-monthly-average-sales-message]").TextContent.Should().Contain("품목군"));
        _api.Queries.Should().BeEmpty();

        page.Find("[data-testid=report-monthly-average-sales-search-item-class]").Change("HW");
        page.Find("[data-testid=report-monthly-average-sales-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/api/sd/reports/monthly-average-sales-detail?curDt={Today}&itemClass=HW");

        page.Find("[data-testid=report-monthly-average-sales-search-detail]").Change(false);

        page.WaitForAssertion(() => _api.Queries.Last().Should().Be($"/api/sd/reports/monthly-average-sales?curDt={Today}"));
        page.FindAll("[data-testid=report-monthly-average-sales-search-item-class]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-969")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-monthly-average-sales-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-monthly-average-sales-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        page.Find("[data-testid=report-monthly-average-sales-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        page.Find("[data-testid=report-monthly-average-sales-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/monthly-average-sales.pdf?curDt={Today}"));
        page.FindAll("[data-testid=report-monthly-average-sales-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        page.Find("[data-testid=report-monthly-average-sales-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(["Item Class", "This Year Qty", "Monthly Avg Amount", "2W Qty", "1Y Amount", "Open"]);
        page.Markup.Should().Contain("Monthly Average Sales").And.Contain("Show Detail").And.Contain("Report Date");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-monthly-average-sales-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Click(0, QuroMultiGrid<MonthlyAverageSalesRow>.OpenField);
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-monthly-average-sales-search-item-class]").Should().NotBeEmpty());

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-monthly-average-sales(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<MonthlyAverageSalesReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<MonthlyAverageSalesReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-monthly-average-sales-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<MonthlyAverageSalesRow> Grid(IRenderedComponent<MonthlyAverageSalesReport> page) =>
        page.DataGrid<MonthlyAverageSalesRow, MonthlyAverageSalesReport>("report-monthly-average-sales-grid");

    /// <summary>Item classes FR and HW; HW has BOLT and NUT. SD qty 3 decimals, USD 2.</summary>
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
                    "ITEM_CLASS" => new CodeItemDto[] { new("FR", "과일"), new("HW", "철물") },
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
            if (path == "/" + MonthlyAverageSalesRoutes.Summary)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new List<MonthlyAverageSalesRowDto>
                {
                    new("FR", null, null, null, 1m, 5m, 1m, 5m, 1m, 5m, 1m, 5m, 1m, 5m, 1m, 5m, 1m, 5m),
                    new("HW", null, null, null, 12m, 106m, 6m, 53m, 2m, 20m, 3m, 30m, 4m, 40m, 5m, 50m, 12m, 106m),
                }));
            }
            if (path == "/" + MonthlyAverageSalesRoutes.Detail)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new List<MonthlyAverageSalesRowDto>
                {
                    new("HW", 1, "BOLT", "Hex Bolt", 10m, 100m, 5m, 50m, 2m, 20m, 3m, 30m, 4m, 40m, 5m, 50m, 10m, 100m),
                    new("HW", 2, "NUT", "Nut", 2m, 6m, 1m, 3m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 2m, 6m),
                }));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
