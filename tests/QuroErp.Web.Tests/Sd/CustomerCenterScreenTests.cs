using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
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

/// <summary>Customer center screen /sd/report-customer-center (SD-UC-046, TASK-SD-057) against a fake API.</summary>
public class CustomerCenterScreenTests : BunitContext
{
    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public CustomerCenterScreenTests()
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
        Services.AddHttpClient<CustomerCenterApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-812"), Trait("Id", "SD-UC-046-T01"), Trait("Rule", "SD-BR-812")]
    public void Search_SendsUsedAnd200ByDefault_AndShowsEachCustomersBalanceAndContacts()
    {
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal("/api/sd/reports/customer-center?validFlag=Y&rows=200");
        Grid(page).Column("cName").Should().Equal("ALPHA TRADING", "BETA STORES");
        Grid(page).Text(0, "amtDue").Should().Be("460.00");
        Grid(page).Text(0, "phone1").Should().Be("214-555-0100");
        Grid(page).Text(0, "address").Should().Be("10 ELM ST SUITE 5");
        Grid(page).Text(0, "contact").Should().Be("LEE");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "고객", "미수 잔액", "전화 1", "전화 2", "담당자", "주소", "도시", "주", "우편번호", "팩스", "연락 담당자", "열기");
    }

    [Fact, Trait("Id", "SD-UC-046-T02"), Trait("Id", "SD-UC-046-T03"), Trait("Rule", "SD-BR-812")]
    public void TheConditions_AreSent()
    {
        var page = RenderAs("admin");
        page.Field("report-customer-center-search-c-name").Change("alp");
        page.Field("report-customer-center-search-phone").Change("555");
        page.Field("report-customer-center-search-addr1").Change("elm st");
        page.Field("report-customer-center-search-rows").Change("5");
        page.Find("[data-testid=report-customer-center-search-valid-flag-y]").HasAttribute("checked").Should().BeTrue();
        page.Find("[data-testid=report-customer-center-search-valid-flag-all]").Change("ALL");

        Search(page);

        page.WaitForAssertion(() => _api.Queries.Should().Equal(
            "/api/sd/reports/customer-center?customerName=ALP&phone=555&address=ELM%20ST&validFlag=ALL&rows=5"));
    }

    [Theory, Trait("Id", "SD-UT-812"), Trait("Rule", "SD-BR-812")]
    [InlineData("report-customer-center-toolbar-open-customer", "http://localhost/sd/customer/2")]
    [InlineData("report-customer-center-toolbar-open-balance", "http://localhost/sd/report-open-balance?customerId=2")]
    [InlineData("report-customer-center-toolbar-open-transactions", "http://localhost/sd/report-customer-transactions?customerId=2")]
    public void AnOpenedCustomer_OpensItsMasterOpenBalanceOrTransactions(string button, string uri)
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        page.Find($"[data-testid={button}]").HasAttribute("disabled").Should().BeTrue();

        Grid(page).Click(1, QuroMultiGrid<CustomerCenterRow>.OpenField);

        page.WaitForAssertion(() => page.Find("[data-testid=report-customer-center-message-opened]").TextContent.Should().Contain("BETA STORES"));
        page.Find($"[data-testid={button}]").Click();
        Services.GetRequiredService<NavigationManager>().Uri.Should().Be(uri);
    }

    [Fact, Trait("Id", "SD-UT-812")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-customer-center-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-customer-center-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        page.Find("[data-testid=report-customer-center-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal("/api/sd/reports/customer-center.pdf?validFlag=Y&rows=200"));
        page.FindAll("[data-testid=report-customer-center-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(
            ["Customer Name", "Amt Due", "Phone1", "Phone2", "Rep.", "Address", "City", "State", "Zip", "Fax", "Contact", "Open"]);
        page.Markup.Should().Contain("Customer Center").And.Contain("Active").And.Contain("Open Balance").And.Contain("Transactions");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-customer-center(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<CustomerCenterReport> page) =>
        page.Find("[data-testid=report-customer-center-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<CustomerCenterReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<CustomerCenterReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-customer-center-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<CustomerCenterRow> Grid(IRenderedComponent<CustomerCenterReport> page) =>
        page.DataGrid<CustomerCenterRow, CustomerCenterReport>("report-customer-center-grid");

    /// <summary>ALPHA TRADING (1) with 460 due in USD, BETA STORES (2) with nothing due in KRW; USD 2 decimals, KRW 0.</summary>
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
                    "DISPLAY_OPTIONS" => new CodeItemDto[] { new("Y", "사용"), new("N", "미사용"), new("ALL", "전체") },
                    _ => [],
                }));
            }
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Task.FromResult(Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US"), new CurrencyDto("KRW", "Korean Won", 0, "KR")], [], [])));
            }
            if (path == "/" + CustomerCenterRoutes.Base + CustomerCenterRoutes.PdfSuffix)
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + CustomerCenterRoutes.Base)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new CustomerCenterRowDto[]
                {
                    new(1, "ALPHA TRADING", "USD", 460m, "214-555-0100", null, "KIM", "10 ELM ST SUITE 5", "DALLAS", "TX", "75001", null, "LEE"),
                    new(2, "BETA STORES", "KRW", 0m, "02-555-0100", null, null, "1 JONG-RO", "SEOUL", null, "03154", null, null),
                }));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
