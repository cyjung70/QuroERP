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

/// <summary>Monthly report screen /sd/report-monthly (SD-UC-043, TASK-SD-052) against a fake API.</summary>
public class MonthlyReportScreenTests : BunitContext
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public MonthlyReportScreenTests()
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
        Services.AddHttpClient<MonthlyReportApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Id", "SD-UC-043-T01"), Trait("Rule", "SD-BR-811")]
    public void Search_SendsToday_AndShowsEveryItemWithTheFourPeriods()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-monthly-search-cur-dt]").GetAttribute("value").Should().Be(Today);

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(10));
        _api.Queries.Should().Equal($"/api/sd/reports/monthly?curDt={Today}");
        Grid(page).Column("category").Should().Equal(
            "매출", "송장", "Credit Memo", "적용 Credit", "입고 금액", "매입채무 잔액", "지급", "재고 금액", "매출채권 잔액", "입금");
        Grid(page).Text(0, "thisYear").Should().Be("1,879.00");
        Grid(page).Text(2, "prevMonth").Should().Be("-20.00");
        Grid(page).Text(7, "prevMonth").Should().Be("1,150.50");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("항목", "연초 누계", "전전월", "전월", "당월");
        page.Find("[data-testid=report-monthly-base-currency]").TextContent.Should().Contain("USD");
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Rule", "SD-BR-811")]
    public void TheChosenDate_IsSent()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-monthly-search-cur-dt]").Change("2026-12-04");

        Search(page);

        page.WaitForAssertion(() => _api.Queries.Should().Equal("/api/sd/reports/monthly?curDt=2026-12-04"));
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(10));
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Rule", "SD-BR-811")]
    public void Print_SendsTheDateOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-monthly-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-monthly-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(10));
        page.Find("[data-testid=report-monthly-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/monthly.pdf?curDt={Today}"));
        page.FindAll("[data-testid=report-monthly-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(10));
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("Category", "This Year", "M-2 Month", "Prev Month", "This Month");
        Grid(page).Column("category").Should().Equal(
            "Sales", "Invoices", "Credit Memos", "Applied Credit", "Goods Receipts", "AP Balance", "Payments", "Inventory", "AR Balance",
            "Receipts");
        page.Markup.Should().Contain("Monthly Report").And.Contain("As-of Date");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(10));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-monthly(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<MonthlyReport> page) => page.Find("[data-testid=report-monthly-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<MonthlyReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<MonthlyReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-monthly-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<MonthlyReportRow> Grid(IRenderedComponent<MonthlyReport> page) =>
        page.DataGrid<MonthlyReportRow, MonthlyReport>("report-monthly-grid");

    /// <summary>The same ten rows for any as-of date; the base currency USD with 2 decimals.</summary>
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
            if (path == "/" + MonthlyReportRoutes.Report)
            {
                Queries.Add(uri.PathAndQuery);
                var day = DateOnly.Parse(System.Web.HttpUtility.ParseQueryString(uri.Query)["curDt"]!, CultureInfo.InvariantCulture);
                var first = new DateOnly(day.Year, day.Month, 1);
                return Task.FromResult(Json(new MonthlyReportDto(day, "USD", new(day.Year, 1, 1), first.AddMonths(-2),
                    first.AddMonths(-1).AddDays(-1), first.AddMonths(-1), first.AddDays(-1), first,
                    [
                        new("Sales", 1_879m, 500m, -20m, 999m),
                        new("Invoice", 1_899m, 500m, 0m, 999m),
                        new("CreditMemo", -20m, 0m, -20m, 0m),
                        new("AppliedCredit", 20m, 0m, 0m, 20m),
                        new("GoodsReceipt", 399.9m, 300m, 0m, 99.9m),
                        new("ApBalance", 49.9m, 300m, 150m, 49.9m),
                        new("Payment", 300m, 0m, 100m, 200m),
                        new("Inventory", 90m, 1_000m, 1_150.5m, 90m),
                        new("ArBalance", 809.5m, 500m, 310m, 809.5m),
                        new("Receipt", 659.5m, 0m, 160m, 499.5m),
                    ])));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
