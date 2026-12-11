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

/// <summary>Customer payment list screen /sd/report-customer-payment (SD-UC-037, TASK-SD-046) against a fake API.</summary>
public class CustomerPaymentScreenTests : BunitContext
{
    private static readonly DateOnly MonthStart = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private static readonly string From = MonthStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly string To = MonthStart.AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public CustomerPaymentScreenTests()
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
        Services.AddHttpClient<CustomerPaymentApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-806"), Trait("Id", "SD-UC-037-T03"), Trait("Rule", "SD-BR-806")]
    public void Lines_SendThisMonth_AndShowTheReceiptsThenACurrencyTotalEach()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-customer-payment-search-from-dt]").GetAttribute("value").Should().Be(From);
        page.Find("[data-testid=report-customer-payment-search-to-dt]").GetAttribute("value").Should().Be(To);

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));
        _api.Queries.Should().Equal($"/api/sd/reports/customer-payment?fromDt={From}&toDt={To}");
        Grid(page).Column("cName").Should().Equal("ACME", "ACME", "BLUE MART", "KRW 합계", "USD 합계");
        Grid(page).Column("payMethod").Take(3).Should().Equal("CASH", "COD CHECK", "WIRE");
        Grid(page).Column("refNo").Take(3).Should().Equal("", "1001", "W-77");
        Grid(page).Text(4, "totalAmt").Should().Be("165.50");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "고객 이름", "입금 번호", "입금일", "입금 방법", "참조 번호", "비고", "통화", "입금 합계");
    }

    [Fact, Trait("Id", "SD-UT-806"), Trait("Id", "SD-UC-037-T02"), Trait("Rule", "SD-BR-806")]
    public void TheCustomerName_IsSentInUpperCase()
    {
        var page = RenderAs("admin");
        page.Field("report-customer-payment-search-c-name").Change("acme");

        Search(page);

        page.WaitForAssertion(() => _api.Queries.Should().Equal($"/api/sd/reports/customer-payment?fromDt={From}&toDt={To}&cName=ACME"));
    }

    [Fact, Trait("Id", "SD-UT-806"), Trait("Rule", "SD-BR-806")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-customer-payment-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-customer-payment-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));
        page.Find("[data-testid=report-customer-payment-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/customer-payment.pdf?fromDt={From}&toDt={To}"));
        page.FindAll("[data-testid=report-customer-payment-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(
            ["Customer Name", "Receipt No", "Date", "Payment Method", "Reference", "Memo", "Currency", "Amount"]);
        Grid(page).Column("cName").Should().Contain("Total USD");
        page.Markup.Should().Contain("Customer Payments").And.Contain("From Date").And.Contain("To Date");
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
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-customer-payment(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<CustomerPaymentReport> page) =>
        page.Find("[data-testid=report-customer-payment-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<CustomerPaymentReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<CustomerPaymentReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-customer-payment-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<CustomerPaymentRow> Grid(IRenderedComponent<CustomerPaymentReport> page) =>
        page.DataGrid<CustomerPaymentRow, CustomerPaymentReport>("report-customer-payment-grid");

    /// <summary>ACME (10) with two USD receipts, BLUE MART (20) with a KRW wire; USD 2 decimals, KRW 0.</summary>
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
            if (path == "/" + CustomerPaymentRoutes.Lines)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new CustomerPaymentReportDto(MonthStart, MonthStart.AddMonths(1).AddDays(-1),
                    [
                        new(1, 10, "ACME", "CR2611000002", MonthStart, "CASH", null, "counter", "USD", 40m),
                        new(3, 10, "ACME", "CR2611000003", MonthStart, "COD CHECK", "1001", null, "USD", 125.5m),
                        new(2, 20, "BLUE MART", "CR2611000001", MonthStart, "WIRE", "W-77", null, "KRW", 500_000m),
                    ],
                    [new("KRW", 500_000m), new("USD", 165.5m)])));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
