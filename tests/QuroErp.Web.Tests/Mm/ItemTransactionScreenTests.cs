using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Reports;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>Item transaction screen /mm/report-item-transactions (MM-UC-025, TASK-MM-037) against a fake API.</summary>
public class ItemTransactionScreenTests : BunitContext
{
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string Today = TodayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly string From = TodayDate.AddDays(-120).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public ItemTransactionScreenTests()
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
        Services.AddHttpClient<ItemTransactionApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<ItemApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "MM-UC-025-T07"), Trait("Rule", "MM-BR-819")]
    public void Search_NeedsAnItem_ThenSendsTheLast120Days_AndShowsTheRowsWithTheirTypes()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=item-transactions-search-from]").GetAttribute("value").Should().Be(From);
        page.Find("[data-testid=item-transactions-search-to]").GetAttribute("value").Should().Be(Today);

        page.Find("[data-testid=item-transactions-toolbar-search]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=item-transactions-message]").TextContent.Should().Contain("품목"));
        _api.Queries.Should().BeEmpty();

        PickItem(page);
        page.Find("[data-testid=item-transactions-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(4));
        _api.Queries.Should().Equal($"/api/mm/reports/item-transactions?itemId=12&from={From}&to={Today}");
        Grid(page).Column("docTypeText").Should().Equal("창고 이동", "창고 이동", "출하", "발주");
        Grid(page).Text(0, "qty").Should().Be("-2.000");
        Grid(page).Text(2, "amount").Should().Be("60.00");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("일자", "번호", "유형", "거래처", "창고", "수량", "금액");
    }

    [Fact, Trait("Id", "MM-UC-025-T09"), Trait("Rule", "MM-BR-819")]
    public void Open_GoesToTheDocumentScreen_OnlyForATypeThatHasOne()
    {
        var page = RenderAs("admin");
        PickItem(page);
        page.Find("[data-testid=item-transactions-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(4));
        var navigation = Services.GetRequiredService<NavigationManager>();
        var before = navigation.Uri;

        Grid(page).Click(0, QuroMultiGrid<ItemTransactionRow>.OpenField);
        navigation.Uri.Should().Be(before);

        Grid(page).Click(2, QuroMultiGrid<ItemTransactionRow>.OpenField);
        navigation.Uri.Should().EndWith("/sd/shipment/SH-0001");
    }

    [Theory, Trait("Id", "MM-UC-025-T09"), Trait("Rule", "MM-BR-819")]
    [InlineData("PO", "/mm/purchase-order/PO-1")]
    [InlineData("GR", "/mm/goods-receipt/PO-1")]
    [InlineData("SO", "/sd/sales-order/PO-1")]
    [InlineData("SH", "/sd/shipment/PO-1")]
    [InlineData("IV", "/sd/sales-invoice/PO-1")]
    [InlineData("CM", "/sd/credit-memo/PO-1")]
    [InlineData("UR", null)]
    [InlineData("TR", null)]
    [InlineData("CT", null)]
    public void DocumentLink_OfEachType(string type, string? link) => ItemTransactionGrid.DocumentLink(type, "PO-1").Should().Be(link);

    [Fact, Trait("Id", "MM-UC-025-T07"), Trait("Rule", "MM-BR-819")]
    public void OpenedWithAnItem_FillsTheItem_AndSearches()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/mm/report-item-transactions?itemId=12");

        var page = RenderAs("admin");

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(4));
        page.Find("[data-testid=item-transactions-search-item]").GetAttribute("value").Should().Be("CABLE Cable Reel");
        _api.Queries.Should().Equal($"/api/mm/reports/item-transactions?itemId=12&from={From}&to={Today}");
    }

    [Fact]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=item-transactions-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=item-transactions-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        PickItem(page);
        page.Find("[data-testid=item-transactions-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(4));
        page.Find("[data-testid=item-transactions-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/mm/reports/item-transactions.pdf?itemId=12&from={From}&to={Today}"));
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");
        PickItem(page);

        page.Find("[data-testid=item-transactions-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(4));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(["Trans Date", "Trans No", "Trans Type", "Business Partner", "Qty", "Amount"]);
        Grid(page).Column("docTypeText").Should().Contain(["Stock Transfer", "Shipment", "Purchase Order"]);
        page.Markup.Should().Contain("Item Transactions");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^item-transactions(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void PickItem(IRenderedComponent<ItemTransactionReport> page)
    {
        page.Find("[data-testid=item-transactions-search-item-lookup]").Click();
        page.WaitForAssertion(() => page.LookupRows("item-transactions-search-item-dialog").Should().NotBeEmpty());
        page.PickLookupRow<ItemDto, ItemTransactionReport>("item-transactions-search-item-dialog", 0);
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<ItemTransactionReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<ItemTransactionReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=item-transactions-grid]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<ItemTransactionRow> Grid(IRenderedComponent<ItemTransactionReport> page) =>
        page.DataGrid<ItemTransactionRow, ItemTransactionReport>("item-transactions-grid");

    /// <summary>Item CABLE (12) with a transfer MAIN → SUB, a shipment and a purchase order; MM qty 3 decimals, USD 2 decimals.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly DateTimeOffset Updated = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        private static readonly DateOnly Day = new(2026, 11, 4);

        public List<string> Queries { get; } = [];

        public List<string> Files { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Task.FromResult(Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US")], [new CountryDecimalDto("US", "MM", 4)], [new DecimalSettingDto("MM", 3, "HALF_UP")])));
            }
            if (path == "/" + ItemRoutes.Base)
            {
                return Task.FromResult(Json(new ItemListDto([Item(12, "CABLE", "Cable Reel")], 1)));
            }
            if (path == $"/{ItemRoutes.Base}/12")
            {
                return Task.FromResult(Json(Item(12, "CABLE", "Cable Reel")));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + ItemTransactionRoutes.Base)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new List<ItemTransactionRowDto>
                {
                    new(Day.AddDays(2), "TR-0001", "TR", 4, null, "MAIN", -2m, 0m, null),
                    new(Day.AddDays(2), "TR-0001", "TR", 4, null, "SUB", 2m, 0m, null),
                    new(Day.AddDays(1), "SH-0001", "SH", 2, "Customer A", "MAIN", -3m, 60m, "USD"),
                    new(Day, "PO-0001", "PO", 1, "Vendor A", "MAIN", 10m, 100m, "USD"),
                }));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static ItemDto Item(long id, string code, string name) => new(
            id, code, name, null, null, "INVENTORY", "EA", null, "Y", 0m, 10m, null, null, 0m, null, null, null, null, null, null, true,
            "TAXABLE", "", 0m, 0m, 0m, Updated, "setup", Updated, "kim");

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
