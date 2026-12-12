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

/// <summary>Item stock list screen /mm/report-item-list (MM-UC-009, TASK-MM-017, TASK-MM-019) against a fake API.</summary>
public class ItemListScreenTests : BunitContext
{
    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public ItemListScreenTests()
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
        Services.AddHttpClient<ItemListApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<WarehouseApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "MM-UC-009-T02"), Trait("Rule", "MM-BR-651")]
    public void Search_WithTheDefaults_SendsInventoryUseYAllStock2000RowsAndPage1()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=item-list-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal("/api/mm/reports/item-list?itemType=INVENTORY&validFlag=Y&stockOption=All&rows=2000&page=1");
    }

    [Fact, Trait("Id", "MM-UC-009-T01"), Trait("Rule", "MM-BR-651"), Trait("Rule", "MM-BR-652")]
    public void Search_SendsTheConditions_AndShowsTheColumns_WithQtyAndPriceDecimals()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=item-list-search-item-class]").Change("HW");
        page.Field("item-list-search-item-cd").Change("bo");
        page.Find("[data-testid=item-list-search-warehouse]").Change("1");
        page.Find("[data-testid=item-list-search-stock-option]").Change("Minus");
        page.Find("[data-testid=item-list-search-valid-flag-all]").Change("ALL");
        page.Find("[data-testid=item-list-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal(
            "/api/mm/reports/item-list?itemType=INVENTORY&itemClass=HW&itemCd=BO&validFlag=ALL&stockOption=Minus&warehouseId=1&rows=2000&page=1");
        Grid(page).Column("itemCd").Should().Equal("BOLT", "NUT");
        Grid(page).Text(0, "onhandQty").Should().Be("12.000");
        Grid(page).Text(0, "reorderPoint").Should().Be("20.000");
        Grid(page).Text(1, "reorderPoint").Should().BeEmpty();
        Grid(page).Text(0, "usdPrc").Should().Be("1.5000");
        Grid(page).Text(0, "upcCode").Should().Be("880001");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "미사용", "품목군", "품목 코드", "품명", "현재고", "재주문점", "판매 단가", "F.O.B", "이번 달 판매 수량", "위치", "바코드", "이미지");
    }

    [Fact, Trait("Id", "MM-UT-652"), Trait("Rule", "MM-BR-652")]
    public void Open_ShowsTheItemImage_OrSaysThereIsNone()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=item-list-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));

        Grid(page).Click(0, QuroMultiGrid<ItemListRow>.OpenField);
        page.WaitForAssertion(() => page.Find("[data-testid=item-list-image] img").GetAttribute("src").Should().StartWith("/bc/item-image/BOLT"));

        Grid(page).Click(1, QuroMultiGrid<ItemListRow>.OpenField);
        page.WaitForAssertion(() => page.Find("[data-testid=item-list-image-none]").TextContent.Trim().Should().Be("이미지가 없습니다."));

        page.Find("[data-testid=item-list-image-close]").Click();
        page.FindAll("[data-testid=item-list-image]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-653"), Trait("Rule", "MM-BR-653")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=item-list-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=item-list-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        page.Find("[data-testid=item-list-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        page.Find("[data-testid=item-list-search-item-class]").Change("FR");
        page.Find("[data-testid=item-list-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal("/api/mm/reports/item-list.pdf?itemType=INVENTORY&validFlag=Y&stockOption=All&rows=2000"));
        page.FindAll("[data-testid=item-list-message-print]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-654"), Trait("Rule", "MM-BR-654")]
    public void Search_ReadsAPageOf100Rows_AndExcelIsTheServersFileOfEveryRow()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=item-list-search-item-class]").Change("HW");
        page.Find("[data-testid=item-list-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));

        page.Find("[data-testid=item-list-search-item-class]").Change("FR");
        page.Find("[data-testid=item-list-toolbar-export]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal(
            "/api/mm/reports/item-list.xlsx?itemType=INVENTORY&itemClass=HW&validFlag=Y&stockOption=All&rows=2000"));
        _api.Queries.Should().OnlyContain(q => q.EndsWith("&page=1", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "MM-UT-653"), Trait("Rule", "MM-BR-653")]
    public void Excel_BeforeASearch_SendsTheConditionsOnTheScreen()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=item-list-search-item-class]").Change("FR");

        page.Find("[data-testid=item-list-toolbar-export]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal("/api/mm/reports/item-list.xlsx?itemType=INVENTORY&itemClass=FR&validFlag=Y&stockOption=All&rows=2000"));
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        page.Find("[data-testid=item-list-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(["Not Used", "Item Code", "On Hand", "Reorder Point", "Sales Price", "Bar Code"]);
        page.Markup.Should().Contain("Item List").And.Contain("Stock Option").And.Contain("Max Rows").And.Contain("Stock &lt; 0");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^item-list(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<ItemListReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<ItemListReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=item-list-search-item-class] option").Should().HaveCountGreaterThan(1));
        return page;
    }

    private static DataGridPage<ItemListRow> Grid(IRenderedComponent<ItemListReport> page) =>
        page.DataGrid<ItemListRow, ItemListReport>("item-list-grid");

    /// <summary>Item class HW with BOLT (an image) and NUT, warehouse MAIN (1); MM qty 3 decimals, MM unit price 4 decimals.</summary>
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
                    "ITEM_TYPE" => [new("INVENTORY", "재고품"), new("SERVICE", "서비스")],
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
            if (path == "/" + ItemListRoutes.Base)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new ItemListPageDto(
                [
                    new(1, "BOLT", "Hex Bolt", "HW", false, 12m, 20m, 3m, 1.5m, 4m, "A-01", "880001", true),
                    new(2, "NUT", "Nut", "HW", true, -2m, null, null, null, 0m, null, null, false),
                ],
                2)));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
