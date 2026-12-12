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
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Reports;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>Back order list screen /mm/back-order-list (MM-UC-007, TASK-MM-014) against a fake API.</summary>
public class BackOrderListScreenTests : BunitContext
{
    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public BackOrderListScreenTests()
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
        Services.AddHttpClient<BackOrderListApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "MM-UT-151"), Trait("Id", "MM-UC-007-T01"), Trait("Rule", "MM-BR-151")]
    public void Search_SendsTheReceiptNumberInUpperCase_AndShowsTheWaitingOrders()
    {
        var page = RenderScreen();
        _api.Reads.Should().BeEmpty("nothing is read before a search");

        Search(page, "gr2612000001");

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));
        _api.Reads.Should().Equal("Bearer token-kim GET /api/mm/back-order-list?grNo=GR2612000001");
        Grid(page).Column("itemCd").Should().Equal("BOLT", "BOLT", "NUT");
        Grid(page).Column("itemName").Should().Equal("Hex Bolt", "Hex Bolt", "Hex Nut");
        Grid(page).Column("grQty").Should().Equal("1,200.500", "1,200.500", "8.000");
        Grid(page).Column("cName").Should().Equal("ALPHA", "BETA", "ALPHA");
        Grid(page).Column("soNo").Should().Equal("SO2612000001", "SO2612/02", "SO2612000001");
        Grid(page).Column("boQty").Should().Equal("6.000", "2.500", "3.000");
        Grid(page).Text(0, "soDt").Should().NotBeEmpty();
        Grid(page).Text(1, "soDt").Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-151"), Trait("Id", "MM-UC-007-T03"), Trait("Rule", "MM-BR-151")]
    public void Rows_AreGroupedByItem()
    {
        var page = RenderScreen();

        Search(page, "GR2612000001");

        page.WaitForAssertion(() => GroupHeads(page).Should().Equal("품목: BOLT (2건)", "품목: NUT (1건)"));
        Search(page, "GR2612000001");
        page.WaitForAssertion(() => _api.Reads.Should().HaveCount(2));
        page.WaitForAssertion(() => GroupHeads(page).Should().Equal("품목: BOLT (2건)", "품목: NUT (1건)"));
    }

    [Fact, Trait("Id", "MM-UC-007-T01")]
    public void WithoutAReceiptNumber_TheSearchAsksForIt_WithoutCallingTheApi()
    {
        var page = RenderScreen();

        Search(page, " ");

        page.WaitForAssertion(() => page.Find("[data-testid=back-order-list-message]").TextContent.Should().Contain("입고 번호"));
        _api.Reads.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-151"), Trait("Rule", "MM-BR-151")]
    public void NoWaitingOrders_ShowsAnEmptyList()
    {
        var page = RenderScreen();

        Search(page, "GR9999999999");

        page.WaitForAssertion(() => _api.Reads.Should().ContainSingle());
        page.WaitForAssertion(() => page.Find("[data-testid=back-order-list-message]").TextContent.Should().NotBeEmpty());
        Grid(page).Rows.Should().BeEmpty();
    }

    [Theory, Trait("Id", "MM-UT-152"), Trait("Id", "MM-UC-007-T04"), Trait("Rule", "MM-BR-152")]
    [InlineData(0, "/sd/sales-order/SO2612000001")]
    [InlineData(1, "/sd/sales-order/SO2612%2F02")]
    public async Task TheOrderNumber_IsALinkToItsSalesOrder_AndOpeningARowOpensItToo(int row, string path)
    {
        var page = RenderScreen();
        Search(page, "GR2612000001");
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));
        var key = Grid(page).KeyOf(row);

        // The order number cell is a link (QuroGrid Link column); the browser follows it inside the app
        Grid(page).Href(row, "soNo").Should().Be(path);
        Grid(page).Href(row, "cName").Should().BeNull("only the order number is a link");
        Services.GetRequiredService<NavigationManager>().NavigateTo(Grid(page).Href(row, "soNo")!);
        Path().Should().Be(path);

        // A double-click or Enter on the row
        Services.GetRequiredService<NavigationManager>().NavigateTo("/mm/back-order-list");
        await page.InvokeAsync(() => page.FindComponent<QuroMultiGrid<BackOrderListRow>>().Instance.OnRowOpen(key));
        Path().Should().Be(path);
    }

    [Fact, Trait("Id", "MM-UC-007-T04"), Trait("Rule", "MM-BR-152")]
    public void TheOrderNumberLink_StaysInItsPlace_WithoutAnOpenButton()
    {
        var page = RenderScreen();
        Search(page, "GR2612000001");
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));

        page.WaitForAssertion(() => Grid(page).Headers.Select(h => h.Field).Should()
            .Equal("itemCd", "itemName", "grQty", "cName", "soNo", "soDt", "boQty"));
        page.FindAll("[data-testid=back-order-list-grid] a.quro-link").Should().HaveCount(3);
    }

    [Fact, Trait("Id", "MM-UC-007")]
    public void Screen_IsReadOnly()
    {
        var page = RenderScreen();
        Search(page, "GR2612000001");

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));
        foreach (var command in new[] { "new", "save", "add-row", "mark-delete", "restore-row" })
        {
            page.FindAll($"[data-testid=back-order-list-toolbar-{command}]").Should().BeEmpty();
        }
        Grid(page).IsReadOnly(0, "boQty").Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UC-007-T01")]
    public void Reset_ClearsTheReceiptNumber()
    {
        var page = RenderScreen();
        Search(page, "GR2612000001");

        page.Find("[data-testid=back-order-list-search-reset]").Click();

        (GrNo(page).GetAttribute("value") ?? "").Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void WithoutTheMenu_ShowsTheMessageOfThe403_AndNoRows()
    {
        _api.Forbidden = true;
        var page = RenderScreen();

        Search(page, "GR2612000001");

        page.WaitForAssertion(() => page.Find("[data-testid=back-order-list-message]").TextContent.Should()
            .Contain(Services.GetRequiredService<ProblemMessages>().Get("Common-E-007")));
        Grid(page).Rows.Should().BeEmpty();
    }

    [Theory]
    [InlineData("ko", "Back Order 목록", "입고 번호", new[] { "품목", "품목 이름", "입고 수량", "고객", "수주 번호", "수주일", "남은 수량" })]
    [InlineData("en", "Back Orders", "GR No", new[] { "Item", "Item Name", "GR Qty", "Customer", "SO No", "SO Date", "BO Qty" })]
    public void Labels_AreInTheUsersLanguage(string lang, string title, string condition, string[] headers)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(lang);

        var page = RenderScreen();

        page.WaitForAssertion(() => Grid(page).Headers.Select(h => h.Title).Should().Equal(headers));
        page.Markup.Should().Contain(title).And.Contain(condition);
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderScreen();
        Search(page, "GR2612000001");
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^back-order-list(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private string Path() => new Uri(Services.GetRequiredService<NavigationManager>().Uri).AbsolutePath;

    private static AngleSharp.Dom.IElement GrNo(IRenderedComponent<BackOrderList> page) =>
        page.Find("input[data-testid=back-order-list-search-gr-no]");

    private static IReadOnlyList<string> GroupHeads(IRenderedComponent<BackOrderList> page) =>
        [.. page.FindAll("[data-testid=back-order-list-grid] .quro-group-head-text").Select(e => e.TextContent.Trim())];

    private static void Search(IRenderedComponent<BackOrderList> page, string grNo)
    {
        GrNo(page).Change(grNo);
        page.Find("[data-testid=back-order-list-toolbar-search]").Click();
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<BackOrderList> RenderScreen()
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse("token-kim", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", "admin", false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles("admin");
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<BackOrderList>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=back-order-list-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<BackOrderListRow> Grid(IRenderedComponent<BackOrderList> page) =>
        page.DataGrid<BackOrderListRow, BackOrderList>("back-order-list-grid");

    /// <summary>Receipt GR2612000001: BOLT waited for by two orders and NUT by one. MM quantities have 3 decimals.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly BackOrderRowDto[] Rows =
        [
            new(1, "BOLT", "Hex Bolt", 1200.5m, 10, "ALPHA", 101, "SO2612000001", new DateOnly(2026, 12, 1), 6m, "/sd/sales-order/SO2612000001"),
            new(1, "BOLT", "Hex Bolt", 1200.5m, 11, "BETA", 102, "SO2612/02", null, 2.5m, "/sd/sales-order/SO2612%2F02"),
            new(2, "NUT", "Hex Nut", 8m, 10, "ALPHA", 101, "SO2612000001", new DateOnly(2026, 12, 1), 3m, "/sd/sales-order/SO2612000001"),
        ];

        public List<string> Reads { get; } = [];

        public bool Forbidden { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/" + LocalizationRoutes.Base)
            {
                return Task.FromResult(Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US")], [], [new DecimalSettingDto("MM", 3, "HALF_UP")])));
            }
            if (uri.AbsolutePath == "/" + BackOrderListRoutes.List)
            {
                Reads.Add($"{request.Headers.Authorization} {request.Method} {uri.PathAndQuery}");
                return Task.FromResult(Forbidden
                    ? new HttpResponseMessage(HttpStatusCode.Forbidden)
                    {
                        Content = JsonContent.Create(new { status = 403, code = "Common-E-007", args = Array.Empty<string>() }),
                    }
                    : Json(uri.Query.Contains("GR2612000001", StringComparison.Ordinal) ? Rows : []));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
