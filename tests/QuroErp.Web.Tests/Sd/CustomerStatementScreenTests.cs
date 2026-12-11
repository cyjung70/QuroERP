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

/// <summary>Customer statement screen /sd/report-customer-statement (SD-UC-038, SD-UC-039, TASK-SD-047) against a fake API.</summary>
public class CustomerStatementScreenTests : BunitContext
{
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string Today = TodayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly string FromDefault = TodayDate.AddDays(-120).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public CustomerStatementScreenTests()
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
        Services.AddHttpClient<CustomerStatementApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public void Summary_SendsTheLast120DaysAnd200_AndShowsTheCustomersThenTheCurrencyTotalsAndTheBaseTotal()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-customer-statement-search-from-dt]").GetAttribute("value").Should().Be(FromDefault);
        page.Find("[data-testid=report-customer-statement-search-to-dt]").GetAttribute("value").Should().Be(Today);

        Search(page);

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        _api.Queries.Should().Equal($"/api/sd/reports/customer-statement?fromDt={FromDefault}&toDt={Today}&rows=200");
        Summary(page).Column("cName").Should().Equal(
            "ALPHA TRADING", "ALPHA TRADING", "BETA STORES", "KRW 합계", "USD 합계", "기준 통화 합계 (USD)");
        Summary(page).Column("currencyCode").Should().Equal("KRW", "USD", "USD", "KRW", "USD", "USD");
        Summary(page).Text(1, "balAmt").Should().Be("340.00");
        Summary(page).Text(5, "balAmt").Should().Be("1,369.00");
        Summary(page).Headers.Select(h => h.Title).Should().ContainInOrder("선택", "통화", "고객 이름", "미수 금액", "열기");
        Summary(page).IsReadOnly(0, "selected").Should().BeFalse();
        Summary(page).IsReadOnly(3, "selected").Should().BeTrue("a total row cannot be picked");
    }

    [Fact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UC-038-T01"), Trait("Rule", "SD-BR-807")]
    public void TheNameThePeriodTheMaxCustomersAndTheCurrency_AreSent()
    {
        var page = RenderAs("admin");
        page.Field("report-customer-statement-search-c-name").Change("alpha");
        page.Find("[data-testid=report-customer-statement-search-from-dt]").Change("2026-11-01");
        page.Field("report-customer-statement-search-rows").Change("5");
        page.Find("[data-testid=report-customer-statement-search-currency-code]").Change("USD");

        Search(page);

        page.WaitForAssertion(() => _api.Queries.Should().Equal(
            $"/api/sd/reports/customer-statement?fromDt=2026-11-01&toDt={Today}&cName=ALPHA&rows=5&currencyCode=USD"));
    }

    [Fact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UC-039-T01"), Trait("Id", "SD-UC-039-T03"), Trait("Rule", "SD-BR-807")]
    public void ShowDetail_SendsThePickedCustomers_AndShowsEachStatementFromTheOpeningToTheClosingBalance()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));

        Summary(page).Toggle(1, "selected");
        Summary(page).Toggle(2, "selected");
        page.Find("[data-testid=report-customer-statement-search-detail]").Change(true);

        page.WaitForAssertion(() => Detail(page).Rows.Should().HaveCount(9));
        _api.Queries.Last().Should().Be(
            $"/api/sd/reports/customer-statement-detail?fromDt={FromDefault}&toDt={Today}&rows=200&customerIds=10&customerIds=20");
        page.Field("report-customer-statement-search-customers").Value.Should().Be("ALPHA TRADING, BETA STORES");
        Detail(page).Column("typeName").Should().Equal(
            "전기 이월 잔액", "입금", "기말 잔액", "전기 이월 잔액", "송장", "Credit 사용", "기말 잔액", "", "");
        Detail(page).Column("cName").Should().EndWith(["USD 합계", "기준 통화 합계 (USD)"]);
        Detail(page).Text(0, "balAmt").Should().Be("500.00");
        Detail(page).Text(1, "rcptAmt").Should().Be("150.00");
        Detail(page).Text(1, "payMethod").Should().Be("CHECK");
        Detail(page).Text(1, "invAmt").Should().BeEmpty();
        Detail(page).Text(2, "balAmt").Should().Be("340.00");
        Detail(page).Text(2, "twoAmt").Should().Be("340.00");
        Detail(page).Text(5, "creditAmt").Should().Be("-60.00");
        Detail(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "통화", "고객", "일자", "유형", "번호", "송장 번호", "만기일", "송장 금액", "미수 금액", "입금", "할인", "적용 Credit", "송장 반제",
            "잔액", "입금 방법", "참조 번호", "Current", "1–30", "31–60", "61–90", "90일 초과");
    }

    [Fact, Trait("Id", "SD-UT-807"), Trait("Rule", "SD-BR-807")]
    public void ShowDetail_WithoutAPick_SendsEveryShownCustomer_AndOpenSendsOne()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));

        page.Find("[data-testid=report-customer-statement-search-detail]").Change(true);
        page.WaitForAssertion(() => _api.Queries.Last().Should().Be(
            $"/api/sd/reports/customer-statement-detail?fromDt={FromDefault}&toDt={Today}&rows=200&customerIds=10&customerIds=20"));

        page.Find("[data-testid=report-customer-statement-search-detail]").Change(false);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        Summary(page).Click(2, QuroMultiGrid<CustomerStatementRow>.OpenField);

        page.WaitForAssertion(() => _api.Queries.Last().Should().Be(
            $"/api/sd/reports/customer-statement-detail?fromDt={FromDefault}&toDt={Today}&rows=200&currencyCode=USD&customerIds=20"));
        page.Field("report-customer-statement-search-customers").Value.Should().Be("BETA STORES");
    }

    [Fact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UC-038-T02"), Trait("Rule", "SD-BR-807")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-customer-statement-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-customer-statement-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        page.Find("[data-testid=report-customer-statement-toolbar-print]").Click();
        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/customer-statement.pdf?fromDt={FromDefault}&toDt={Today}&rows=200"));

        Summary(page).Click(0, QuroMultiGrid<CustomerStatementRow>.OpenField);
        page.WaitForAssertion(() => Detail(page).Rows.Should().NotBeEmpty());
        page.Find("[data-testid=report-customer-statement-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Last().Should().Be(
            $"/api/sd/reports/customer-statement-detail.pdf?fromDt={FromDefault}&toDt={Today}&rows=200&currencyCode=KRW&customerIds=10"));
        page.FindAll("[data-testid=report-customer-statement-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        Summary(page).Headers.Select(h => h.Title).Should().Contain(["Pick", "Currency", "Customer Name", "Amt Due", "Open"]);
        Summary(page).Column("cName").Should().Contain("Total in base currency (USD)");
        page.Markup.Should().Contain("Customer Statement").And.Contain("Show Detail").And.Contain("Max Customers");

        page.Find("[data-testid=report-customer-statement-search-detail]").Change(true);
        page.WaitForAssertion(() => Detail(page).Rows.Should().HaveCount(9));
        Detail(page).Column("typeName").Should().Contain(["Opening balance", "Payment", "Closing balance", "Invoice", "Credit used"]);
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        Summary(page).Click(0, QuroMultiGrid<CustomerStatementRow>.OpenField);
        page.WaitForAssertion(() => Detail(page).Rows.Should().NotBeEmpty());

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-customer-statement(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<CustomerStatementReport> page) =>
        page.Find("[data-testid=report-customer-statement-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<CustomerStatementReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<CustomerStatementReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-customer-statement-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<CustomerStatementRow> Summary(IRenderedComponent<CustomerStatementReport> page) =>
        page.DataGrid<CustomerStatementRow, CustomerStatementReport>("report-customer-statement-grid");

    private static DataGridPage<CustomerStatementDetailRow> Detail(IRenderedComponent<CustomerStatementReport> page) =>
        page.DataGrid<CustomerStatementDetailRow, CustomerStatementReport>("report-customer-statement-grid");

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
            var to = TodayDate;
            var from = to.AddDays(-120);
            if (path == "/" + CustomerStatementRoutes.Summary)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new CustomerStatementReportDto(from, to, "USD",
                    [new(10, "ALPHA TRADING", "KRW", 1_350_000m), new(10, "ALPHA TRADING", "USD", 340m), new(20, "BETA STORES", "USD", 30m)],
                    [new("KRW", Closing(1_350_000m)), new("USD", Closing(370m))], Closing(1369m))));
            }
            if (path == "/" + CustomerStatementRoutes.Detail)
            {
                Queries.Add(uri.PathAndQuery);
                var total = new CustomerStatementAmountsDto(500m, 30m, 150m, 10m, -60m, 100m, 430m);
                return Task.FromResult(Json(new CustomerStatementDetailDto(from, to, "USD",
                    [
                        new(10, "ALPHA TRADING", "USD", new(500m, 0m, 150m, 10m, 0m, 160m, 340m), new(0m, 0m, 340m, 0m, 0m),
                        [new("RC", to.AddDays(-15), "RC0000001", "DN0000001", null, 0m, null, 150m, 10m, 0m, 160m, 340m, "CHECK", "1001")]),
                        new(20, "BETA STORES", "USD", new(0m, 30m, 0m, 0m, -60m, -60m, 90m), new(90m, 0m, 0m, 0m, 0m),
                        [
                            new("IV", to.AddDays(-10), "DN0000003", "DN0000003", to.AddDays(20), 30m, 30m, 0m, 0m, 0m, 0m, 30m, null, null),
                            new("CU", to.AddDays(-5), "DN0000009", "CM0000001", null, 0m, null, 0m, 0m, -60m, -60m, 90m, null, null),
                        ]),
                    ],
                    [new("USD", total)], total)));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static CustomerStatementAmountsDto Closing(decimal amount) => new(0m, 0m, 0m, 0m, 0m, 0m, amount);

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
