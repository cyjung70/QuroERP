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

/// <summary>Period sales screen /sd/report-period-sales-by-class (SD-UC-019, TASK-SD-024) against a fake API, one test per row basis.</summary>
public class PeriodSalesScreenTests : BunitContext
{
    private static readonly string ThisYear = DateTime.Today.Year.ToString(CultureInfo.InvariantCulture);
    private static readonly decimal[] Months = [100m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 25.5m];
    private static readonly decimal[] Credit = [0m, 0m, 10m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m];

    private static readonly string[] TextColumns = ["cName", "country", "state", "itemClass", "repName"];

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public PeriodSalesScreenTests()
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
        Services.AddHttpClient<PeriodSalesApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UC-019-T02"), Trait("Id", "SD-UT-965"), Trait("Rule", "SD-BR-965")]
    public void TheYearList_IsThisYearTo9YearsBefore_AndThisYearIsSentByDefault()
    {
        var page = RenderAs("admin");
        var years = page.FindAll("[data-testid=report-period-sales-search-yyyy] option").Select(o => o.GetAttribute("value")).Where(v => v != "");
        years.Should().HaveCount(10).And.StartWith(ThisYear);

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/{PeriodSalesRoutes.Class}?yyyy={ThisYear}");
    }

    [Fact, Trait("Id", "SD-UT-966"), Trait("Rule", "SD-BR-966")]
    public void ByClass_ShowsTheClassThenTheTotalsAndTheMonths()
    {
        var page = RenderAs("admin");
        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Column("itemClass").Should().Equal("BOLT", "NUT");
        Grid(page).Text(0, "netAmt").Should().Be("115.50");
        Grid(page).Text(0, "m12SalesAmt").Should().Be("25.50");
        Grid(page).Text(0, "m03CreditAmt").Should().Be("10.00");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "품목군", "총 매출", "총 Credit", "순매출", "1월 매출", "1월 Credit", "12월 매출", "12월 Credit");
        Grid(page).Headers.Select(h => h.Field).Should().NotContain(["cName", "country", "state", "repName"]);
    }

    [Theory, Trait("Id", "SD-UT-966"), Trait("Rule", "SD-BR-966")]
    [InlineData(nameof(PeriodSalesView.CustomerRegionClass), PeriodSalesRoutes.CustomerRegionClass, new[] { "cName", "state", "itemClass" })]
    [InlineData(nameof(PeriodSalesView.RegionClass), PeriodSalesRoutes.RegionClass, new[] { "state", "itemClass" })]
    [InlineData(nameof(PeriodSalesView.ClassRegion), PeriodSalesRoutes.ClassRegion, new[] { "itemClass", "state" })]
    [InlineData(nameof(PeriodSalesView.Customer), PeriodSalesRoutes.Customer, new[] { "cName" })]
    [InlineData(nameof(PeriodSalesView.Region), PeriodSalesRoutes.Region, new[] { "country", "state" })]
    [InlineData(nameof(PeriodSalesView.Rep), PeriodSalesRoutes.Rep, new[] { "repName" })]
    public void EachRowBasis_ReadsItsRoute_AndShowsItsTextColumnsInOrder(string view, string route, string[] columns)
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=report-period-sales-search-view]").Change(view);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/{route}?yyyy={ThisYear}");
        var fields = Grid(page).Headers.Select(h => h.Field).ToList();
        fields.Take(columns.Length).Should().Equal(columns);
        fields.Should().NotContain(TextColumns.Except(columns));
    }

    [Fact, Trait("Id", "SD-UT-951"), Trait("Rule", "SD-BR-951")]
    public void ByRegionClass_AnEmptyStateShowsTheCountry_AndByRep_TheRowWithoutRepIsNamed()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-period-sales-search-view]").Change(nameof(PeriodSalesView.RegionClass));
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Column("state").Should().Equal("CA", "KR");

        page.Find("[data-testid=report-period-sales-search-view]").Change(nameof(PeriodSalesView.Rep));

        page.WaitForAssertion(() => Grid(page).Column("repName").Should().Equal("KIM", "담당자 없음"));
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-969")]
    public void Print_SendsTheYearAndRowBasisOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-period-sales-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-period-sales-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        page.Find("[data-testid=report-period-sales-search-view]").Change(nameof(PeriodSalesView.Customer));
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        page.Find("[data-testid=report-period-sales-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/{PeriodSalesRoutes.Customer}.pdf?yyyy={ThisYear}"));
        page.FindAll("[data-testid=report-period-sales-message-print]").Should().BeEmpty();
        page.FindAll("[data-testid=report-period-sales-toolbar-export]").Should().NotBeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("Class", "Total Sales", "Total Credit", "Total Actual", "Jan Sales", "Jan Credit");
        page.Markup.Should().Contain("Period Sales").And.Contain("Rows By").And.Contain("Customer × Region × Class");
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
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-period-sales(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private static void Search(IRenderedComponent<PeriodSalesByClassReport> page) =>
        page.Find("[data-testid=report-period-sales-toolbar-search]").Click();

    private IRenderedComponent<PeriodSalesByClassReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<PeriodSalesByClassReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-period-sales-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<PeriodSalesRow> Grid(IRenderedComponent<PeriodSalesByClassReport> page) =>
        page.DataGrid<PeriodSalesRow, PeriodSalesByClassReport>("report-period-sales-grid");

    /// <summary>Two rows for every row basis; USD 2 decimals.</summary>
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
                    [new CurrencyDto("USD", "US Dollar", 2, "US")], [new CountryDecimalDto("US", "SD", 4)],
                    [new DecimalSettingDto("SD", 3, "HALF_UP")])));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path.StartsWith("/api/sd/reports/period-sales-by-", StringComparison.Ordinal))
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new List<PeriodSalesRowDto>
                {
                    new(10, "ALPHA TRADING", "US", "CA", "BOLT", "KIM", 125.5m, 10m, 115.5m, Months, Credit),
                    new(20, "BETA STORES", "KR", null, "NUT", null, 100m, 0m, 100m, Months, Credit.Select(_ => 0m).ToArray()),
                }));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
