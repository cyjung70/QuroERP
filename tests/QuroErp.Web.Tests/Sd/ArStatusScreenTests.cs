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

/// <summary>AR status screen /sd/report-ar-status (SD-UC-034, TASK-SD-043) against a fake API.</summary>
public class ArStatusScreenTests : BunitContext
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public ArStatusScreenTests()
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
        Services.AddHttpClient<ArStatusApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-804"), Trait("Id", "SD-UT-821"), Trait("Id", "SD-UC-034-T01"), Trait("Rule", "SD-BR-804")]
    public void Lines_SendTodayAnd30Days_AndShowTheDocumentsThenTheCurrencyTotalsAndTheBaseTotal()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-ar-status-search-cur-dt]").GetAttribute("value").Should().Be(Today);

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));
        _api.Queries.Should().Equal($"/api/sd/reports/ar-status?curDt={Today}&days=30");
        Grid(page).Column("cName").Should().Equal(
            "ALPHA TRADING", "BETA STORES", "ALPHA TRADING", "KRW 합계", "USD 합계", "기준 통화 합계 (USD)");
        Grid(page).Column("bucketName").Take(3).Should().Equal("1–30", "Current", "31–60");
        Grid(page).Column("dnNo").Take(3).Should().Equal("DN0000002", "DN0000003", "DN0000001");
        Grid(page).Text(2, "balAmt").Should().Be("340.00");
        Grid(page).Text(5, "balAmt").Should().Be("1,369.00");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "구간", "송장일", "송장 번호", "고객", "만기일", "경과일", "통화", "합계", "잔액");
    }

    [Fact, Trait("Id", "SD-UT-802"), Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-802"), Trait("Rule", "SD-BR-821")]
    public void TheBucketDaysAndTheCurrency_AreSent_AndTheDaysTitleTheBuckets()
    {
        var page = RenderAs("admin");
        page.Field("report-ar-status-search-days").Change("10");
        page.Find("[data-testid=report-ar-status-search-currency-code]").Change("USD");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));
        _api.Queries.Should().Equal($"/api/sd/reports/ar-status?curDt={Today}&days=10&currencyCode=USD");
        Grid(page).Column("bucketName").Take(3).Should().Equal("1–10", "Current", "30일 초과");
    }

    [Theory, Trait("Id", "SD-UT-802"), Trait("Rule", "SD-BR-802")]
    [InlineData("0"), InlineData("366"), InlineData("2.5")]
    public void BucketDaysOutOfRange_ShowSDE802_WithoutAsking(string days)
    {
        var page = RenderAs("admin");
        page.Field("report-ar-status-search-days").Change(days);

        Search(page);

        page.WaitForAssertion(() => page.Find("[data-testid=report-ar-status-message]").TextContent.Should().Contain("구간 일수는 1에서 365"));
        _api.Queries.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-804")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-ar-status-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-ar-status-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));
        page.Find("[data-testid=report-ar-status-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/ar-status.pdf?curDt={Today}&days=30"));
        page.FindAll("[data-testid=report-ar-status-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(
            ["Type", "Invoice Date", "Invoice No", "Customer Name", "Due Date", "Aging", "Total Amount", "Open Balance"]);
        Grid(page).Column("cName").Should().Contain("Total in base currency (USD)");
        page.Markup.Should().Contain("AR Status").And.Contain("Bucket Days").And.Contain("As of");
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
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-ar-status(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<ArStatusReport> page) => page.Find("[data-testid=report-ar-status-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<ArStatusReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<ArStatusReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-ar-status-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<ArStatusRow> Grid(IRenderedComponent<ArStatusReport> page) =>
        page.DataGrid<ArStatusRow, ArStatusReport>("report-ar-status-grid");

    /// <summary>ALPHA TRADING (10) in KRW and USD, BETA STORES (20) in USD; USD 2 decimals, KRW 0; base USD.</summary>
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
                    [new CurrencyDto("USD", "US Dollar", 2, "US"), new CurrencyDto("KRW", "Korean Won", 0, "KR")], [], [])));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + ArStatusRoutes.Lines)
            {
                Queries.Add(uri.PathAndQuery);
                var days = int.Parse(System.Web.HttpUtility.ParseQueryString(uri.Query)["days"] ?? "30", CultureInfo.InvariantCulture);
                // 4 days past due with N = 30 is 1–30 and 34 days is 31–60; with N = 10, 1–10 and over 30
                var (krw, usd) = days == 10 ? (1, 4) : (1, 2);
                return Task.FromResult(Json(new ArStatusReportDto(DateOnly.FromDateTime(DateTime.Today), days, "USD",
                    [
                        new(2, krw, "IV", new(2026, 11, 1), "DN0000002", 10, "ALPHA TRADING", new(2026, 12, 1), 4, "KRW", 1_350_000m, 1_350_000m),
                        new(3, 0, "IV", new(2026, 11, 20), "DN0000003", 20, "BETA STORES", new(2026, 12, 20), -15, "USD", 30m, 30m),
                        new(1, usd, "IV", new(2026, 10, 2), "DN0000001", 10, "ALPHA TRADING", new(2026, 11, 1), 34, "USD", 500m, 340m),
                    ],
                    [new("KRW", 1_350_000m, 1_350_000m), new("USD", 530m, 370m)],
                    new("USD", 1529m, 1369m))));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
