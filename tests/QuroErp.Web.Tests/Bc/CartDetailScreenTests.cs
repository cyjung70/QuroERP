using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Carts;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Carts;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Pages.Bc.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Cart contents screen /bc/cart-detail (BC-UC-020, TASK-BC-040) against a fake API.</summary>
public class CartDetailScreenTests : BunitContext
{
    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public CartDetailScreenTests()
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
        Services.AddHttpClient<CartApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "BC-UC-020-T01"), Trait("Id", "SD-UT-601"), Trait("Rule", "SD-BR-601")]
    public void Opening_ReadsMyCart1_WithTheTokenAndNoUserInTheRequest()
    {
        var page = RenderScreen();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Reads.Should().Equal("Bearer token-kim GET /api/bc/carts/1/items");
        page.Find("select[data-testid=cart-detail-search-cart-no]").GetAttribute("value").Should().Be("1");
    }

    [Fact, Trait("Id", "BC-UC-020-T02"), Trait("Id", "SD-UT-605"), Trait("Rule", "SD-BR-605")]
    public void Search_ReadsTheChosenCart_AndEveryCartWhenBlank()
    {
        var page = RenderScreen();

        Choose(page, "2");
        page.WaitForAssertion(() => Grid(page).Column("cartNo").Should().Equal("2"));
        Choose(page, "");

        page.WaitForAssertion(() => Grid(page).Column("cartNo").Should().Equal("1", "1", "2"));
        _api.Reads.Select(r => r.Split(' ')[^1]).Should().Equal(
            "/api/bc/carts/1/items", "/api/bc/carts/2/items", "/api/bc/carts/items");
    }

    [Fact, Trait("Id", "BC-UC-020-T03"), Trait("Id", "SD-UT-605"), Trait("Rule", "SD-BR-605")]
    public void Rows_KeepTheOrderOfTheApi_AndShowTheQuantityWithTheSdDecimals()
    {
        var page = RenderScreen();
        Choose(page, "");

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));
        Grid(page).Column("rowNo").Should().Equal("1", "2", "3");
        Grid(page).Column("itemCd").Should().Equal("BOLT", "", "BOLT");
        Grid(page).Column("itemName").Should().Equal("Hex Bolt", "", "Hex Bolt");
        Grid(page).Column("qty").Should().Equal("1,200.500", "2.000", "3.000");
    }

    [Fact, Trait("Id", "SD-UT-605"), Trait("Rule", "SD-BR-605")]
    public void Screen_IsReadOnly()
    {
        var page = RenderScreen();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        foreach (var command in new[] { "new", "save", "add-row", "mark-delete", "restore-row" })
        {
            page.FindAll($"[data-testid=cart-detail-toolbar-{command}]").Should().BeEmpty();
        }
        Grid(page).IsReadOnly(0, "qty").Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UC-020-T02")]
    public void Reset_PutsTheCartNumberBackTo1()
    {
        var page = RenderScreen();
        Choose(page, "2");
        page.WaitForAssertion(() => Grid(page).Column("cartNo").Should().Equal("2"));

        page.Find("[data-testid=cart-detail-search-reset]").Click();

        page.Find("select[data-testid=cart-detail-search-cart-no]").GetAttribute("value").Should().Be("1");
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void WithoutTheMenu_ShowsTheMessageOfThe403_AndNoRows()
    {
        _api.Forbidden = true;

        var page = RenderScreen();

        page.WaitForAssertion(() => page.Find("[data-testid=cart-detail-message]").TextContent.Should()
            .Contain(Services.GetRequiredService<ProblemMessages>().Get("Common-E-007")));
        Grid(page).Rows.Should().BeEmpty();
    }

    [Theory]
    [InlineData("ko", "장바구니 내용", new[] { "줄 번호", "장바구니 번호", "품목 코드", "품목 이름", "수량" })]
    [InlineData("en", "Cart Contents", new[] { "No.", "Cart No", "Item Code", "Item Name", "Qty" })]
    public void Labels_AreInTheUsersLanguage(string lang, string title, string[] headers)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(lang);

        var page = RenderScreen();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(headers);
        page.Markup.Should().Contain(title);
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderScreen();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^cart-detail(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Choose(IRenderedComponent<CartDetail> page, string cartNo)
    {
        page.Find("select[data-testid=cart-detail-search-cart-no]").Change(cartNo);
        page.Find("[data-testid=cart-detail-toolbar-search]").Click();
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<CartDetail> RenderScreen()
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse("token-kim", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", "admin", false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles("admin");
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<CartDetail>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=cart-detail-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<CartDetailRow> Grid(IRenderedComponent<CartDetail> page) =>
        page.DataGrid<CartDetailRow, CartDetail>("cart-detail-grid");

    /// <summary>Cart 1: BOLT 1200.5 and a line whose item no longer exists; cart 2: BOLT 3. SD quantities have 3 decimals.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public List<string> Reads { get; } = [];

        public bool Forbidden { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            if (path == "/api/codes/CART_NO")
            {
                return Task.FromResult(Json(new CodeItemDto[] { new("1", "1"), new("2", "2") }));
            }
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Task.FromResult(Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US")], [], [new DecimalSettingDto("SD", 3, "HALF_UP")])));
            }
            if (path.StartsWith("/" + CartRoutes.Base, StringComparison.Ordinal))
            {
                Reads.Add($"{request.Headers.Authorization} {request.Method} {uri.PathAndQuery}");
                if (Forbidden)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
                    {
                        Content = JsonContent.Create(new { status = 403, code = "Common-E-007", args = Array.Empty<string>() }),
                    });
                }
                CartItemDto[]? lines = path switch
                {
                    "/api/bc/carts/1/items" => [new(1, 1, 2, 1, "BOLT", "Hex Bolt", 1200.5m), new(2, 1, 1, null, null, null, 2m)],
                    "/api/bc/carts/2/items" => [new(1, 2, 1, 1, "BOLT", "Hex Bolt", 3m)],
                    "/api/bc/carts/items" =>
                        [new(1, 1, 2, 1, "BOLT", "Hex Bolt", 1200.5m), new(2, 1, 1, null, null, null, 2m), new(3, 2, 1, 1, "BOLT", "Hex Bolt", 3m)],
                    _ => null,
                };
                return Task.FromResult(lines is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : Json(lines));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
