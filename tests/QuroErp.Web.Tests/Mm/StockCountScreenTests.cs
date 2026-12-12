using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Bc.UserProfiles;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Contracts.Mm.Locations;
using QuroErp.Contracts.Mm.Lots;
using QuroErp.Contracts.Mm.StockCounts;
using QuroErp.Contracts.Mm.Warehouses;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Bc.UserProfiles;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Locations;
using QuroErp.Web.Mm.Lots;
using QuroErp.Web.Mm.StockCounts;
using QuroErp.Web.Mm.Warehouses;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>Stock count screen /mm/stock-count (MM-UC-006, TASK-MM-012) against a fake API. The company is KR (base KRW).</summary>
public class StockCountScreenTests : BunitContext
{
    private const string Screen = "stock-count";
    private readonly FakeStockCountApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public StockCountScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddSingleton<IQuroConfirm>(_confirm);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(http => http.BaseAddress = new Uri("http://api.test"));
        Services.AddHttpClient<StockCountApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<ItemApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LotApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<WarehouseApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<UserProfileApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        // Screens ask IScreenAccess, which reads the role from this test authorization (security.md "화면 쓰기 권한")
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "MM-UC-006-T01"), Trait("Rule", "MM-BR-703")]
    public void New_StartsToday_InTheUsersWarehouse_ListingItemsInUse()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=stock-count-doc-no]").TextContent.Should().Be("새 문서");
        page.Field("stock-count-header-ct-dt").Value.Should().Be(DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        page.Field("stock-count-header-warehouse-code").Selected.Should().BeEquivalentTo("MAIN");
        page.Field("stock-count-header-warehouse-code").Options.Select(o => o.Code).Should().NotContain("CONSIGN", "MM-BR-710");
        page.WaitForAssertion(() => page.Field("stock-count-header-valid-flag").Value.Should().Be("Y"));
        Button(page, "create-list").HasAttribute("disabled").Should().BeFalse();
        page.FindAll("[data-testid^=stock-count-line-warehouse]").Should().BeEmpty("one warehouse per count (MM-BR-703)");
    }

    [Fact, Trait("Id", "MM-UT-301"), Trait("Rule", "MM-BR-301"), Trait("Rule", "MM-BR-358")]
    public void CreateList_FillsOneLinePerLocationAndLot_WithTheBookQty()
    {
        var page = RenderAs("admin");
        page.Field("stock-count-header-ct-dt").Change("2026-12-05");

        CreateList(page);

        var lines = Lines(page);
        lines.Column("itemCd").Should().Equal("BOLT", "RESIN", "RESIN");
        lines.Column("lotNo").Should().Equal("*", "L-1", "L-2");
        var resin = Frame(page).Lines.GetItem(lines.KeyOf(1));
        (resin.ItemId, resin.LocationId, resin.LotId, resin.OldQty, resin.OldAmt, resin.NewQty, resin.DifQty)
            .Should().Be((14L, 51L, 41L, 3m, 9600m, 3m, 0m), "the count qty starts at the book qty");
        var query = _api.SheetQueries.Should().ContainSingle().Subject;
        (query["warehouseId"], query["ctDt"], query["validFlag"], query["itemId"]).Should().Be(("1", "2026-12-05", "Y", null));
    }

    [Fact, Trait("Id", "MM-UT-301"), Trait("Rule", "MM-BR-301")]
    public void CreateList_SendsTheItemCondition_AndAllItemsForTheAllOption()
    {
        var page = RenderAs("admin");
        page.Field("stock-count-header-item-cd").Change("resin");
        page.WaitForAssertion(() => page.Field("stock-count-header-valid-flag").Value.Should().Be("Y"));
        page.Find("[data-testid=stock-count-header-valid-flag-all]").Change("ALL");

        CreateList(page);

        var query = _api.SheetQueries.Should().ContainSingle().Subject;
        (query["itemId"], query["validFlag"]).Should().Be(("14", "ALL"));
    }

    [Fact, Trait("Id", "MM-UT-303"), Trait("Rule", "MM-BR-303")]
    public void ListedLine_ChangesTheCountQtyOnly_AndShowsTheDifference()
    {
        var page = RenderAs("admin");
        CreateList(page);
        var lines = Lines(page);

        lines.Edit(1, "newQty", "5").Should().BeTrue();

        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(1)).DifQty.Should().Be(2m));
        lines.Edit(1, "itemCd", "BOLT").Should().BeFalse();
        lines.Edit(1, "locationCode", "*").Should().BeFalse();
        lines.Edit(1, "lotNo", "L-2").Should().BeFalse("the listed line keeps its Lot (MM-BR-358)");
        lines.Edit(1, "difQty", "9").Should().BeFalse();
    }

    [Fact, Trait("Id", "MM-UC-006-T02"), Trait("Rule", "MM-BR-301")]
    public void CreateList_Again_AsksFirst_AndKeepsTheLinesOnNo()
    {
        var page = RenderAs("admin");
        CreateList(page);
        Lines(page).Edit(0, "newQty", "7").Should().BeTrue();
        _confirm.Answer = false;

        Button(page, "create-list").Click();

        page.WaitForAssertion(() => _confirm.Questions.Should().ContainSingle().Which.Should().Be("지금 줄을 지우고 실사 목록을 새로 만들까요?"));
        _api.SheetQueries.Should().ContainSingle("no new list after no");
        Frame(page).Lines.GetItem(Lines(page).KeyOf(0)).NewQty.Should().Be(7m);

        _confirm.Answer = true;
        Button(page, "create-list").Click();

        page.WaitForAssertion(() => _api.SheetQueries.Should().HaveCount(2));
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(3));
        Frame(page).Lines.GetItem(Lines(page).KeyOf(0)).NewQty.Should().Be(10m, "the new list starts at the book qty again");
    }

    [Fact, Trait("Id", "MM-UC-006-T01"), Trait("Rule", "MM-BR-307"), Trait("Rule", "MM-BR-308")]
    public void Save_PostsTheLines_ThenLocksTheSavedCount_ExceptTheRemarks()
    {
        var page = RenderAs("admin");
        CreateList(page);
        Lines(page).Edit(1, "newQty", "5").Should().BeTrue();
        page.Field("stock-count-header-remarks").Change("Year end");

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Created.Should().ContainSingle());
        var request = _api.Created[0];
        (request.CtDt, request.WarehouseId, request.Remarks, request.UpdatedAt)
            .Should().Be((DateOnly.FromDateTime(DateTime.Today), 1L, "Year end", (DateTimeOffset?)null));
        request.Lines!.Select(l => (l.ItemId, l.NewQty, l.LocationId, l.LotId, l.LotNo))
            .Should().Equal((11L, 10m, 50L, 1L, null), (14L, 5m, 51L, 41L, null), (14L, 2m, 51L, 42L, null));
        page.WaitForAssertion(() => page.Find("[data-testid=stock-count-doc-no]").TextContent.Should().Be("CT2612000001"));
        page.Field("stock-count-header-ct-dt").IsReadOnly.Should().BeTrue();
        page.Field("stock-count-header-warehouse-code").IsReadOnly.Should().BeTrue();
        page.Field("stock-count-header-remarks").IsReadOnly.Should().BeFalse("a saved count changes its remarks (MM-BR-307)");
        Button(page, "create-list").HasAttribute("disabled").Should().BeTrue();
        Button(page, "add-row").HasAttribute("disabled").Should().BeTrue();
        Lines(page).Edit(1, "newQty", "6").Should().BeFalse();
        Lines(page).Text(1, "difAmt").Should().Be("6,400");
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("저장한 실사는 비고만 바꿀 수 있습니다.");
    }

    [Fact, Trait("Id", "MM-UT-307"), Trait("Rule", "MM-BR-307")]
    public void SavedCount_SendsItsRemarksOnly()
    {
        var page = Open();
        page.Field("stock-count-header-remarks").Change("Checked twice");

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Updated.Should().ContainSingle());
        _api.Updated[0].Should().Be(new SaveStockCountRequest(null, null, "Checked twice", null, AuditTimes.Updated));
    }

    [Fact, Trait("Id", "MM-UC-006-T04")]
    public void SavedCount_Conflict_ShowsTheMessage()
    {
        var page = Open();
        page.Field("stock-count-header-remarks").Change("Late");
        _api.SaveProblem = """{"status":409,"code":"Common-E-004"}""";

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=stock-count-message]").TextContent
            .Should().Be("다른 사용자가 먼저 수정했습니다. 다시 조회한 뒤 저장하세요."));
    }

    [Fact, Trait("Id", "MM-UT-307"), Trait("Rule", "MM-BR-307")]
    public void Delete_AsksFirst_ThenDeletesWithTheVersion()
    {
        var page = Open();

        Button(page, "delete").Click();

        page.WaitForAssertion(() => _api.Deleted.Should().ContainSingle());
        _confirm.Questions.Should().ContainSingle();
        _api.Deleted[0].Should().StartWith("/api/mm/stock-counts/801?updatedAt=");
    }

    [Fact, Trait("Id", "MM-UT-306"), Trait("Rule", "MM-BR-306"), Trait("Rule", "MM-BR-363"), Trait("Rule", "MM-BR-713")]
    public void LineAddedByHand_PicksACountableItem_AndItsLotOnlyWhenLotManaged()
    {
        var page = RenderAs("admin");
        Button(page, "add-row").Click();
        var lines = Lines(page);

        lines.Edit(0, "itemCd", "BOLT").Should().BeTrue();

        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(0)).ItemId.Should().Be(11L));
        lines.Edit(0, "lotNo", "L-1").Should().BeFalse("BOLT is not lot-managed (MM-BR-363)");
        lines.Edit(0, "locationCode", "A1").Should().BeFalse("BOLT is not Location-managed (MM-BR-713)");
        lines.Edit(0, "newQty", "4").Should().BeTrue();
        Frame(page).Lines.GetItem(lines.KeyOf(0)).DifQty.Should().BeNull("the save reads the book of a line added by hand");

        lines.Edit(0, "itemCd", "RESIN").Should().BeTrue();

        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(0)).LotManaged.Should().BeTrue());
        lines.Edit(0, "locationCode", "A1").Should().BeTrue();
        lines.Edit(0, "lotNo", "L-1").Should().BeTrue();
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(0)).ToRequest()
            .Should().Be(new SaveStockCountLineRequest(14, 4m, null, null, "L-1"), "the save finds the typed Lot by number"));
    }

    [Fact]
    public void LineRequest_SendsATypedLotByNumber_AndAnEmptyLotAsTheSystemLot()
    {
        new StockCountLine { ItemId = 14, NewQty = 1m, LotNo = "l-9 " }.ToRequest().LotNo.Should().Be("l-9");
        new StockCountLine { ItemId = 14, NewQty = 1m, LotNo = "*" }.ToRequest().LotNo.Should().BeNull();
        new StockCountLine { ItemId = 14, NewQty = 1m, LotNo = null }.ToRequest().LotNo.Should().BeNull();
        new StockCountLine { ItemId = 14, NewQty = 1m, LotId = 41, LotNo = "L-1" }.ToRequest()
            .Should().Be(new SaveStockCountLineRequest(14, 1m, null, 41, null), "a listed line names its Lot by id");
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_CanOnlyFind()
    {
        var page = RenderAs("user");

        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
        Button(page, "add-row").HasAttribute("disabled").Should().BeTrue();
        Button(page, "create-list").HasAttribute("disabled").Should().BeTrue("disabled commands stay on the screen");
        page.Field("stock-count-header-remarks").IsReadOnly.Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UC-006-T01")]
    public void Labels_AreTheEnglishResources_InEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = Open();

        page.Find("[data-testid=stock-count-title] h1").TextContent.Should().Be("Stock Count");
        Button(page, "create-list").TextContent.Should().Be("Create List");
        Lines(page).Headers.Select(h => h.Title).Should().Contain(
            ["Item Code", "Location", "Lot", "Book Qty", "Book Value", "Count Qty", "Count Value", "Difference Qty", "Difference Value"]);
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("A saved count changes its remarks only.");
    }

    private IRenderedComponent<StockCount> RenderAs(string role, string? ctNo = null)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<StockCount>(p => p.Add(x => x.CtNo, ctNo));
        page.WaitForElement("[data-testid=stock-count-header-ct-dt]");
        return page;
    }

    private IRenderedComponent<StockCount> Open()
    {
        var page = RenderAs("admin", "CT2612000001");
        page.WaitForAssertion(() => page.Find("[data-testid=stock-count-doc-no]").TextContent.Should().Be("CT2612000001"));
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(3));
        return page;
    }

    private void CreateList(IRenderedComponent<StockCount> page)
    {
        var before = _api.SheetQueries.Count;
        Button(page, "create-list").Click();
        page.WaitForAssertion(() => _api.SheetQueries.Should().HaveCount(before + 1));
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(3));
    }

    private static DataGridPage<StockCountLine> Lines(IRenderedComponent<StockCount> page) =>
        page.DataGrid<StockCountLine, StockCount>("stock-count-line");

    private static QuroHeaderDetail<StockCountHeader, StockCountLine> Frame(IRenderedComponent<StockCount> page) =>
        page.FindComponent<QuroHeaderDetail<StockCountHeader, StockCountLine>>().Instance;

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<StockCount> page, string action) =>
        page.Find($"[data-testid={Screen}-toolbar-{action}], [data-testid={Screen}-line-{action}]");

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private static readonly StockCountSheetLineDto[] Sheet =
    [
        new(11, "BOLT", "Hex Bolt", "EA", 50, "*", 1, "*", 10m, 4500m),
        new(14, "RESIN", "Resin", "KG", 51, "A1", 41, "L-1", 3m, 9600m),
        new(14, "RESIN", "Resin", "KG", 51, "A1", 42, "L-2", 2m, 6400m),
    ];

    // The count of the sheet with RESIN L-1 counted 5 (book 3), at 3,200 a KG
    private static StockCountDto Count(IReadOnlyList<SaveStockCountLineRequest>? lines = null, string? remarks = "Year end")
    {
        var counted = Sheet.Select((s, i) =>
        {
            var newQty = lines?[i].NewQty ?? (i == 1 ? 5m : s.OldQty);
            var difQty = newQty - s.OldQty;
            var prc = s.OldQty == 0 ? 0m : s.OldAmt / s.OldQty;
            return new StockCountLineDto(9800 + i, i + 1, s.ItemId, s.ItemCd, s.ItemName, s.Unit, s.LocationId, s.LocationCode, s.LotId,
                s.LotNo, s.OldQty, s.OldAmt, newQty, s.OldAmt + difQty * prc, difQty, difQty * prc, prc);
        }).ToList();
        return new StockCountDto(
            new StockCountSummaryDto(801, "CT2612000001", new DateOnly(2026, 12, 5), 1, "MAIN", counted.Count, counted.Sum(l => l.DifAmt), remarks,
                AuditTimes.Updated),
            counted);
    }

    /// <summary>Stock count, item, Location, Lot, localization, warehouse, profile and code API.</summary>
    private sealed class FakeStockCountApi : HttpMessageHandler
    {
        private static readonly ItemDto[] Items =
        [
            Item(11, "BOLT", "Hex Bolt", "INVENTORY", "EA"),
            Item(12, "FREIGHT", "Freight", "SERVICE", "LOT"),
            Item(14, "RESIN", "Resin", "INVENTORY", "KG", lotManaged: true, locationManaged: true),
        ];

        public List<System.Collections.Specialized.NameValueCollection> SheetQueries { get; } = [];

        public List<SaveStockCountRequest> Created { get; } = [];

        public List<SaveStockCountRequest> Updated { get; } = [];

        public List<string> Deleted { get; } = [];

        /// <summary>The body of the next save's error; the save after it passes.</summary>
        public string? SaveProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            if (path.StartsWith("/api/codes/", StringComparison.Ordinal))
            {
                return Json(path["/api/codes/".Length..] switch
                {
                    "ITEM_CLASS" => new CodeItemDto[] { new("FR", "과일"), new("HW", "철물") },
                    "DISPLAY_OPTIONS" => [new("Y", "사용"), new("N", "미사용"), new("ALL", "전체")],
                    _ => [],
                });
            }
            switch (path)
            {
                case "/" + LocalizationRoutes.Base:
                    return Json(new LocalizationDto("KR", "KRW", "ko", "Asia/Seoul", "VAT", "yyyy-MM-dd", "LINE", [],
                        [new CurrencyDto("KRW", "Won", 0, "KR"), new CurrencyDto("USD", "US Dollar", 2, "US")],
                        [new CountryDecimalDto("KR", "MM", 0), new CountryDecimalDto("US", "MM", 4)],
                        [new DecimalSettingDto("MM", 2, "HALF_UP")]));
                case "/" + WarehouseRoutes.Options:
                    return Json(new List<WarehouseOptionDto> { new(1, "MAIN", "Main Store", "NORMAL", true), new(2, "CONSIGN", "Consignment", "CONSIGNMENT", true) });
                case "/" + UserProfileRoutes.Base:
                    return Json(new UserProfileDto("kim", "Kim", null, null, "ko", 1, "MAIN", "Main Store", AuditTimes.Updated));
                case "/" + ItemRoutes.Base:
                    var code = query["itemCd"];
                    var name = query["itemName"];
                    return Json(new ItemListDto([.. Items.Where(i =>
                        (string.IsNullOrEmpty(code) || i.ItemCd.StartsWith(code, StringComparison.OrdinalIgnoreCase))
                        && (string.IsNullOrEmpty(name) || (i.ItemName ?? "").Contains(name, StringComparison.OrdinalIgnoreCase)))], Items.Length));
                case "/" + LocationRoutes.Options:
                    return Json(new List<LocationOptionDto> { new(50, "*", "System"), new(51, "A1", "Shelf A1") });
                case "/" + LotRoutes.Base:
                    return Json(new List<LotBalanceDto> { new(41, "L-1", 3m, 51, "A1") });
                case "/" + StockCountRoutes.Sheet:
                    SheetQueries.Add(query);
                    return Json(new StockCountSheetDto(1, "MAIN", DateOnly.Parse(query["ctDt"]!, CultureInfo.InvariantCulture), Sheet));
                case "/" + StockCountRoutes.Base when request.Method == HttpMethod.Get:
                    var count = Count();
                    return Json(new List<StockCountSummaryDto> { count.Header });
                case "/" + StockCountRoutes.Base when request.Method == HttpMethod.Post:
                    Created.Add((await request.Content!.ReadFromJsonAsync<SaveStockCountRequest>(cancellationToken))!);
                    return Json(Count(Created[^1].Lines, Created[^1].Remarks));
                case "/api/mm/stock-counts/801" when request.Method == HttpMethod.Put:
                    Updated.Add((await request.Content!.ReadFromJsonAsync<SaveStockCountRequest>(cancellationToken))!);
                    if (SaveProblem is { } problem)
                    {
                        SaveProblem = null;
                        return new HttpResponseMessage(HttpStatusCode.Conflict) { Content = new StringContent(problem, null, "application/problem+json") };
                    }
                    return Json(Count(remarks: Updated[^1].Remarks));
                case "/api/mm/stock-counts/801" when request.Method == HttpMethod.Delete:
                    Deleted.Add(request.RequestUri.PathAndQuery);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                case "/api/mm/stock-counts/801":
                    return Json(Count());
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static ItemDto Item(long id, string code, string name, string type, string unit, bool lotManaged = false, bool locationManaged = false) => new(
            id, code, name, null, null, type, unit, null, "Y", 0m, 0m, null, null, 0m, null, null, null, null, null, null, true, "TAXABLE",
            "", 0m, 0m, 0m, AuditTimes.Created, "setup", AuditTimes.Updated, "kim", lotManaged, lotManaged ? new DateOnly(2026, 1, 1) : null,
            locationManaged);

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
