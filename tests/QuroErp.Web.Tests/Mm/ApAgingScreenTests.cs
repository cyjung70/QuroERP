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
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Reports;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>AP aging screen /mm/report-ap-aging (MM-UC-021, TASK-MM-032) against a fake API.</summary>
public class ApAgingScreenTests : BunitContext
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public ApAgingScreenTests()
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
        Services.AddHttpClient<ApAgingApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "MM-UT-973"), Trait("Id", "MM-UT-981"), Trait("Rule", "MM-BR-981")]
    public void Summary_SendsTodayAnd30Days_AndShowsTheVendorsThenTheCurrencyTotalsAndTheBaseTotal()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-ap-aging-search-cur-dt]").GetAttribute("value").Should().Be(Today);

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));
        _api.Queries.Should().Equal($"/api/mm/reports/ap-aging?curDt={Today}&days=30");
        Grid(page).Column("vName").Should().Equal(
            "MAPLE SUPPLY", "MAPLE SUPPLY", "OAK PARTS", "KRW 합계", "USD 합계", "기준 통화 합계 (USD)");
        Grid(page).Column("currencyCode").Should().Equal("KRW", "USD", "USD", "KRW", "USD", "USD");
        Grid(page).Text(1, "twoAmt").Should().Be("340.00");
        Grid(page).Text(5, "balAmt").Should().Be("1,369.00");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "공급자", "통화", "매입채무 금액", "지급 금액", "잔액", "Current", "1–30", "31–60", "61–90", "90일 초과");
    }

    [Fact, Trait("Id", "MM-UT-972"), Trait("Rule", "MM-BR-972")]
    public void TheBucketDays_AreSent_AndTitleTheBucketColumns()
    {
        var page = RenderAs("admin");
        page.Field("report-ap-aging-search-days").Change("45");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));
        _api.Queries.Should().Equal($"/api/mm/reports/ap-aging?curDt={Today}&days=45");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("Current", "1–45", "46–90", "91–135", "135일 초과");
    }

    [Theory, Trait("Id", "MM-UT-972"), Trait("Rule", "MM-BR-972")]
    [InlineData("0"), InlineData("366"), InlineData("2.5")]
    public void BucketDaysOutOfRange_ShowSDE802_WithoutAsking(string days)
    {
        var page = RenderAs("admin");
        page.Field("report-ap-aging-search-days").Change(days);

        Search(page);

        page.WaitForAssertion(() => page.Find("[data-testid=report-ap-aging-message]").TextContent.Should().Contain("구간 일수는 1에서 365"));
        _api.Queries.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-973")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-ap-aging-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-ap-aging-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));
        page.Find("[data-testid=report-ap-aging-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/mm/reports/ap-aging.pdf?curDt={Today}&days=30"));
        page.FindAll("[data-testid=report-ap-aging-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(["Vendor", "Currency", "AP Amount", "Balance Amount", "Current", "1–30", "Over 90"]);
        Grid(page).Column("vName").Should().Contain("Total in base currency (USD)");
        page.Markup.Should().Contain("AP Aging").And.Contain("Bucket Days").And.Contain("As of");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-ap-aging(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<ApAgingReport> page) => page.Find("[data-testid=report-ap-aging-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<ApAgingReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<ApAgingReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-ap-aging-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<ApAgingRow> Grid(IRenderedComponent<ApAgingReport> page) =>
        page.DataGrid<ApAgingRow, ApAgingReport>("report-ap-aging-grid");

    /// <summary>MAPLE SUPPLY (10) in KRW and USD, OAK PARTS (20) in USD; USD 2 decimals, KRW 0; base USD.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly ApAgingAmountsDto MapleUsd = new(500m, 160m, 340m, 0m, 0m, 340m, 0m, 0m);
        private static readonly ApAgingAmountsDto MapleKrw = new(1_350_000m, 0m, 1_350_000m, 0m, 1_350_000m, 0m, 0m, 0m);
        private static readonly ApAgingAmountsDto Oak = new(30m, 0m, 30m, 30m, 0m, 0m, 0m, 0m);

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
            if (path == "/" + ApAgingRoutes.Summary)
            {
                Queries.Add(uri.PathAndQuery);
                var days = int.Parse(System.Web.HttpUtility.ParseQueryString(uri.Query)["days"] ?? "30", CultureInfo.InvariantCulture);
                return Task.FromResult(Json(new ApAgingReportDto(DateOnly.FromDateTime(DateTime.Today), days, "USD",
                    [new(10, "MAPLE SUPPLY", "KRW", MapleKrw), new(10, "MAPLE SUPPLY", "USD", MapleUsd), new(20, "OAK PARTS", "USD", Oak)],
                    [new("KRW", MapleKrw), new("USD", new(530m, 160m, 370m, 30m, 0m, 340m, 0m, 0m))],
                    new(1529m, 160m, 1369m, 30m, 999m, 340m, 0m, 0m))));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
