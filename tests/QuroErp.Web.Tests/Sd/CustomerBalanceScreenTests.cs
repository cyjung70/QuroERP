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

/// <summary>Customer balance screen /sd/report-customer-balance (SD-UC-035, SD-UC-036, TASK-SD-044) against a fake API.</summary>
public class CustomerBalanceScreenTests : BunitContext
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public CustomerBalanceScreenTests()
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
        Services.AddHttpClient<CustomerBalanceApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-805"), Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public void Summary_SendsTodayAnd200_AndShowsTheCustomersThenTheCurrencyTotalsAndTheBaseTotal()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-customer-balance-search-to-dt]").GetAttribute("value").Should().Be(Today);

        Search(page);

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        _api.Queries.Should().Equal($"/api/sd/reports/customer-balance?toDt={Today}&rows=200");
        Summary(page).Column("cName").Should().Equal(
            "ALPHA TRADING", "ALPHA TRADING", "BETA STORES", "KRW 합계", "USD 합계", "기준 통화 합계 (USD)");
        Summary(page).Column("currencyCode").Should().Equal("KRW", "USD", "USD", "KRW", "USD", "USD");
        Summary(page).Text(1, "balAmt").Should().Be("340.00");
        Summary(page).Text(5, "balAmt").Should().Be("1,369.00");
        Summary(page).Headers.Select(h => h.Title).Should().ContainInOrder("선택", "통화", "고객 이름", "미수 금액", "열기");
        Summary(page).IsReadOnly(0, "selected").Should().BeFalse();
        Summary(page).IsReadOnly(3, "selected").Should().BeTrue("a total row cannot be picked");
    }

    [Fact, Trait("Id", "SD-UT-805"), Trait("Id", "SD-UC-035-T02"), Trait("Rule", "SD-BR-805")]
    public void TheNameTheMaxCustomersAndTheCurrency_AreSent()
    {
        var page = RenderAs("admin");
        page.Field("report-customer-balance-search-c-name").Change("alpha");
        page.Field("report-customer-balance-search-rows").Change("5");
        page.Find("[data-testid=report-customer-balance-search-currency-code]").Change("USD");

        Search(page);

        page.WaitForAssertion(() => _api.Queries.Should().Equal($"/api/sd/reports/customer-balance?toDt={Today}&cName=ALPHA&rows=5&currencyCode=USD"));
    }

    [Fact, Trait("Id", "SD-UT-805"), Trait("Id", "SD-UC-036-T01"), Trait("Rule", "SD-BR-805")]
    public void ShowDetail_SendsThePickedCustomers_AndShowsTheirDocumentsWithTheRunningBalance()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));

        Summary(page).Toggle(1, "selected");
        Summary(page).Toggle(2, "selected");
        page.Find("[data-testid=report-customer-balance-search-detail]").Change(true);

        page.WaitForAssertion(() => Detail(page).Rows.Should().HaveCount(5));
        _api.Queries.Last().Should().Be($"/api/sd/reports/customer-balance-detail?toDt={Today}&rows=200&customerIds=10&customerIds=20");
        page.Field("report-customer-balance-search-customers").Value.Should().Be("ALPHA TRADING, BETA STORES");
        Detail(page).Column("typeName").Should().Equal("송장", "Credit Memo", "송장", "", "");
        Detail(page).Text(1, "cumAmt").Should().Be("300.00");
        Detail(page).Text(1, "creditAmt").Should().Be("-60.00");
        Detail(page).Text(3, "cumAmt").Should().BeEmpty();
        Detail(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "통화", "고객", "유형", "송장일", "송장 번호", "합계 금액", "미수 금액", "입금", "할인", "적용 Credit", "누계 잔액");
    }

    [Fact, Trait("Id", "SD-UT-805"), Trait("Rule", "SD-BR-805")]
    public void ShowDetail_WithoutAPick_SendsEveryShownCustomer_AndOpenSendsOne()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));

        page.Find("[data-testid=report-customer-balance-search-detail]").Change(true);
        page.WaitForAssertion(() => _api.Queries.Last().Should()
            .Be($"/api/sd/reports/customer-balance-detail?toDt={Today}&rows=200&customerIds=10&customerIds=20"));

        page.Find("[data-testid=report-customer-balance-search-detail]").Change(false);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        Summary(page).Click(2, QuroMultiGrid<CustomerBalanceRow>.OpenField);

        page.WaitForAssertion(() => _api.Queries.Last().Should()
            .Be($"/api/sd/reports/customer-balance-detail?toDt={Today}&rows=200&currencyCode=USD&customerIds=20"));
        page.Field("report-customer-balance-search-customers").Value.Should().Be("BETA STORES");
    }

    [Fact, Trait("Id", "SD-UT-805"), Trait("Rule", "SD-BR-805")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-customer-balance-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-customer-balance-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        page.Find("[data-testid=report-customer-balance-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/customer-balance.pdf?toDt={Today}&rows=200"));
        page.FindAll("[data-testid=report-customer-balance-message-print]").Should().BeEmpty();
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
        page.Markup.Should().Contain("Customer Balance").And.Contain("Show Detail").And.Contain("Max Customers");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        Summary(page).Click(0, QuroMultiGrid<CustomerBalanceRow>.OpenField);
        page.WaitForAssertion(() => Detail(page).Rows.Should().NotBeEmpty());

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-customer-balance(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<CustomerBalanceReport> page) =>
        page.Find("[data-testid=report-customer-balance-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<CustomerBalanceReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<CustomerBalanceReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-customer-balance-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<CustomerBalanceRow> Summary(IRenderedComponent<CustomerBalanceReport> page) =>
        page.DataGrid<CustomerBalanceRow, CustomerBalanceReport>("report-customer-balance-grid");

    private static DataGridPage<CustomerBalanceDetailRow> Detail(IRenderedComponent<CustomerBalanceReport> page) =>
        page.DataGrid<CustomerBalanceDetailRow, CustomerBalanceReport>("report-customer-balance-grid");

    /// <summary>ALPHA TRADING (10) in KRW and USD, BETA STORES (20) in USD; USD 2 decimals, KRW 0; base USD.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly CustomerBalanceAmountsDto AlphaUsd = new(500m, 150m, 10m, 0m, 340m);
        private static readonly CustomerBalanceAmountsDto AlphaKrw = new(1_350_000m, 0m, 0m, 0m, 1_350_000m);
        private static readonly CustomerBalanceAmountsDto Beta = new(30m, 0m, 0m, 0m, 30m);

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
            var asOf = DateOnly.FromDateTime(DateTime.Today);
            if (path == "/" + CustomerBalanceRoutes.Summary)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new CustomerBalanceReportDto<CustomerBalanceRowDto>(asOf, "USD",
                    [new(10, "ALPHA TRADING", "KRW", AlphaKrw), new(10, "ALPHA TRADING", "USD", AlphaUsd), new(20, "BETA STORES", "USD", Beta)],
                    [new("KRW", AlphaKrw), new("USD", new(530m, 150m, 10m, 0m, 370m))], new(1529m, 150m, 10m, 0m, 1369m))));
            }
            if (path == "/" + CustomerBalanceRoutes.Detail)
            {
                Queries.Add(uri.PathAndQuery);
                var memo = new CustomerBalanceAmountsDto(-100m, 0m, 0m, -60m, -40m);
                var total = new CustomerBalanceAmountsDto(430m, 150m, 10m, -60m, 330m);
                return Task.FromResult(Json(new CustomerBalanceReportDto<CustomerBalanceDetailRowDto>(asOf, "USD",
                    [
                        new(1, 10, "ALPHA TRADING", "IV", "DN0000001", asOf.AddDays(-64), "USD", AlphaUsd, 340m),
                        new(2, 10, "ALPHA TRADING", "CM", "CM2611000001", asOf.AddDays(-20), "USD", memo, 300m),
                        new(3, 20, "BETA STORES", "IV", "DN0000003", asOf.AddDays(-10), "USD", Beta, 30m),
                    ],
                    [new("USD", total)], total)));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
