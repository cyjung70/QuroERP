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
using QuroErp.Contracts.Sd.Catalog;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Carts;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.Catalog;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>Item catalog screen /sd/item-catalog (SD-UC-028, TASK-SD-034) against a fake item catalog, code and localization API.</summary>
public class ItemCatalogScreenTests : BunitContext
{
    private readonly FakeCatalogApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public ItemCatalogScreenTests()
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
        Services.AddHttpClient<ItemCatalogApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<AlternateItemListApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CartApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "SD-UC-028-T01"), Trait("Id", "SD-UT-606")]
    public void Search_SendsTheConditionsInUpperCase_FromTheFirstPage_AndShowsTheCardsAndThePageList()
    {
        var page = Open();
        page.Find("[data-testid=item-catalog-search-cvalid-flag-y]").HasAttribute("checked").Should().BeTrue();
        page.Find("[data-testid=item-catalog-search-item-class]").Change("FR");
        page.Find("[data-testid=item-catalog-search-item-cd]").Change("a1");
        page.Find("[data-testid=item-catalog-search-item-nm]").Change("app");

        page.Find("[data-testid=item-catalog-toolbar-search]").Click();

        page.WaitForAssertion(() => page.FindAll("[data-testid=item-catalog-card]").Should().HaveCount(2));
        _api.Searches.Should().Equal("/api/sd/item-catalog?itemClass=FR&itemCd=A1&itemNm=APP&cvalidFlag=Y&page=1");
        page.FindAll("[data-testid=item-catalog-card-group]").Select(e => e.TextContent).Should().Equal("A100", "B200");
        page.FindAll("[data-testid=item-catalog-card-class]").Select(e => e.TextContent).Should().Equal("과일", "철물");
        page.FindAll("[data-testid=item-catalog-page]").Select(e => e.TextContent.Trim()).Should().Equal("A100 ~ B200", "C300");
        page.Find("[data-testid=item-catalog-page][data-page='1']").GetAttribute("aria-current").Should().Be("page");
        page.Find("[data-testid=item-catalog-count]").TextContent.Should().Be("품목 그룹 3개");
        page.FindAll("[role=toolbar] button").Select(b => b.GetAttribute("data-testid")).Should().Equal("item-catalog-toolbar-search");
    }

    [Fact, Trait("Id", "SD-UC-028-T01")]
    public void Page_ReadsTheNextPageWithTheSearchedConditions()
    {
        var page = Open();
        page.Find("[data-testid=item-catalog-search-item-class]").Change("FR");
        page.Find("[data-testid=item-catalog-toolbar-search]").Click();
        page.WaitForAssertion(() => page.FindAll("[data-testid=item-catalog-card]").Should().HaveCount(2));
        // A condition changed after the search does not go with the page
        page.Find("[data-testid=item-catalog-search-item-cd]").Change("ZZ");

        page.Find("[data-testid=item-catalog-page][data-page='2']").Click();

        page.WaitForAssertion(() => page.FindAll("[data-testid=item-catalog-card-group]").Select(e => e.TextContent).Should().Equal("C300"));
        _api.Searches.Last().Should().Be("/api/sd/item-catalog?itemClass=FR&cvalidFlag=Y&page=2");
        page.Find("[data-testid=item-catalog-page][data-page='2']").GetAttribute("aria-current").Should().Be("page");
    }

    [Fact, Trait("Id", "SD-UC-028-T02"), Trait("Id", "SD-UC-028-T03")]
    public void Card_ShowsEveryItemOfTheGroup_WithPriceAndStock_AndItemsNotInUseRed()
    {
        var page = Search();

        var items = page.FindAll("[data-testid=item-catalog-card]")[0].QuerySelectorAll("[data-testid=item-catalog-card-item]");
        items.Select(r => string.Join('|', r.QuerySelectorAll("td").Select(c => c.TextContent))).Should()
            .Equal("A100|4.0000|12.000", "A100G|5.5000|0.000", "A100X||3.000");
        items.Select(r => r.GetAttribute("data-not-in-use")).Should().Equal("false", "false", "true");
        items[2].ClassList.Should().Contain("item-catalog-not-in-use");
    }

    [Fact, Trait("Id", "SD-UC-028-T04"), Trait("Id", "SD-UT-607")]
    public void CardImage_IsTheItemGroupImage_OrAnEmptyPlace()
    {
        var page = Search();

        var cards = page.FindAll("[data-testid=item-catalog-card]");
        cards[0].QuerySelector("img")!.GetAttribute("src").Should().Be("/bc/item-image/A100?v=0");
        cards[1].QuerySelector("img").Should().BeNull();
        cards[1].QuerySelector("[data-testid=item-catalog-card-no-image]")!.TextContent.Should().Be("이미지 없음");
    }

    [Fact, Trait("Id", "SD-UT-607"), Trait("Rule", "SD-BR-607")]
    public void CardImage_Click_OpensTheLargeImageOfTheGroup()
    {
        var page = Search();

        page.Find("[data-testid=item-catalog-card-picture]").Click();

        page.Find("[data-testid=item-catalog-card-picture-window] img").GetAttribute("src").Should().Be("/bc/item-image/A100?v=0");
    }

    [Fact, Trait("Id", "SD-UT-607")]
    public void Card_HasAlternatesOnlyWithAnAlternateGroup()
    {
        var page = Search();

        var cards = page.FindAll("[data-testid=item-catalog-card]");
        cards[0].QuerySelector("[data-testid=item-catalog-card-alternates]")!.HasAttribute("disabled").Should().BeFalse();
        cards[1].QuerySelector("[data-testid=item-catalog-card-alternates]").Should().BeNull();
    }

    [Fact, Trait("Id", "SD-UT-602"), Trait("Id", "SD-UT-607")]
    public void AddToCart_IsDisabled_OnlyOnACardWithNoItemToAdd()
    {
        var page = Search();
        page.FindAll("[data-testid=item-catalog-card-add-to-cart]").Select(b => b.HasAttribute("disabled")).Should().Equal(false, false);

        page.Find("[data-testid=item-catalog-page][data-page='2']").Click();

        page.WaitForAssertion(() => page.FindAll("[data-testid=item-catalog-card-group]").Select(e => e.TextContent).Should().Equal("C300"));
        page.Find("[data-testid=item-catalog-card-add-to-cart]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "SD-UT-602"), Trait("Id", "SD-UT-607")]
    public void AddToCart_OpensTheCartWindow_WithTheCardsItemGroup_AndCloseClosesIt()
    {
        var page = Search();
        page.FindAll("[data-testid=cart-window]").Should().BeEmpty();

        // The second card is a group whose code is not the code of its item
        page.FindAll("[data-testid=item-catalog-card-add-to-cart]")[1].Click();

        page.WaitForAssertion(() => page.Find("[data-testid=cart-total-qty]").GetAttribute("value").Should().Be("7.0000"));
        page.Find("[data-testid=cart-item-group-cd]").GetAttribute("value").Should().Be("B200");
        page.Find("[data-testid=cart-item-name]").GetAttribute("value").Should().Be("BOLT");
        page.Find("[data-testid=item-catalog-title] h1").TextContent.Should().Be("품목 카탈로그");

        page.Find("[data-testid=cart-window-close]").Click();
        page.FindAll("[data-testid=cart-window]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-607"), Trait("Id", "SD-UT-608"), Trait("Rule", "SD-BR-608")]
    public void Alternates_OpensTheListWindow_WithTheCardsAlternateGroup_WithoutItsItemGroup_AndCloseClosesIt()
    {
        var page = Search();
        page.FindAll("[data-testid=alternate-item-list-window]").Should().BeEmpty();

        page.Find("[data-testid=item-catalog-card-alternates]").Click();

        page.WaitForAssertion(() => _api.AlternateReads.Should().Equal("/api/bc/alternate-item-groups/7/item-groups?excludeItemGroup=A100"));
        var window = page.FindComponent<AlternateItemListWindow>().Instance;
        window.AlternateItemGroupId.Should().Be(7);
        window.ExcludeItemGroup.Should().Be("A100");
        page.Find("[data-testid=alternate-item-list-title] h1").TextContent.Should().Be("대체 품목 목록");

        page.Find("[data-testid=alternate-item-list-window-close]").Click();
        page.FindAll("[data-testid=alternate-item-list-window]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-028-T01")]
    public void Search_WithNoCards_ShowsNoData()
    {
        _api.Empty = true;
        var page = Open();

        page.Find("[data-testid=item-catalog-toolbar-search]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=item-catalog-message]").TextContent.Should().Be("조회된 내용이 없습니다."));
        page.FindAll("[data-testid=item-catalog-card]").Should().BeEmpty();
        page.FindAll("[data-testid=item-catalog-pages]").Should().BeEmpty();
    }

    [Fact]
    public void Labels_AreEnglishInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = Search();

        page.Find("[data-testid=item-catalog-title] h1").TextContent.Should().Be("Item Catalog");
        page.Find("[data-testid=item-catalog-count]").TextContent.Should().Be("3 item groups");
        page.Find("[data-testid=item-catalog-card-add-to-cart]").TextContent.Should().Be("Add to Cart");
    }

    private IRenderedComponent<ItemCatalog> Open()
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse("token-kim", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", "user", false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<ItemCatalog>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=item-catalog-search-item-class] option").Should().HaveCountGreaterThan(1));
        return page;
    }

    private IRenderedComponent<ItemCatalog> Search()
    {
        var page = Open();
        page.Find("[data-testid=item-catalog-toolbar-search]").Click();
        page.WaitForAssertion(() => page.FindAll("[data-testid=item-catalog-card]").Should().HaveCount(2));
        return page;
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>
    /// Item catalog, code and localization API: three item groups over two pages of two (the screen shows what the API pages).
    /// Group A100 has an image, three items (one not in use) and an alternate group; B200 has neither.
    /// </summary>
    private sealed class FakeCatalogApi : HttpMessageHandler
    {
        private static readonly ItemCatalogCardDto A100 = new("A100", "FR", true, "A100", 7,
        [
            new(1, "A100", "APPLE", "FR", "R", 4m, 12m, false),
            new(2, "A100G", "APPLE GOLD", "FR", "G", 5.5m, 0m, false),
            new(3, "A100X", "APPLE OLD", "FR", null, null, 3m, true),
        ]);

        private static readonly ItemCatalogCardDto B200 = new("B200", "HW", false, "B200R", null, [new(4, "B200R", "BOLT", "HW", null, 1.5m, 40m, false)]);

        private static readonly ItemCatalogCardDto C300 = new("C300", "HW", false, null, null, [new(5, "C300", "NUT", "HW", "G", 0.5m, 0m, false)]);

        public List<string> Searches { get; } = [];

        public List<string> AlternateReads { get; } = [];

        public bool Empty { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.StartsWith("/api/codes/", StringComparison.Ordinal))
            {
                return Json(path["/api/codes/".Length..] switch
                {
                    "ITEM_CLASS" => new CodeItemDto[] { new("FR", "과일"), new("HW", "철물") },
                    "DISPLAY_OPTIONS" => [new("Y", "사용"), new("N", "미사용"), new("ALL", "전체")],
                    _ => [],
                });
            }
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "DOCUMENT", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US")],
                    [new CountryDecimalDto("US", "MM", 2), new CountryDecimalDto("US", "SD", 4)],
                    [new DecimalSettingDto("MM", 3, "HALF_UP"), new DecimalSettingDto("SD", 4, "HALF_UP")]));
            }
            if (path == "/" + CartRoutes.SummaryOf(1))
            {
                return Json(new CartSummaryDto(1, 7m, 2));
            }
            if (path.StartsWith("/" + AlternateItemGroupRoutes.Base, StringComparison.Ordinal))
            {
                AlternateReads.Add(request.RequestUri.PathAndQuery);
                return Json(new AlternateItemListRowDto[] { new("D400", "FR", "D400", 6m, 1m, null, null, null, true) });
            }
            if (path == "/" + ItemCatalogRoutes.Base)
            {
                Searches.Add(request.RequestUri.PathAndQuery);
                if (Empty)
                {
                    return Json(new ItemCatalogPageDto(1, 18, 0, [], []));
                }
                var number = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["page"] == "2" ? 2 : 1;
                IReadOnlyList<ItemCatalogPageRangeDto> pages = [new(1, "A100", "B200"), new(2, "C300", "C300")];
                return Json(new ItemCatalogPageDto(number, 18, 3, pages, number == 1 ? [A100, B200] : [C300]));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static Task<HttpResponseMessage> Json<T>(T value) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(value) });
    }
}
