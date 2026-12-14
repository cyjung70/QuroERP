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

/// <summary>AR aging screen /sd/report-ar-aging (SD-UC-032, SD-UC-033, TASK-SD-041) against a fake API.</summary>
public class ArAgingScreenTests : BunitContext
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public ArAgingScreenTests()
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
        Services.AddHttpClient<ArAgingApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-803"), Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public void Summary_SendsTodayAnd30Days_AndShowsTheCustomersThenTheCurrencyTotalsAndTheBaseTotal()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-ar-aging-search-cur-dt]").GetAttribute("value").Should().Be(Today);

        Search(page);

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        _api.Queries.Should().Equal($"/api/sd/reports/ar-aging?curDt={Today}&days=30");
        Summary(page).Column("cName").Should().Equal(
            "ALPHA TRADING", "ALPHA TRADING", "BETA STORES", "KRW 합계", "USD 합계", "기준 통화 합계 (USD)");
        Summary(page).Column("currencyCode").Should().Equal("KRW", "USD", "USD", "KRW", "USD", "USD");
        Summary(page).Text(1, "twoAmt").Should().Be("340.00");
        Summary(page).Text(5, "balAmt").Should().Be("1,369.00");
        Summary(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "통화", "고객", "매출채권 금액", "반제 금액", "잔액", "Current", "1–30", "31–60", "61–90", "90일 초과", "열기");
    }

    [Fact, Trait("Id", "SD-UT-802"), Trait("Rule", "SD-BR-802")]
    public void TheBucketDays_AreSent_AndTitleTheBucketColumns()
    {
        var page = RenderAs("admin");
        page.Field("report-ar-aging-search-days").Change("45");
        page.Find("[data-testid=report-ar-aging-search-currency-code]").Change("USD");

        Search(page);

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        _api.Queries.Should().Equal($"/api/sd/reports/ar-aging?curDt={Today}&days=45&currencyCode=USD");
        Summary(page).Headers.Select(h => h.Title).Should().ContainInOrder("Current", "1–45", "46–90", "91–135", "135일 초과");
    }

    [Theory, Trait("Id", "SD-UT-802"), Trait("Rule", "SD-BR-802")]
    [InlineData("0"), InlineData("366"), InlineData("2.5")]
    public void BucketDaysOutOfRange_ShowSDE802_WithoutAsking(string days)
    {
        var page = RenderAs("admin");
        page.Field("report-ar-aging-search-days").Change(days);

        Search(page);

        page.WaitForAssertion(() => page.Find("[data-testid=report-ar-aging-message]").TextContent.Should().Contain("구간 일수는 1에서 365"));
        _api.Queries.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-803"), Trait("Rule", "SD-BR-803")]
    public void OpeningACustomerRow_ShowsThatCustomersDocumentsOfItsCurrency()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));

        Summary(page).Click(1, QuroMultiGrid<ArAgingRow>.OpenField);

        page.WaitForAssertion(() => Detail(page).Rows.Should().HaveCount(4));
        _api.Queries.Last().Should().Be($"/api/sd/reports/ar-aging-detail?curDt={Today}&days=30&currencyCode=USD&customerId=10");
        page.Find("[data-testid=report-ar-aging-search-detail]").HasAttribute("checked").Should().BeTrue();
        page.Field("report-ar-aging-search-customer").Value.Should().Be("ALPHA TRADING");
        Detail(page).Column("typeName").Should().Equal("송장", "Credit Memo", "", "");
        Detail(page).Text(1, "balAmt").Should().Be("-20.00");
        Detail(page).Text(0, "days").Should().Be("34");
        Detail(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "통화", "고객", "유형", "송장일", "송장 번호", "만기일", "경과일", "매출채권 금액", "반제 금액", "잔액");
    }

    [Fact, Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public void OpeningACurrencyTotal_ShowsThatCurrency_AndTheBaseTotal_Everything()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));

        Summary(page).Click(3, QuroMultiGrid<ArAgingRow>.OpenField);

        page.WaitForAssertion(() => _api.Queries.Last().Should().Be($"/api/sd/reports/ar-aging-detail?curDt={Today}&days=30&currencyCode=KRW"));
        page.FindAll("[data-testid=report-ar-aging-search-customer]").Should().BeEmpty();

        page.Find("[data-testid=report-ar-aging-search-detail]").Change(false);
        page.Find("[data-testid=report-ar-aging-search-currency-code]").Change("");
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        Summary(page).Click(5, QuroMultiGrid<ArAgingRow>.OpenField);

        page.WaitForAssertion(() => _api.Queries.Last().Should().Be($"/api/sd/reports/ar-aging-detail?curDt={Today}&days=30"));
    }

    [Fact, Trait("Id", "SD-UT-803"), Trait("Rule", "SD-BR-803")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-ar-aging-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-ar-aging-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        page.Find("[data-testid=report-ar-aging-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/ar-aging.pdf?curDt={Today}&days=30"));
        page.FindAll("[data-testid=report-ar-aging-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        Summary(page).Headers.Select(h => h.Title).Should().Contain(["Currency", "Customer", "Balance Amount", "Current", "1–30", "Over 90", "Open"]);
        Summary(page).Column("cName").Should().Contain("Total in base currency (USD)");
        page.Markup.Should().Contain("AR Aging").And.Contain("Show Detail").And.Contain("Bucket Days");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        Summary(page).Click(0, QuroMultiGrid<ArAgingRow>.OpenField);
        page.WaitForAssertion(() => Detail(page).Rows.Should().NotBeEmpty());

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-ar-aging(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<ArAgingReport> page) => page.Find("[data-testid=report-ar-aging-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<ArAgingReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<ArAgingReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-ar-aging-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<ArAgingRow> Summary(IRenderedComponent<ArAgingReport> page) =>
        page.DataGrid<ArAgingRow, ArAgingReport>("report-ar-aging-grid");

    private static DataGridPage<ArAgingDetailRow> Detail(IRenderedComponent<ArAgingReport> page) =>
        page.DataGrid<ArAgingDetailRow, ArAgingReport>("report-ar-aging-grid");

    /// <summary>ALPHA TRADING (10) in KRW and USD, BETA STORES (20) in USD; USD 2 decimals, KRW 0; base USD.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly ArAgingAmountsDto AlphaUsd = new(500m, 160m, 340m, 0m, 0m, 340m, 0m, 0m);
        private static readonly ArAgingAmountsDto AlphaKrw = new(1_350_000m, 0m, 1_350_000m, 0m, 1_350_000m, 0m, 0m, 0m);
        private static readonly ArAgingAmountsDto Beta = new(30m, 0m, 30m, 30m, 0m, 0m, 0m, 0m);

        public List<string> Queries { get; } = [];

        public List<string> Files { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Task.FromResult(Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US"), new CurrencyDto("KRW", "Korean Won", 0, "KR")], [], [])));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            var days = int.Parse(System.Web.HttpUtility.ParseQueryString(uri.Query)["days"] ?? "30", CultureInfo.InvariantCulture);
            var asOf = DateOnly.FromDateTime(DateTime.Today);
            ArAgingCurrencyTotalDto[] totals = [new("KRW", AlphaKrw), new("USD", new(530m, 160m, 370m, 30m, 0m, 340m, 0m, 0m))];
            var baseTotal = new ArAgingAmountsDto(1529m, 160m, 1369m, 30m, 999m, 340m, 0m, 0m);
            if (path == "/" + ArAgingRoutes.Summary)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new ArAgingReportDto<ArAgingRowDto>(asOf, days, "USD",
                    [new(10, "ALPHA TRADING", "KRW", AlphaKrw), new(10, "ALPHA TRADING", "USD", AlphaUsd), new(20, "BETA STORES", "USD", Beta)],
                    totals, baseTotal)));
            }
            if (path == "/" + ArAgingRoutes.Detail)
            {
                Queries.Add(uri.PathAndQuery);
                var memo = new ArAgingAmountsDto(-20m, 0m, -20m, 0m, -20m, 0m, 0m, 0m);
                return Task.FromResult(Json(new ArAgingReportDto<ArAgingDetailRowDto>(asOf, days, "USD",
                    [
                        new(1, 10, "ALPHA TRADING", "IV", "DN0000001", asOf.AddDays(-64), asOf.AddDays(-34), 34, "USD", AlphaUsd),
                        new(2, 10, "ALPHA TRADING", "CM", "CM2611000001", asOf.AddDays(-20), asOf.AddDays(-20), 20, "USD", memo),
                    ],
                    [new("USD", new(480m, 160m, 320m, 0m, -20m, 340m, 0m, 0m))], new(480m, 160m, 320m, 0m, -20m, 340m, 0m, 0m))));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
