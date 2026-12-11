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

/// <summary>Inventory statement screen /mm/report-inventory-statement (MM-UC-014, MM-UC-015, TASK-MM-022) against a fake API.</summary>
public class InventoryStatementScreenTests : BunitContext
{
    private static readonly string Today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public InventoryStatementScreenTests()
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
        Services.AddHttpClient<InventoryStatementApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<WarehouseApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "MM-UC-014-T02"), Trait("Rule", "MM-BR-657")]
    public void Summary_SendsTheConditions_AndShowsOneRowPerClass_WithQtyAndAmountDecimals()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=inventory-statement-search-cur-dt]").GetAttribute("value").Should().Be(Today);
        page.Find("[data-testid=inventory-statement-search-item-cd]").HasAttribute("readonly").Should().BeTrue();

        page.Find("[data-testid=inventory-statement-search-item-class]").Change("HW");
        page.Find("[data-testid=inventory-statement-search-warehouse]").Change("1");
        page.Find("[data-testid=inventory-statement-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(1));
        _api.Queries.Should().Equal($"/api/mm/reports/inventory-statement?curDt={Today}&itemClass=HW&validFlag=Y&warehouseId=1");
        Grid(page).Text(0, "itemClass").Should().Be("HW");
        Grid(page).Text(0, "onhandQty").Should().Be("14.000");
        Grid(page).Text(0, "fobAmt").Should().Be("24.00");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "품목군", "기초", "구매 입고", "출고", "기타 증감", "기말", "F.O.B 금액", "재고 금액", "매출액");
        Grid(page).Headers.Select(h => h.Title).Should().NotContain("품목 코드");
    }

    [Fact, Trait("Id", "MM-UC-015-T03"), Trait("Rule", "MM-BR-658")]
    public void Detail_NeedsAnItemClass_ThenShowsTheItems_WithTheCodePrefixInUpperCase()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=inventory-statement-search-detail]").Change(true);

        page.Find("[data-testid=inventory-statement-toolbar-search]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=inventory-statement-message]").TextContent.Should().Contain("품목군"));
        _api.Queries.Should().BeEmpty();

        page.Find("[data-testid=inventory-statement-search-item-class]").Change("HW");
        page.Field("inventory-statement-search-item-cd").Change("bo");
        page.Find("[data-testid=inventory-statement-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/api/mm/reports/inventory-statement-detail?curDt={Today}&itemClass=HW&validFlag=Y&itemCd=BO");
        Grid(page).Column("itemCd").Should().Equal("BOLT", "NUT");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("품목군", "품목 코드", "품명", "기초");
    }

    [Fact, Trait("Id", "MM-UC-014-T03"), Trait("Rule", "MM-BR-657")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=inventory-statement-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=inventory-statement-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        page.Find("[data-testid=inventory-statement-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(1));
        page.Find("[data-testid=inventory-statement-search-item-class]").Change("FR");
        page.Find("[data-testid=inventory-statement-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/mm/reports/inventory-statement.pdf?curDt={Today}&validFlag=Y"));
        page.FindAll("[data-testid=inventory-statement-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        page.Find("[data-testid=inventory-statement-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(1));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(["Item Class", "Carry Over", "Purchase", "Onhand", "FOB Amount", "Sales Amount"]);
        page.Markup.Should().Contain("Inventory Statement").And.Contain("Show Detail").And.Contain("Report Date");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=inventory-statement-search-detail]").Change(true);

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^inventory-statement(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<InventoryStatementReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<InventoryStatementReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=inventory-statement-search-item-class] option").Should().HaveCountGreaterThan(1));
        return page;
    }

    private static DataGridPage<InventoryStatementRow> Grid(IRenderedComponent<InventoryStatementReport> page) =>
        page.DataGrid<InventoryStatementRow, InventoryStatementReport>("inventory-statement-grid");

    /// <summary>Item class HW with BOLT and NUT, warehouse MAIN (1); MM qty 3 decimals, USD 2 decimals.</summary>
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
                    "ITEM_CLASS" => new CodeItemDto[] { new("FR", "과일"), new("HW", "철물") },
                    "ITEM_TYPE" => [new("INVENTORY", "재고")],
                    "DISPLAY_OPTIONS" => [new("Y", "사용"), new("N", "미사용"), new("ALL", "전체")],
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
            if (path.EndsWith(".pdf", StringComparison.Ordinal) || path.EndsWith(".xlsx", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + InventoryStatementRoutes.Summary)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new List<InventoryStatementRowDto>
                {
                    new("HW", null, null, null, 12m, 5m, 3m, 0m, 14m, 24m, 31m, 12m),
                }));
            }
            if (path == "/" + InventoryStatementRoutes.Detail)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new List<InventoryStatementRowDto>
                {
                    new("HW", 1, "BOLT", "Hex Bolt", 10m, 5m, 3m, 0m, 12m, 24m, 30m, 12m),
                    new("HW", 2, "NUT", "Nut", 2m, 0m, 0m, 0m, 2m, 0m, 1m, 0m),
                }));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
