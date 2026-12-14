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

/// <summary>Daily report screen /sd/report-daily (SD-UC-042, TASK-SD-051) against a fake API.</summary>
public class DailyReportScreenTests : BunitContext
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public DailyReportScreenTests()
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
        Services.AddHttpClient<DailyReportApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-810"), Trait("Id", "SD-UC-042-T01"), Trait("Rule", "SD-BR-810")]
    public void Search_SendsToday_AndShowsTheFiveTypes()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-daily-search-cur-dt]").GetAttribute("value").Should().Be(Today);

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));
        _api.Queries.Should().Equal($"/api/sd/reports/daily?curDt={Today}");
        Grid(page).Column("typeName").Should().Equal("송장", "Credit Memo", "입고", "지급", "입금");
        Grid(page).Column("transNo").Should().Equal("DN0000001", "CM0000001", "GR0000001", "AP0000001", "CR0000001");
        Grid(page).Column("partnerName").Should().Equal("ALPHA TRADING", "ALPHA TRADING", "ACME SUPPLY", "ACME SUPPLY", "ALPHA TRADING");
        Grid(page).Text(1, "amount").Should().Be("-30.00");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("유형", "거래 번호", "거래처", "통화", "금액");
    }

    [Fact, Trait("Id", "SD-UT-810"), Trait("Id", "SD-UC-042-T02"), Trait("Rule", "SD-BR-810")]
    public void TheChosenDate_IsSent()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-daily-search-cur-dt]").Change("2026-12-04");

        Search(page);

        page.WaitForAssertion(() => _api.Queries.Should().Equal("/api/sd/reports/daily?curDt=2026-12-04"));
        page.WaitForAssertion(() => Grid(page).Rows.Should().BeEmpty());
    }

    [Fact, Trait("Id", "SD-UC-042-T03"), Trait("Rule", "SD-BR-810")]
    public void Print_SendsTheDateOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-daily-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-daily-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));
        page.Find("[data-testid=report-daily-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/daily.pdf?curDt={Today}"));
        page.FindAll("[data-testid=report-daily-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("Type", "Transaction No", "Business Partner", "Currency", "Amount");
        Grid(page).Column("typeName").Should().Equal("Invoice", "Credit Memo", "Goods Receipt", "Payment", "Receipt");
        page.Markup.Should().Contain("Daily Report").And.Contain("Date");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-daily(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<DailyReport> page) => page.Find("[data-testid=report-daily-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<DailyReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<DailyReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-daily-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<DailyReportRow> Grid(IRenderedComponent<DailyReport> page) =>
        page.DataGrid<DailyReportRow, DailyReport>("report-daily-grid");

    /// <summary>The five documents on any day but 2026-12-04, which has none; USD 2 decimals, KRW 0.</summary>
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
            if (path == "/" + DailyReportRoutes.Report)
            {
                Queries.Add(uri.PathAndQuery);
                var day = DateOnly.Parse(System.Web.HttpUtility.ParseQueryString(uri.Query)["curDt"]!, CultureInfo.InvariantCulture);
                DailyReportRowDto receipt = new("CR", 31, "CR0000001", 10, "ALPHA TRADING", "USD", 150m);
                return Task.FromResult(Json(day == new DateOnly(2026, 12, 4)
                    ? new DailyReportDto(day, [], [], [])
                    : new DailyReportDto(day,
                    [
                        new("IV", 11, "DN0000001", 10, "ALPHA TRADING", "USD", 500m),
                        new("CM", 12, "CM0000001", 10, "ALPHA TRADING", "USD", -30m),
                        new("GR", 51, "GR0000001", 7, "ACME SUPPLY", "USD", 450m),
                        new("PY", 41, "AP0000001", 7, "ACME SUPPLY", "USD", 300m),
                        receipt,
                    ],
                    [new(10, "ALPHA TRADING", "USD", 500m, -30m, 470m)], [receipt])));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
