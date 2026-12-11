using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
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
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Cart screen /bc/cart (BC-UC-017, TASK-BC-034) against a fake cart, code and localization API.</summary>
public class CartScreenTests : BunitContext
{
    private readonly FakeCartApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public CartScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddSingleton<IQuroConfirm>(_confirm);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(Configure);
        Services.AddHttpClient<CartApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "SD-UT-601")]
    public void Open_ShowsTheItemGroup_AndTheTotalOfCart1_WhenNoNumberWasPicked()
    {
        var page = Open("A100");

        Value(page, "cart-item-group-cd").Should().Be("A100");
        Value(page, "cart-item-name").Should().Be("APPLE");
        page.Find("[data-testid=cart-item-group-cd]").HasAttribute("readonly").Should().BeTrue();
        page.Find("[data-testid=cart-item-name]").HasAttribute("readonly").Should().BeTrue();
        Value(page, "cart-cart-no").Should().Be("1");
        Value(page, "cart-qty").Should().Be("0.00");
        Value(page, "cart-total-qty").Should().Be("5.00");
        _api.Calls.Should().Equal("GET /api/bc/carts/1/summary");
    }

    [Fact, Trait("Id", "SD-UT-601")]
    public void Open_StartsWithTheCartNumberPickedLast()
    {
        JSInterop.Setup<string?>("quroCart.load").SetResult("3");

        var page = Open("A100");

        Value(page, "cart-cart-no").Should().Be("3");
        _api.Calls.Should().Equal("GET /api/bc/carts/3/summary");
    }

    [Fact, Trait("Id", "SD-UT-601")]
    public void PickingACartNumber_KeepsItInTheSession_AndShowsItsTotal()
    {
        var page = Open("A100");

        page.Find("[data-testid=cart-cart-no]").Change("2");

        page.WaitForAssertion(() => Value(page, "cart-total-qty").Should().Be("10.00"));
        JSInterop.VerifyInvoke("quroCart.save").Arguments.Should().Equal("2");
    }

    [Fact, Trait("Id", "SD-UT-602"), Trait("Id", "SD-UT-603")]
    public void Save_AddsTheQuantityOfTheItemGroup_ShowsTheNewTotal_AndPutsTheQuantityBackToZero()
    {
        var page = Open("A100");
        page.Find("[data-testid=cart-qty]").Change("2.5");

        page.Find("[data-testid=cart-toolbar-save]").Click();

        page.WaitForAssertion(() => Value(page, "cart-total-qty").Should().Be("7.50"));
        _api.Adds.Should().Equal(new AddCartItemRequest("A100", 2.5m));
        Value(page, "cart-qty").Should().Be("0.00");
        page.Find("[data-testid=cart-message]").TextContent.Should().Be("저장했습니다.");
    }

    [Fact, Trait("Id", "BC-UC-017-T03"), Trait("Id", "SD-UT-602")]
    public void Save_TheApiRejects_ShowsItsMessage_AndKeepsTheQuantity()
    {
        var page = Open("A100");
        page.Find("[data-testid=cart-qty]").Change("-1");

        page.Find("[data-testid=cart-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=cart-message]").TextContent.Should().StartWith("장바구니에 담을 수 없습니다."));
        Value(page, "cart-qty").Should().Be("-1.00");
        Value(page, "cart-total-qty").Should().Be("5.00");
    }

    [Theory, Trait("Id", "SD-UT-604")]
    [InlineData(true)]
    [InlineData(false)]
    public void Clear_EmptiesThePickedCart_OnlyAfterTheUserAgrees(bool agrees)
    {
        _confirm.Answer = agrees;
        var page = Open("A100");
        page.Find("[data-testid=cart-cart-no]").Change("2");
        page.WaitForAssertion(() => Value(page, "cart-total-qty").Should().Be("10.00"));

        page.Find("[data-testid=cart-toolbar-clear]").Click();

        _confirm.Questions.Should().Equal("장바구니 2의 줄을 모두 지울까요?");
        page.WaitForAssertion(() => Value(page, "cart-total-qty").Should().Be(agrees ? "0.00" : "10.00"));
        _api.Calls.Where(c => c.StartsWith("DELETE", StringComparison.Ordinal)).Should()
            .Equal(agrees ? ["DELETE /api/bc/carts/2/items"] : Array.Empty<string>());
    }

    [Fact]
    public void FromTheMenu_ThereIsNoItemGroup_SoSaveIsDisabled_AndTheCartCanBeEmptied()
    {
        var page = Open(null);

        page.Find("[data-testid=cart-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=cart-qty]").HasAttribute("readonly").Should().BeTrue();
        page.FindAll("[data-testid=cart-no-item-group]").Should().ContainSingle();
        page.Find("[data-testid=cart-toolbar-clear]").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void WithoutWriteAccess_SaveAndClearAreDisabled_AndAnotherCartCanStillBeShown()
    {
        var page = Open("A100", role: "user");

        page.Find("[data-testid=cart-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=cart-toolbar-clear]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=cart-cart-no]").Change("2");
        page.WaitForAssertion(() => Value(page, "cart-total-qty").Should().Be("10.00"));
    }

    [Theory]
    [InlineData("A100", "admin")]
    [InlineData(null, "admin")] // from the menu
    [InlineData("A100", "user")] // without write access
    public void Contents_OpensTheCartContentsScreen(string? itemGroupCd, string role)
    {
        var page = Open(itemGroupCd, role);
        var button = page.Find("[data-testid=cart-toolbar-contents]");
        button.HasAttribute("disabled").Should().BeFalse();

        button.Click();

        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/bc/cart-detail");
        _confirm.Questions.Should().BeEmpty();
    }

    [Fact]
    public void Contents_InTheWindow_OpensTheCartContentsScreen_WithoutAsking()
    {
        SignIn("admin");
        var window = Render<CartWindow>(p => p.Add(w => w.ItemGroupCd, "A100").Add(w => w.ItemName, "APPLE"));
        window.WaitForElement("[data-testid=cart-qty]").Change("3");

        window.Find("[data-testid=cart-window] [data-testid=cart-toolbar-contents]").Click();

        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/bc/cart-detail");
        _confirm.Questions.Should().BeEmpty();
    }

    [Fact]
    public void Labels_AreEnglishInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = Open("A100");

        page.Find("[data-testid=cart-title] h1").TextContent.Should().Be("Cart");
        page.Find("[data-testid=cart-toolbar-clear]").TextContent.Should().Be("Empty Cart");
    }

    private static string? Value(IRenderedComponent<Cart> page, string testId) => page.Find($"[data-testid={testId}]").GetAttribute("value");

    private void SignIn(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse("token-kim", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
    }

    private IRenderedComponent<Cart> Open(string? itemGroupCd, string role = "admin")
    {
        SignIn(role);
        var page = Render<Cart>(p => p.Add(c => c.ItemGroupCd, itemGroupCd).Add(c => c.ItemName, itemGroupCd is null ? null : "APPLE"));
        page.WaitForAssertion(() =>
        {
            Value(page, "cart-total-qty").Should().NotBeNullOrEmpty();
            page.FindAll("[data-testid=cart-cart-no] option").Should().HaveCountGreaterThan(2);
        });
        return page;
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>Cart n starts with n × 5 in it; an add of a quantity not over 0 is SD-E-602.</summary>
    private sealed class FakeCartApi : HttpMessageHandler
    {
        private readonly Dictionary<int, decimal> _totals = new() { [1] = 5m, [2] = 10m, [3] = 15m };

        public List<string> Calls { get; } = [];

        public List<AddCartItemRequest> Adds { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/codes/CART_NO")
            {
                return Json(new CodeItemDto[] { new("1", "1"), new("2", "2"), new("3", "3") });
            }
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "DOCUMENT", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US")], [], [new DecimalSettingDto("SD", 2, "HALF_UP")]));
            }
            if (!path.StartsWith("/" + CartRoutes.Base, StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            Calls.Add($"{request.Method} {path}");
            var cartNo = int.Parse(path.Split('/')[4], CultureInfo.InvariantCulture);
            if (request.Method == HttpMethod.Delete)
            {
                _totals[cartNo] = 0m;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            if (request.Method == HttpMethod.Post)
            {
                var add = (await request.Content!.ReadFromJsonAsync<AddCartItemRequest>(cancellationToken))!;
                if (add.Qty is not > 0)
                {
                    return Json(new { status = 422, code = "SD-E-602", args = new[] { add.ItemGroupCd } }, HttpStatusCode.UnprocessableEntity);
                }
                Adds.Add(add);
                _totals[cartNo] += add.Qty.Value;
            }
            return Json(new CartSummaryDto(cartNo, _totals[cartNo], 1));
        }

        private static HttpResponseMessage Json<T>(T value, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = JsonContent.Create(value) };
    }
}
