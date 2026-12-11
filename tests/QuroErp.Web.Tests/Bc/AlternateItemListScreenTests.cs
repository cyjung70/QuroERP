using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Carts;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Carts;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Pages.Bc.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Alternate item list screen /bc/alternate-item-list (BC-UC-021, TASK-BC-042) against a fake API.</summary>
public class AlternateItemListScreenTests : BunitContext
{
    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public AlternateItemListScreenTests()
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
        Services.AddHttpClient<AlternateItemListApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CartApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "BC-UC-021-T01"), Trait("Id", "SD-UT-608"), Trait("Rule", "SD-BR-608")]
    public void Opening_ReadsTheGroupWithoutTheCurrentItemGroup()
    {
        var page = Open();

        page.WaitForAssertion(() => Grid(page).Column("itemGroupCd").Should().Equal("B200", "C300"));
        _api.Reads.Should().Equal("Bearer token-kim GET /api/bc/alternate-item-groups/7/item-groups?excludeItemGroup=A100");
    }

    [Fact, Trait("Id", "BC-UC-021-T02"), Trait("Id", "SD-UT-608"), Trait("Rule", "SD-BR-608")]
    public void Rows_ShowRAndGPriceAndStock_WithTheSetDecimals_AndBlankWithoutThatItem()
    {
        var page = Open();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Column("itemClass").Should().Equal("과일", "철물");
        Grid(page).Column("rSoUsdPrc").Should().Equal("1,204.5000", "");
        Grid(page).Column("rOnhandQty").Should().Equal("12.000", "");
        Grid(page).Column("gSoUsdPrc").Should().Equal("5.2500", "9.0000");
        Grid(page).Column("gOnhandQty").Should().Equal("0.000", "-3.000");
        Grid(page).IsReadOnly(0, "rSoUsdPrc").Should().BeTrue();
        page.FindAll("[data-testid=alternate-item-list-toolbar-save]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-021-T03"), Trait("Id", "SD-UT-602"), Trait("Rule", "SD-BR-602")]
    public void AddToCart_OpensTheCartWindow_ForTheRowsItemGroup()
    {
        var page = Open();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Text(0, QuroMultiGrid<AlternateItemListRow>.OpenField).Should().Be("담기");

        Grid(page).Click(0, QuroMultiGrid<AlternateItemListRow>.OpenField);

        page.WaitForAssertion(() => page.Find("[data-testid=cart-item-group-cd]").GetAttribute("value").Should().Be("B200"));
        page.Find("[data-testid=cart-window-close]").Click();
        page.FindAll("[data-testid=cart-window]").Should().BeEmpty();
        Grid(page).Rows.Should().HaveCount(2);
    }

    [Fact, Trait("Id", "SD-UT-602"), Trait("Rule", "SD-BR-602")]
    public void AddToCart_OnARowWithNoItemToAdd_SaysSo_AndOpensNoCart()
    {
        var page = Open();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));

        Grid(page).Click(1, QuroMultiGrid<AlternateItemListRow>.OpenField);

        page.WaitForAssertion(() => page.Find("[data-testid=alternate-item-list-message-cart]").TextContent.Should()
            .Be(Services.GetRequiredService<ProblemMessages>().Get("SD-E-602", "C300")));
        page.FindAll("[data-testid=cart-window]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-608"), Trait("Rule", "SD-BR-608")]
    public void NoOtherItemGroup_ShowsAnEmptyList()
    {
        _api.Rows = [];

        var page = Open();

        page.WaitForAssertion(() => page.Find("[data-testid=alternate-item-list-message]").TextContent.Should().Be("조회된 내용이 없습니다."));
        Grid(page).Rows.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-021-T04"), Trait("Rule", "SD-BR-608")]
    public void UnknownGroup_ShowsTheMessageOfThe404()
    {
        _api.NotFound = true;

        var page = Open();

        page.WaitForAssertion(() => page.Find("[data-testid=alternate-item-list-message]").TextContent.Should()
            .Be(Services.GetRequiredService<ProblemMessages>().Get("Common-E-006", "7")));
    }

    [Fact]
    public void ByItsPath_WithoutAGroup_ReadsNothing_AndSaysWhereToOpenIt()
    {
        var page = Open(null);

        page.Find("[data-testid=alternate-item-list-no-group]").TextContent.Should().Contain("품목 카탈로그");
        page.Find("[data-testid=alternate-item-list-toolbar-search]").Click();
        _api.Reads.Should().BeEmpty();
    }

    [Theory]
    [InlineData("ko", "대체 품목 목록", new[] { "품목군", "품목 그룹", "R 판매가", "R 현재고", "G 판매가", "G 현재고" })]
    [InlineData("en", "Alternate Item List", new[] { "Item Class", "Item Group", "R Sales Price", "R On Hand", "G Sales Price", "G On Hand" })]
    public void Labels_AreInTheUsersLanguage(string lang, string title, string[] headers)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(lang);

        var page = Open();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        page.Find("[data-testid=alternate-item-list-title] h1").TextContent.Should().Be(title);
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(headers);
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<AlternateItemList> Open(long? groupId = 7)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse("token-kim", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", "admin", false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles("admin");
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<AlternateItemList>(p => p.Add(s => s.AlternateItemGroupId, groupId).Add(s => s.ExcludeItemGroup, "A100"));
        page.WaitForAssertion(() => page.FindAll("[data-testid=alternate-item-list-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<AlternateItemListRow> Grid(IRenderedComponent<AlternateItemList> page) =>
        page.DataGrid<AlternateItemListRow, AlternateItemList>("alternate-item-list-grid");

    /// <summary>B200 has an R and a G item; C300 only a G item, so it can't be added to a cart. SD prices 4 and MM quantities 3 decimals.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly string[] NotFoundArgs = ["7"];

        public List<string> Reads { get; } = [];

        public bool NotFound { get; set; }

        public AlternateItemListRowDto[] Rows { get; set; } =
        [
            new("B200", "FR", "B200", 1204.5m, 12m, "B200G", 5.25m, 0m, true),
            new("C300", "HW", null, null, null, "C300", 9m, -3m, false),
        ];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.StartsWith("/api/codes/", StringComparison.Ordinal))
            {
                return Json(path.EndsWith("ITEM_CLASS", StringComparison.Ordinal)
                    ? new CodeItemDto[] { new("FR", "과일"), new("HW", "철물") }
                    : [new("1", "1")]);
            }
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "DOCUMENT", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US")],
                    [new CountryDecimalDto("US", "SD", 4)],
                    [new DecimalSettingDto("MM", 3, "HALF_UP"), new DecimalSettingDto("SD", 2, "HALF_UP")]));
            }
            if (path == "/" + CartRoutes.SummaryOf(1))
            {
                return Json(new CartSummaryDto(1, 7m, 2));
            }
            if (path.StartsWith("/" + AlternateItemGroupRoutes.Base, StringComparison.Ordinal))
            {
                Reads.Add($"{request.Headers.Authorization} {request.Method} {request.RequestUri.PathAndQuery}");
                return NotFound
                    ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
                    {
                        Content = JsonContent.Create(new { status = 404, code = "Common-E-006", args = NotFoundArgs }),
                    })
                    : Json(Rows);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static Task<HttpResponseMessage> Json<T>(T value) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(value) });
    }
}
