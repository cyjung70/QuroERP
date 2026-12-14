using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Bc.Tax;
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

/// <summary>US Sales Tax report screen /sd/report-sales-tax (SD-UC-049, TASK-SD-061) against a fake API.</summary>
public class SalesTaxScreenTests : BunitContext
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string From = new DateOnly(Today.Year, Today.Month, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly string To = Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly string Report = "/" + SalesTaxRoutes.Base;

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public SalesTaxScreenTests()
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
        Services.AddHttpClient<SalesTaxApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-982"), Trait("Id", "SD-UC-049-T01"), Trait("Rule", "SD-BR-982")]
    public void Search_SendsThisMonth_AndShowsTheRowsPerStateTaxAreaAndCertificate_ThenTheTotal()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-sales-tax-search-from-dt]").GetAttribute("value").Should().Be(From);
        page.Find("[data-testid=report-sales-tax-search-to-dt]").GetAttribute("value").Should().Be(To);

        Search(page);

        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(4));
        _api.Queries.Should().Equal($"{Report}?fromDt={From}&toDt={To}");
        Rows(page).Column("stateCode").Should().Equal("CA", "CA", "NY", "합계");
        Rows(page).Column("taxExemptionCertNo").Should().Equal("R-100", "", "", "");
        Rows(page).Text(1, "taxableAmt").Should().Be("80.00");
        Rows(page).Text(0, "exemptAmt").Should().Be("400.00");
        Rows(page).Text(3, "taxAmt").Should().Be("34.23");
        Rows(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "주", "세율 지역 코드", "세율 지역 이름", "면세 증명서 번호", "과세 매출", "면세 매출", "세액");
    }

    [Fact, Trait("Id", "SD-UT-982"), Trait("Id", "SD-UC-049-T03"), Trait("Rule", "SD-BR-982")]
    public void TheStateAndATypedTaxAreaCode_AreSent()
    {
        var page = RenderAs("admin");
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-sales-tax-search-state-code] option").Should().HaveCount(3));
        page.Find("[data-testid=report-sales-tax-search-state-code]").Change("CA");
        page.Field("report-sales-tax-search-tax-area").Change("ca-la");

        Search(page);

        page.WaitForAssertion(() => _api.Queries.Should().Equal($"{Report}?fromDt={From}&toDt={To}&stateCode=CA&taxAreaId=1"));
    }

    [Fact, Trait("Id", "SD-UT-982")]
    public void ATaxAreaCodeNoTaxAreaHas_StopsTheSearch_WithCommonE006()
    {
        var page = RenderAs("admin");
        page.Field("report-sales-tax-search-tax-area").Change("NOWHERE");

        Search(page);

        page.WaitForAssertion(() => page.Find("[data-testid=report-sales-tax-message]").TextContent.Should().Contain("세율 지역"));
        _api.Queries.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-982"), Trait("Rule", "SD-BR-982")]
    public void Print_SendsTheConditionsOfTheShownRows()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-sales-tax-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-sales-tax-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(4));
        page.Find("[data-testid=report-sales-tax-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/{SalesTaxRoutes.Pdf}?fromDt={From}&toDt={To}"));
        page.FindAll("[data-testid=report-sales-tax-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(4));
        Rows(page).Headers.Select(h => h.Title).Should().Contain(["State", "Tax Area Code", "Exemption Cert. No.", "Taxable Sales", "Exempt Sales", "Tax"]);
        Rows(page).Text(3, "stateCode").Should().Be("Total");
        page.Markup.Should().Contain("Sales Tax Report").And.Contain("Tax Area");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Rows(page).Rows.Should().NotBeEmpty());

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-sales-tax(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<SalesTaxReport> page) => page.Find("[data-testid=report-sales-tax-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<SalesTaxReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<SalesTaxReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-sales-tax-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<SalesTaxRow> Rows(IRenderedComponent<SalesTaxReport> page) =>
        page.DataGrid<SalesTaxRow, SalesTaxReport>("report-sales-tax-grid");

    /// <summary>A US company (base USD, 2 decimals); the states CA and NY; the tax areas CA-LA (1) and NY-NYC (3).</summary>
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
                    [new CurrencyDto("USD", "US Dollar", 2, "US")], [], [])));
            }
            if (path == "/api/codes/STATE")
            {
                return Task.FromResult(Json<IReadOnlyList<CodeItemDto>>([new("CA", "California"), new("NY", "New York")]));
            }
            if (path == "/" + TaxAreaRoutes.Base)
            {
                var keyword = System.Web.HttpUtility.ParseQueryString(uri.Query)["keyword"] ?? "";
                IReadOnlyList<TaxAreaSummaryDto> areas =
                [
                    new(1, "CA-LA", "Los Angeles", "CA", new DateOnly(2026, 1, 1), 9.5m),
                    new(3, "NY-NYC", "New York City", "NY", new DateOnly(2026, 1, 1), 8.875m),
                ];
                return Task.FromResult(Json<IReadOnlyList<TaxAreaSummaryDto>>(
                    [.. areas.Where(a => a.TaxAreaCode.Contains(keyword, StringComparison.OrdinalIgnoreCase))]));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + SalesTaxRoutes.Base)
            {
                Queries.Add(uri.PathAndQuery);
                var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
                return Task.FromResult(Json(new SalesTaxReportDto(
                    DateOnly.Parse(q["fromDt"]!, CultureInfo.InvariantCulture), DateOnly.Parse(q["toDt"]!, CultureInfo.InvariantCulture), "USD",
                    [
                        new("CA", null, null, null, "R-100", 0m, 400m, 0m),
                        new("CA", 1, "CA-LA", "Los Angeles", null, 80m, 0m, 7.6m),
                        new("NY", 3, "NY-NYC", "New York City", null, 300m, 0m, 26.63m),
                    ],
                    new(380m, 400m, 34.23m))));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
