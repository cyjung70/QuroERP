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

/// <summary>Customer list screen /sd/report-customer-list (SD-UC-047, TASK-SD-058) against a fake API.</summary>
public class CustomerListScreenTests : BunitContext
{
    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public CustomerListScreenTests()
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
        Services.AddHttpClient<CustomerListApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-813"), Trait("Id", "SD-UC-047-T01"), Trait("Rule", "SD-BR-813")]
    public void Search_SendsUsedAnd200ByDefault_AndShowsEachCustomersBalanceContactsAndAddress()
    {
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal("/api/sd/reports/customer-list?validFlag=Y&rows=200");
        Grid(page).Column("cName").Should().Equal("ALPHA TRADING", "BETA STORES");
        Grid(page).Text(0, "amtDue").Should().Be("460.00");
        Grid(page).Text(0, "contact").Should().Be("LEE");
        Grid(page).Text(0, "phone1").Should().Be("214-555-0100");
        Grid(page).Text(0, "addr1").Should().Be("10 ELM ST");
        Grid(page).Text(0, "addr2").Should().Be("SUITE 5");
        Grid(page).Text(0, "rep").Should().Be("KIM");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "고객", "미수 잔액", "연락 담당자", "전화 1", "전화 2", "팩스", "주소 1", "주소 2", "도시", "주", "우편번호", "담당자");
    }

    [Fact, Trait("Id", "SD-UC-047-T02"), Trait("Rule", "SD-BR-813")]
    public void TheConditions_AreSent()
    {
        var page = RenderAs("admin");
        page.Field("report-customer-list-search-c-name").Change("alp");
        page.Field("report-customer-list-search-rows").Change("5");
        page.Find("[data-testid=report-customer-list-search-valid-flag-y]").HasAttribute("checked").Should().BeTrue();
        page.Find("[data-testid=report-customer-list-search-valid-flag-n]").Change("N");

        Search(page);

        page.WaitForAssertion(() => _api.Queries.Should().Equal("/api/sd/reports/customer-list?customerName=ALP&validFlag=N&rows=5"));
    }

    [Fact, Trait("Id", "SD-UT-813")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-customer-list-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-customer-list-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        page.Find("[data-testid=report-customer-list-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal("/api/sd/reports/customer-list.pdf?validFlag=Y&rows=200"));
        page.FindAll("[data-testid=report-customer-list-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "Customer Name", "Amt Due", "Contact", "Phone1", "Phone2", "Fax", "Addr1", "Addr2", "City", "State", "Zip Code", "Rep.");
        page.Markup.Should().Contain("Customer List").And.Contain("Active");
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
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-customer-list(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<CustomerListReport> page) =>
        page.Find("[data-testid=report-customer-list-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<CustomerListReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<CustomerListReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-customer-list-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<CustomerListRow> Grid(IRenderedComponent<CustomerListReport> page) =>
        page.DataGrid<CustomerListRow, CustomerListReport>("report-customer-list-grid");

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
            if (path == "/" + CustomerListRoutes.Base + CustomerListRoutes.PdfSuffix)
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + CustomerListRoutes.Base)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new CustomerListRowDto[]
                {
                    new(1, "ALPHA TRADING", "USD", 460m, "LEE", "214-555-0100", null, null, "10 ELM ST", "SUITE 5", "DALLAS", "TX", "75001", "KIM"),
                    new(2, "BETA STORES", "KRW", 0m, null, "02-555-0100", null, null, "1 JONG-RO", null, "SEOUL", null, "03154", null),
                }));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
