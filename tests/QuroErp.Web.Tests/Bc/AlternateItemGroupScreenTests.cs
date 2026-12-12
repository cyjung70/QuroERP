using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Pages.Bc.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Alternate item group screen /bc/alternate-item-group (BC-UC-019, TASK-BC-038) against a fake group and code API.</summary>
public class AlternateItemGroupScreenTests : BunitContext
{
    private static readonly DateTimeOffset Read = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public AlternateItemGroupScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddSingleton<IQuroConfirm>(new FakeConfirm());
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(Configure);
        Services.AddHttpClient<AlternateItemGroupApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        // Screens ask IScreenAccess, which reads the role from this test authorization (security.md "화면 쓰기 권한")
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact]
    public void Open_ShowsTheSpecColumns_AndTheRequiredItemClass_AndSearchesNothingYet()
    {
        var page = RenderAs("admin");

        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("대체 품목 그룹 코드", "대체 품목 그룹 이름");
        page.Find("[data-testid=alternate-item-group-search-item-class]").GetAttribute("aria-required").Should().Be("true");
        page.Markup.Should().Contain("대체 품목 그룹");
        _api.Reads.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-810")]
    public void Search_WithoutAnItemClass_AsksForIt()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=alternate-item-group-toolbar-search]").Click();

        page.WaitForAssertion(() => Message(page).Should().Be("품목군을(를) 입력하세요."));
        _api.Reads.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-019-T03"), Trait("Id", "MM-UT-810")]
    public void Search_ShowsTheGroupsOfTheItemClass()
    {
        var page = SearchHardware(RenderAs("admin"));

        Grid(page).Column("altItemGroupCd").Should().Equal("FASTENER", "SPARE");
        Grid(page).Column("altItemGroupName").Should().Equal("Fasteners", "Spare parts");
        _api.Reads.Should().Equal("HW");
    }

    [Fact, Trait("Id", "BC-UC-019-T01"), Trait("Id", "MM-UT-813")]
    public void AddChangeAndDelete_AreSavedTogether_ForTheItemClassThatWasRead()
    {
        var page = SearchHardware(RenderAs("admin"));

        Grid(page).Edit(0, "altItemGroupName", "Bolts and nuts");
        Grid(page).Select(1);
        page.Find("[data-testid=alternate-item-group-toolbar-mark-delete]").Click();
        page.Find("[data-testid=alternate-item-group-toolbar-add-row]").Click();
        Grid(page).Edit(2, "altItemGroupCd", "washer");
        Grid(page).Edit(2, "altItemGroupName", "Washers");
        page.Find("[data-testid=alternate-item-group-search-item-class]").Change("FR");

        page.Find("[data-testid=alternate-item-group-toolbar-save]").Click();

        page.WaitForAssertion(() => Message(page).Should().Be("저장했습니다."));
        var request = _api.Saved.Should().ContainSingle().Subject;
        request.ItemClass.Should().Be("HW");
        request.Added.Should().Equal(new AlternateItemGroupInsert("WASHER", "Washers"));
        request.Updated.Should().Equal(new AlternateItemGroupUpdate(21, "FASTENER", "Bolts and nuts", Read));
        request.Deleted.Should().Equal(new AlternateItemGroupDelete(22, Read));
    }

    [Theory, Trait("Id", "BC-UC-019-T02"), Trait("Id", "MM-UT-810"), Trait("Id", "MM-UT-813")]
    [InlineData(HttpStatusCode.UnprocessableEntity, """{"status":422,"code":"MM-E-810","args":["SPARE"]}""", "대체 품목 그룹 'SPARE'을(를) 저장할 수 없습니다.")]
    [InlineData(HttpStatusCode.Conflict, """{"status":409,"code":"MM-E-814","args":["SPARE"]}""", "대체 품목 그룹 SPARE에 품목이 있어 지울 수 없습니다.")]
    public void RejectedRow_IsNamedInTheMessage_AndSelected_AndTheGridKeepsTheChanges(HttpStatusCode status, string problem, string message)
    {
        _api.SaveProblem = (status, problem);
        var page = SearchHardware(RenderAs("admin"));
        Grid(page).Edit(0, "altItemGroupName", "Bolts");
        Grid(page).Select(0);

        page.Find("[data-testid=alternate-item-group-toolbar-save]").Click();

        page.WaitForAssertion(() => Message(page).Should().StartWith(message));
        var data = page.FindComponent<QuroMultiGrid<AlternateItemGroupRow>>().Instance.Data;
        data.GetItem(data.CurrentRowKey!.Value).AltItemGroupCd.Should().Be("SPARE");
        Grid(page).Column("altItemGroupName")[0].Should().Be("Bolts");
    }

    [Fact, Trait("Id", "MM-UT-813")]
    public void StaleRow_Shows409Message()
    {
        _api.SaveProblem = (HttpStatusCode.Conflict, """{"status":409,"code":"Common-E-004"}""");
        var page = SearchHardware(RenderAs("admin"));
        Grid(page).Edit(0, "altItemGroupName", "Bolts");

        page.Find("[data-testid=alternate-item-group-toolbar-save]").Click();

        page.WaitForAssertion(() => Message(page).Should().Be("다른 사용자가 먼저 수정했습니다. 다시 조회한 뒤 저장하세요."));
    }

    [Fact]
    public void AddRow_WaitsForASearchedItemClass_AndNewClearsIt()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=alternate-item-group-search-item-class]").Change("HW");
        page.Find("[data-testid=alternate-item-group-toolbar-add-row]").HasAttribute("disabled").Should().BeTrue();

        SearchHardware(page);
        page.Find("[data-testid=alternate-item-group-toolbar-add-row]").HasAttribute("disabled").Should().BeFalse();
        page.Find("[data-testid=alternate-item-group-toolbar-new]").Click();

        page.WaitForAssertion(() => Grid(page).Column("altItemGroupCd").Should().BeEmpty());
        page.Find("[data-testid=alternate-item-group-toolbar-add-row]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public void UserWithoutFullAccess_CanOnlyRead()
    {
        var page = SearchHardware(RenderAs("user"));
        Grid(page).Select(0);

        page.Find("[data-testid=alternate-item-group-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=alternate-item-group-toolbar-add-row]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=alternate-item-group-toolbar-mark-delete]").HasAttribute("disabled").Should().BeTrue();
        Grid(page).Edit(0, "altItemGroupName", "X").Should().BeFalse();
        _api.Saved.Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheEnglishTitleAndColumns()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = RenderAs("admin");

        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("Alt Item Group Code", "Alt Item Group Name");
        page.Markup.Should().Contain("Alternate Item Groups").And.Contain("Item Class");
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<AlternateItemGroup> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<AlternateItemGroup>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=alternate-item-group-search-item-class] option").Should().HaveCountGreaterThan(1));
        return page;
    }

    private static IRenderedComponent<AlternateItemGroup> SearchHardware(IRenderedComponent<AlternateItemGroup> page)
    {
        page.Find("[data-testid=alternate-item-group-search-item-class]").Change("HW");
        page.Find("[data-testid=alternate-item-group-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Column("altItemGroupCd").Should().NotBeEmpty());
        return page;
    }

    private static string Message(IRenderedComponent<AlternateItemGroup> page) =>
        page.Find("[data-testid=alternate-item-group-message]").TextContent;

    private static DataGridPage<AlternateItemGroupRow> Grid(IRenderedComponent<AlternateItemGroup> page) =>
        page.DataGrid<AlternateItemGroupRow, AlternateItemGroup>("alternate-item-group-grid");

    /// <summary>Item classes FR and HW; HW has FASTENER (2 items) and SPARE (no items).</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly List<AlternateItemGroupRowDto> Hardware =
        [
            new(21, "FASTENER", "Fasteners", "HW", 2, Read),
            new(22, "SPARE", "Spare parts", "HW", 0, Read),
        ];

        public List<string> Reads { get; } = [];

        public List<SaveAlternateItemGroupsRequest> Saved { get; } = [];

        public (HttpStatusCode Status, string Body)? SaveProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.StartsWith("/api/codes/", StringComparison.Ordinal))
            {
                return Json(path["/api/codes/".Length..] == "ITEM_CLASS"
                    ? new CodeItemDto[] { new("FR", "과일"), new("HW", "철물") }
                    : []);
            }
            if (path == $"/{AlternateItemGroupRoutes.Base}/{AlternateItemGroupRoutes.Batch}")
            {
                if (SaveProblem is { } problem)
                {
                    return new HttpResponseMessage(problem.Status) { Content = new StringContent(problem.Body, null, "application/problem+json") };
                }
                Saved.Add((await request.Content!.ReadFromJsonAsync<SaveAlternateItemGroupsRequest>(cancellationToken))!);
                return Json(Hardware);
            }
            if (path != "/" + AlternateItemGroupRoutes.Base)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            var itemClass = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["itemClass"]!;
            Reads.Add(itemClass);
            return Json(itemClass == "HW" ? Hardware : []);
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
