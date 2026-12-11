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
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Pages.Bc.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Alternate item screen /bc/alternate-item (BC-UC-012, TASK-BC-024) against a fake item and alternate item API.</summary>
public class AlternateItemScreenTests : BunitContext
{
    private static readonly DateTimeOffset Read = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly FakeApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public AlternateItemScreenTests()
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
        Services.AddHttpClient<AlternateItemApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<ItemApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        // Screens ask IScreenAccess, which reads the role from this test authorization (security.md "화면 쓰기 권한")
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact]
    public void Open_ShowsTheSpecColumns_AndTheRequiredGroupCode_AndSearchesNothingYet()
    {
        var page = RenderAs("admin");

        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("품목", "품목명");
        page.Find("[data-testid=alternate-item-search-group-cd]").GetAttribute("aria-required").Should().Be("true");
        page.Find("[data-testid=alternate-item-search-group-name]").HasAttribute("readonly").Should().BeTrue();
        _api.GroupReads.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-811")]
    public void Search_WithoutAGroupCode_AsksForIt_AndAddRowWaitsForAGroup()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=alternate-item-toolbar-search]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=alternate-item-message]").TextContent.Should().Be("대체 품목 그룹을(를) 입력하세요."));
        page.Find("[data-testid=alternate-item-toolbar-add-row]").HasAttribute("disabled").Should().BeTrue();
        _api.GroupReads.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-012-T03"), Trait("Id", "MM-UT-811")]
    public void Search_InLowerCase_ShowsTheGroupsItemsInCodeOrder_AndTheGroupName()
    {
        var page = SearchBolts(RenderAs("admin"));

        Grid(page).Column("itemCd").Should().Equal("BOLT", "BOLT2");
        Grid(page).Column("itemName").Should().Equal("Bolt", "Bolt M2");
        page.Find("[data-testid=alternate-item-search-group-name]").GetAttribute("value").Should().Be("Bolts");
        _api.GroupReads.Should().Equal("G-BOLT");
    }

    [Fact, Trait("Id", "BC-UC-012-T03")]
    public void Search_OfAnUnknownGroup_ShowsCommonE006()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=alternate-item-search-group-cd]").Change("NOPE");

        page.Find("[data-testid=alternate-item-toolbar-search]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=alternate-item-message]").TextContent.Should().Be("찾는 자료(NOPE)가 없습니다. 다시 조회하세요."));
        Grid(page).Rows.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-811")]
    public void GroupLookup_ListsTheGroups_AndPickingOneSearches()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=alternate-item-search-find-group]").Click();
        page.WaitForAssertion(() => page.LookupRows("alternate-item-group-lookup").Should().HaveCount(2));
        page.PickLookupRow<AlternateItemGroupRowDto, AlternateItem>("alternate-item-group-lookup", 1);

        page.WaitForAssertion(() => Grid(page).Column("itemCd").Should().Equal("NUT"));
        page.Find("[data-testid=alternate-item-search-group-cd]").GetAttribute("value").Should().Be("G-NUT");
        _api.GroupReads.Should().Equal("G-NUT");
    }

    [Fact, Trait("Id", "MM-UT-812")]
    public void TypedItemCode_FillsTheName_AndACodeThatCannotBeInAGroupIsNotTaken()
    {
        var page = SearchBolts(RenderAs("admin"));
        AddRowAtTheEnd(page);

        Grid(page).Edit(2, "itemCd", "washer").Should().BeTrue();

        Grid(page).Text(2, "itemCd").Should().Be("WASHER");
        Grid(page).Text(2, "itemName").Should().Be("Washer");
        Grid(page).IsReadOnly(2, "itemName").Should().BeTrue();
        // A service item and an item not in use cannot be in a group (MM-BR-812)
        Grid(page).Edit(2, "itemCd", "FREIGHT").Should().BeFalse();
        Grid(page).Edit(2, "itemCd", "OLDB").Should().BeFalse();
        Grid(page).Text(2, "itemCd").Should().Be("WASHER");
    }

    [Fact, Trait("Id", "MM-UT-812")]
    public async Task F4_OpensTheItemLookup_WithInventoryItemsInUseOnly()
    {
        var page = SearchBolts(RenderAs("admin"));
        AddRowAtTheEnd(page);

        var popup = Grid(page).F4Async(2, "itemCd", "");
        page.WaitForAssertion(() => page.LookupRows("alternate-item-lookup").Should().HaveCount(5));
        LookupTexts(page, "alternate-item-lookup").Should().SatisfyRespectively(
            r => r.Should().Contain("BOLT"), r => r.Should().Contain("BOLT2"), r => r.Should().Contain("NUT"), r => r.Should().Contain("SCREW"),
            r => r.Should().Contain("WASHER"));
        page.PickLookupRow<LookupRow, AlternateItem>("alternate-item-lookup", 4);

        (await popup).Should().BeTrue();
        Grid(page).Text(2, "itemCd").Should().Be("WASHER");
    }

    [Fact, Trait("Id", "BC-UC-012-T01"), Trait("Id", "MM-UT-811")]
    public void AddChangeAndDelete_AreSavedTogether_ForTheGroupThatWasRead()
    {
        var page = SearchBolts(RenderAs("admin"));

        Grid(page).Select(0);
        page.Find("[data-testid=alternate-item-toolbar-mark-delete]").Click();
        Grid(page).Edit(1, "itemCd", "WASHER");
        AddRowAtTheEnd(page);
        Grid(page).Edit(2, "itemCd", "SCREW");
        page.Find("[data-testid=alternate-item-search-group-cd]").Change("G-NUT");

        page.Find("[data-testid=alternate-item-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=alternate-item-message]").TextContent.Should().Be("저장했습니다."));
        var request = _api.Saved.Should().ContainSingle().Subject;
        request.GroupId.Should().Be(1);
        request.UpdatedAt.Should().Be(Read);
        request.MoveConfirmed.Should().BeFalse();
        request.Added.Should().Equal("SCREW");
        request.Updated.Should().Equal(new UpdatedAlternateItemRow(12, "WASHER"));
        request.Deleted.Should().Equal(11L);
        // The saved group is read again
        _api.GroupReads.Should().Equal("G-BOLT", "G-BOLT");
        _confirm.Questions.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-812")]
    public void AnItemInAnotherGroup_IsMovedAfterTheUserAgrees()
    {
        var page = SearchBolts(RenderAs("admin"));
        AddRowAtTheEnd(page);
        Grid(page).Edit(2, "itemCd", "NUT");

        page.Find("[data-testid=alternate-item-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=alternate-item-message]").TextContent.Should().Be("저장했습니다."));
        _confirm.Questions.Should().Equal("품목 NUT은(는) 대체 품목 그룹 G-NUT에 있습니다. 이 그룹으로 옮기고 저장할까요?");
        _api.Saved.Select(r => r.MoveConfirmed).Should().Equal(false, true);
        _api.Saved[1].Added.Should().Equal("NUT");
    }

    [Fact, Trait("Id", "MM-UT-812")]
    public void AnItemInAnotherGroup_IsNotMoved_WhenTheUserDeclines_AndItsRowIsSelected()
    {
        _confirm.Answer = false;
        var page = SearchBolts(RenderAs("admin"));
        AddRowAtTheEnd(page);
        Grid(page).Edit(2, "itemCd", "NUT");
        Grid(page).Select(0);

        page.Find("[data-testid=alternate-item-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=alternate-item-message]").TextContent.Should().Contain("NUT"));
        _api.Saved.Select(r => r.MoveConfirmed).Should().Equal(false);
        var data = page.FindComponent<QuroMultiGrid<AlternateItemRow>>().Instance.Data;
        data.GetItem(data.CurrentRowKey!.Value).ItemCd.Should().Be("NUT");
        Grid(page).Column("itemCd").Should().Equal("BOLT", "BOLT2", "NUT");
    }

    [Fact, Trait("Id", "BC-UC-012-T02"), Trait("Id", "MM-UT-813")]
    public void RejectedRow_IsNamedInTheMessage_AndSelected_AndTheGridKeepsTheChanges()
    {
        _api.SaveProblem = (HttpStatusCode.UnprocessableEntity, """{"status":422,"code":"MM-E-812","args":["WASHER"]}""");
        var page = SearchBolts(RenderAs("admin"));
        AddRowAtTheEnd(page);
        Grid(page).Edit(2, "itemCd", "WASHER");
        Grid(page).Select(0);

        page.Find("[data-testid=alternate-item-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=alternate-item-message]").TextContent.Should().StartWith("품목 WASHER을(를) 이 대체 품목 그룹에 넣을 수 없습니다."));
        var data = page.FindComponent<QuroMultiGrid<AlternateItemRow>>().Instance.Data;
        data.GetItem(data.CurrentRowKey!.Value).ItemCd.Should().Be("WASHER");
        Grid(page).Column("itemCd").Should().Equal("BOLT", "BOLT2", "WASHER");
        _confirm.Questions.Should().BeEmpty();
    }

    [Fact]
    public void StaleGroup_Shows409Message()
    {
        _api.SaveProblem = (HttpStatusCode.Conflict, """{"status":409,"code":"Common-E-004"}""");
        var page = SearchBolts(RenderAs("admin"));
        Grid(page).Edit(0, "itemCd", "WASHER");

        page.Find("[data-testid=alternate-item-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=alternate-item-message]").TextContent
            .Should().Be("다른 사용자가 먼저 수정했습니다. 다시 조회한 뒤 저장하세요."));
        _confirm.Questions.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public void UserWithoutFullAccess_CanOnlyRead_NewAndSaveAreDisabledNotHidden()
    {
        var page = SearchBolts(RenderAs("user"));

        page.Find("[data-testid=alternate-item-toolbar-new]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=alternate-item-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        Grid(page).IsReadOnly(0, "itemCd").Should().BeTrue();
        Grid(page).Edit(0, "itemCd", "WASHER").Should().BeFalse();
        _api.Saved.Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheEnglishTitleAndColumns()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = RenderAs("admin");

        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("Item Code", "Item Name");
        page.Find("[data-testid=alternate-item-search-find-group]").GetAttribute("aria-label").Should().Be("Find Alternate Item Group");
        page.Markup.Should().Contain("Alternate Items").And.Contain("Alternate Item Group Name");
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<AlternateItem> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<AlternateItem>();
        page.WaitForElement("[data-testid=alternate-item-search-group-cd]");
        return page;
    }

    private static IRenderedComponent<AlternateItem> SearchBolts(IRenderedComponent<AlternateItem> page)
    {
        page.Find("[data-testid=alternate-item-search-group-cd]").Change("g-bolt");
        page.Find("[data-testid=alternate-item-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Column("itemCd").Should().NotBeEmpty());
        return page;
    }

    // A new row goes after the current one; select the last row so the new row is the last
    private static void AddRowAtTheEnd(IRenderedComponent<AlternateItem> page)
    {
        Grid(page).Select(Grid(page).Rows.Count - 1);
        page.Find("[data-testid=alternate-item-toolbar-add-row]").Click();
    }

    private static IReadOnlyList<string> LookupTexts(IRenderedComponent<AlternateItem> page, string dialog) =>
        [.. page.LookupRows(dialog).Select(r => r.TextContent)];

    private static DataGridPage<AlternateItemRow> Grid(IRenderedComponent<AlternateItem> page) =>
        page.DataGrid<AlternateItemRow, AlternateItem>("alternate-item-grid");

    /// <summary>
    /// Groups G-BOLT (Bolts: BOLT, BOLT2) and G-NUT (Nuts: NUT). Items BOLT, BOLT2, NUT, SCREW (no group) and WASHER are Inventory
    /// items in use; FREIGHT (service) and OLDB (not in use) cannot be in a group. Adding NUT to another group is a move that needs
    /// the user's confirmation (409 MM-E-812 until moveConfirmed).
    /// </summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly ItemDto[] Items =
        [
            Item(11, "BOLT", "Bolt", "INVENTORY", "Y"),
            Item(12, "BOLT2", "Bolt M2", "INVENTORY", "Y"),
            Item(2, "FREIGHT", "Freight", "SERVICE", "Y"),
            Item(21, "NUT", "Nut", "INVENTORY", null),
            Item(8, "OLDB", "Old bolt", "INVENTORY", "N"),
            Item(9, "SCREW", "Screw", "INVENTORY", "Y"),
            Item(10, "WASHER", "Washer", "INVENTORY", "Y"),
        ];

        private static readonly Dictionary<string, AlternateItemGroupDto> Groups = new()
        {
            ["G-BOLT"] = new(1, "G-BOLT", "Bolts", [new(11, "BOLT", "Bolt"), new(12, "BOLT2", "Bolt M2")], Read),
            ["G-NUT"] = new(2, "G-NUT", "Nuts", [new(21, "NUT", "Nut")], Read),
        };

        public List<string> GroupReads { get; } = [];

        public List<SaveAlternateItemsRequest> Saved { get; } = [];

        public (HttpStatusCode Status, string Body)? SaveProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            if (path == "/" + ItemRoutes.Base)
            {
                var code = query["itemCd"];
                var name = query["itemName"];
                var found = Items.Where(i => (code is null || i.ItemCd.StartsWith(code, StringComparison.OrdinalIgnoreCase))
                                             && (name is null || i.ItemName!.Contains(name, StringComparison.OrdinalIgnoreCase))).ToList();
                return Json(new ItemListDto(found, found.Count));
            }
            if (path == "/" + AlternateItemGroupRoutes.Base)
            {
                return Json(Groups.Values.Select(g => new AlternateItemGroupRowDto(g.Id, g.AltItemGroupCd, g.AltItemGroupName, "HARDWARE", g.Items.Count, Read)).ToList());
            }
            if (path == $"/{AlternateItemRoutes.Base}/{AlternateItemRoutes.Batch}")
            {
                if (SaveProblem is { } problem)
                {
                    return Problem(problem.Status, problem.Body);
                }
                var body = (await request.Content!.ReadFromJsonAsync<SaveAlternateItemsRequest>(cancellationToken))!;
                Saved.Add(body);
                if (!body.MoveConfirmed && body.Added!.Contains("NUT"))
                {
                    return Problem(HttpStatusCode.Conflict, """{"status":409,"code":"MM-E-812","args":["NUT","G-NUT"]}""");
                }
                return Json(Groups.Values.Single(g => g.Id == body.GroupId));
            }
            if (path != "/" + AlternateItemRoutes.Base)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            var groupCode = query["groupCode"]!;
            GroupReads.Add(groupCode);
            return Groups.TryGetValue(groupCode, out var group)
                ? Json(group)
                : Problem(HttpStatusCode.NotFound, $$"""{"status":404,"code":"Common-E-006","args":["{{groupCode}}"]}""");
        }

        private static HttpResponseMessage Problem(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, null, "application/problem+json") };

        private static ItemDto Item(long id, string itemCd, string name, string type, string? validFlag) =>
            new(id, itemCd, name, null, null, type, "EA", "C1", validFlag, 0, 0, null, null, 0, null, null, null, null, null, null, false,
                "TAXABLE", "", 0, 0, 0, Read, "t", Read, "t");

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
