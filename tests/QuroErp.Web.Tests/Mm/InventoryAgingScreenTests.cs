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
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Contracts.Mm.Warehouses;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Reports;
using QuroErp.Web.Mm.Warehouses;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>Inventory aging screen /mm/report-inventory-aging (MM-UC-012, MM-UC-013, TASK-MM-020) against a fake API.</summary>
public class InventoryAgingScreenTests : BunitContext
{
    private static readonly string Today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public InventoryAgingScreenTests()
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
        Services.AddHttpClient<InventoryAgingApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<WarehouseApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "MM-UC-012-T02"), Trait("Rule", "MM-BR-655")]
    public void Summary_SendsTheDefaultConditions_AndShowsOneRowPerClass_WithTheTermTitles()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=inventory-aging-search-cur-dt]").GetAttribute("value").Should().Be(Today);
        page.FindAll("[data-testid=inventory-aging-search-item-class]").Should().BeEmpty();

        page.Find("[data-testid=inventory-aging-search-warehouse]").Change("1");
        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/api/mm/reports/inventory-aging?curDt={Today}&terms=15&warehouseId=1");
        Grid(page).Column("itemClass").Should().Equal("CB", "HW");
        Grid(page).Text(1, "term1Qty").Should().Be("12.000");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("품목군", "1~15", "16~30", "31~45", "46~60", "61~75", ">75");
        Grid(page).Headers.Select(h => h.Title).Should().NotContain("품목 코드");
    }

    [Fact, Trait("Id", "MM-UT-655"), Trait("Rule", "MM-BR-655")]
    public void TheTermDays_AreSent_AndTitleTheTermColumns()
    {
        var page = RenderAs("admin");
        page.Field("inventory-aging-search-terms").Change("30");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/api/mm/reports/inventory-aging?curDt={Today}&terms=30");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("1~30", "31~60", "61~90", "91~120", "121~150", ">150");
    }

    [Theory, Trait("Id", "MM-UT-655"), Trait("Rule", "MM-BR-655")]
    [InlineData("0"), InlineData("2.5")]
    public void TermDaysLessThanOneOrNotWhole_ShowMME655_WithoutAsking(string terms)
    {
        var page = RenderAs("admin");
        page.Field("inventory-aging-search-terms").Change(terms);

        Search(page);

        page.WaitForAssertion(() => page.Find("[data-testid=inventory-aging-message]").TextContent.Should().Contain("구간 일수는 1 이상"));
        _api.Queries.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UC-013-T03"), Trait("Rule", "MM-BR-656")]
    public void Detail_NeedsAnItemClass_ThenShowsTheItems_WithTheSameColumns()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=inventory-aging-search-detail]").Change(true);

        Search(page);
        page.WaitForAssertion(() => page.Find("[data-testid=inventory-aging-message]").TextContent.Should().Contain("품목군"));
        _api.Queries.Should().BeEmpty();

        page.Find("[data-testid=inventory-aging-search-item-class]").Change("HW");
        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/api/mm/reports/inventory-aging-detail?curDt={Today}&terms=15&itemClass=HW");
        Grid(page).Column("itemCd").Should().Equal("BOLT", "NUT");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("품목군", "품목 코드", "품명", "1~15", ">75");
        page.Markup.Should().Contain("재고 연령 분석 상세");
    }

    [Fact, Trait("Id", "MM-UC-013-T03"), Trait("Rule", "MM-BR-656")]
    public void OpeningAClassRow_ShowsThatClassesItems_WithTheSameConditions()
    {
        var page = RenderAs("admin");
        page.Field("inventory-aging-search-terms").Change("30");
        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));

        Grid(page).Click(1, QuroMultiGrid<InventoryAgingRow>.OpenField);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Last().Should().Be($"/api/mm/reports/inventory-aging-detail?curDt={Today}&terms=30&itemClass=HW");
        page.Find("[data-testid=inventory-aging-search-detail]").HasAttribute("checked").Should().BeTrue();
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("품목 코드", "1~30");
    }

    [Fact, Trait("Id", "MM-UC-012-T03"), Trait("Rule", "MM-BR-655")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=inventory-aging-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=inventory-aging-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        page.Find("[data-testid=inventory-aging-search-warehouse]").Change("1");
        page.Find("[data-testid=inventory-aging-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/mm/reports/inventory-aging.pdf?curDt={Today}&terms=15"));
        page.FindAll("[data-testid=inventory-aging-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(["Item Class", "1~15", ">75"]);
        page.Markup.Should().Contain("Inventory Aging").And.Contain("Show Detail").And.Contain("Report Date").And.Contain("Term Days");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=inventory-aging-search-detail]").Change(true);

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^inventory-aging(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private static void Search(IRenderedComponent<InventoryAgingReport> page) =>
        page.Find("[data-testid=inventory-aging-toolbar-search]").Click();

    private IRenderedComponent<InventoryAgingReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<InventoryAgingReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=inventory-aging-search-warehouse] option").Should().HaveCountGreaterThan(1));
        return page;
    }

    private static DataGridPage<InventoryAgingRow> Grid(IRenderedComponent<InventoryAgingReport> page) =>
        page.DataGrid<InventoryAgingRow, InventoryAgingReport>("inventory-aging-grid");

    /// <summary>Item classes CB and HW, HW with BOLT and NUT, warehouse MAIN (1); MM qty 3 decimals.</summary>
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
                    "ITEM_CLASS" => new CodeItemDto[] { new("CB", "케이블"), new("HW", "철물") },
                    _ => [],
                }));
            }
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Task.FromResult(Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US")], [new CountryDecimalDto("US", "MM", 4)],
                    [new DecimalSettingDto("MM", 3, "HALF_UP")])));
            }
            if (path == "/" + WarehouseRoutes.Options)
            {
                return Task.FromResult(Json(new List<WarehouseOptionDto> { new(1, "MAIN", "Main Warehouse", "NORMAL", true) }));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + InventoryAgingRoutes.Summary)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new List<InventoryAgingRowDto>
                {
                    new("CB", null, null, null, 0m, 0m, 0m, 5m, 0m, 0m),
                    new("HW", null, null, null, 12m, 0m, 0m, 0m, 0m, 2m),
                }));
            }
            if (path == "/" + InventoryAgingRoutes.Detail)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new List<InventoryAgingRowDto>
                {
                    new("HW", 1, "BOLT", "Hex Bolt", 12m, 0m, 0m, 0m, 0m, 0m),
                    new("HW", 2, "NUT", "Nut", 0m, 0m, 0m, 0m, 0m, 2m),
                }));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
