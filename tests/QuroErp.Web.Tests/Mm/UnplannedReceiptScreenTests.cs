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
using QuroErp.Contracts.Mm.UnplannedReceipts;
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
using QuroErp.Web.Mm.UnplannedReceipts;
using QuroErp.Web.Mm.Warehouses;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>Unplanned receipt screen /mm/unplanned-receipt (MM-UC-005, TASK-MM-010) against a fake API. The company is KR (base KRW).</summary>
public class UnplannedReceiptScreenTests : BunitContext
{
    private const string Screen = "unplanned-receipt";
    private const string Number = "UR2612000001";
    private readonly FakeUnplannedReceiptApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public UnplannedReceiptScreenTests()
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
        Services.AddHttpClient<UnplannedReceiptApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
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

    [Fact, Trait("Id", "MM-UC-005-T01"), Trait("Rule", "MM-BR-703")]
    public void New_StartsToday_InTheUsersDefaultWarehouse_WithRequiredHeaderFields()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=unplanned-receipt-doc-no]").TextContent.Should().Be("새 문서");
        page.FindAll("[data-testid=unplanned-receipt-status-chip]").Should().BeEmpty("a new document has no chip (entry-frame.md 1)");
        page.Field("unplanned-receipt-header-ur-dt").Value.Should().Be(DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        page.Field("unplanned-receipt-header-warehouse-code").Selected.Should().BeEquivalentTo("MAIN");
        page.Field("unplanned-receipt-header-warehouse-code").Options.Select(o => o.Code).Should().NotContain("CONSIGN", "MM-BR-710");
        foreach (var field in new[] { "ur-dt", "warehouse-code", "dept", "requestor" })
        {
            page.Find($"[data-testid=unplanned-receipt-header-{field}]").Closest(".quro-field")!.ClassList.Should().Contain(["quro-field-input", "quro-field-required"], $"{field} is required");
        }
        page.Find("[data-testid=unplanned-receipt-header-remarks]").Closest(".quro-field")!.ClassList.Should().Contain("quro-field-input").And.NotContain("quro-field-required");
        Button(page, "save").HasAttribute("disabled").Should().BeFalse();
        Button(page, "delete").HasAttribute("disabled").Should().BeTrue("disabled commands stay on the screen");
        Button(page, "upload-file").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Id", "MM-UC-005-T01"), Trait("Rule", "MM-BR-703"), Trait("Rule", "MM-BR-713"), Trait("Rule", "MM-BR-363")]
    public void AddRow_CopiesTheHeaderWarehouse_AndTheLineCanPickAnother()
    {
        var page = RenderAs("admin");
        Button(page, "add-row").Click();
        var lines = Lines(page);

        lines.Text(0, "warehouseCode").Should().Be("MAIN");
        lines.Text(0, "locationCode").Should().Be("*");
        lines.Text(0, "lotNo").Should().Be("*");
        lines.Edit(0, "warehouseCode", "WEST").Should().BeTrue();

        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(0)).WarehouseId.Should().Be(3L));
        lines.Edit(0, "onHandQty", "5").Should().BeFalse("the on-hand qty is shown only");
    }

    [Fact, Trait("Id", "MM-UT-363"), Trait("Rule", "MM-BR-363"), Trait("Rule", "MM-BR-713"), Trait("Rule", "MM-BR-007")]
    public void LotAndLocation_OpenOnlyForManagedItems_AndAKitKeepsBoth()
    {
        var page = RenderAs("admin");
        Button(page, "add-row").Click();
        var lines = Lines(page);

        lines.Edit(0, "itemCd", "BOLT").Should().BeTrue();
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(0)).ItemId.Should().Be(11L));
        lines.Edit(0, "lotNo", "L-1").Should().BeFalse("BOLT is not lot-managed (MM-BR-363)");
        lines.Edit(0, "locationCode", "A1").Should().BeFalse("BOLT is not Location-managed (MM-BR-713)");

        lines.Edit(0, "itemCd", "TOOLKIT").Should().BeTrue();
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(0)).Kit.Should().BeTrue());
        lines.Edit(0, "lotNo", "L-1").Should().BeFalse("a Kit receives its components on '*' (MM-BR-007)");

        lines.Edit(0, "itemCd", "RESIN").Should().BeTrue();
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(0)).LotManaged.Should().BeTrue());
        lines.Edit(0, "locationCode", "A1").Should().BeTrue();
        lines.Edit(0, "lotNo", "L-1").Should().BeTrue("a lot-managed item finds its Lot (MM-BR-362)");
        page.WaitForAssertion(() => _api.LotQueries.Should().Contain(q => q["itemId"] == "14" && q["warehouseId"] == "1"));
    }

    [Fact, Trait("Id", "MM-UT-202"), Trait("Rule", "MM-BR-202")]
    public void ServiceItem_IsNotOffered()
    {
        var page = RenderAs("admin");
        Button(page, "add-row").Click();
        var lines = Lines(page);

        lines.Edit(0, "itemCd", "FREIGHT");

        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(0)).ItemId.Should().BeNull("Service has no stock (MM-BR-202)"));
    }

    [Fact]
    public void LineRequest_SendsATypedLotByNumber_AndAnEmptyLotAsTheSystemLot()
    {
        new UnplannedReceiptLine { ItemId = 14, UrQty = 1m, UrAmt = 0m, WarehouseId = 1, LotNo = "l-9 " }.ToRequest().LotNo.Should().Be("L-9");
        new UnplannedReceiptLine { ItemId = 14, UrQty = 1m, UrAmt = 0m, WarehouseId = 1, LotNo = "*" }.ToRequest().LotNo.Should().BeNull();
        new UnplannedReceiptLine { ItemId = 14, UrQty = 1m, UrAmt = 0m, WarehouseId = 1, LotNo = null }.ToRequest().LotNo.Should().BeNull();
        new UnplannedReceiptLine { Id = 9, ItemId = 14, UrQty = 1m, UrAmt = 0m, WarehouseId = 1, LocationId = 51, LotId = 41, LotNo = "L-1" }
            .ToRequest().Should().Be(new SaveUnplannedReceiptLineRequest(9, 14, 1m, 0m, 1, 51, 41), "a saved line goes back as stored (MM-BR-206)");
    }

    [Fact, Trait("Id", "MM-UC-005-T01"), Trait("Rule", "MM-BR-204"), Trait("Rule", "MM-BR-208"), Trait("Rule", "MM-BR-203")]
    public void Save_PostsTheHeaderAndLines_ThenShowsTheNumberChipAndLocksTheDate()
    {
        var page = RenderAs("admin");
        FillHeader(page);
        Button(page, "add-row").Click();
        var lines = Lines(page);
        lines.Edit(0, "itemCd", "BOLT").Should().BeTrue();
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(0)).ItemId.Should().Be(11L));
        lines.Edit(0, "urQty", "10").Should().BeTrue();
        lines.Edit(0, "urAmt", "0").Should().BeTrue("0 is a free receipt (MM-BR-203)");

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Created.Should().ContainSingle());
        var request = _api.Created[0];
        (request.UrDt, request.Dept, request.Requestor, request.Remarks, request.WarehouseId, request.UpdatedAt)
            .Should().Be((DateOnly.FromDateTime(DateTime.Today), "SALES", "KIM", "Opening stock", 1L, (DateTimeOffset?)null));
        request.Lines.Should().Equal(new SaveUnplannedReceiptLineRequest(null, 11, 10m, 0m, 1, null, null, null));
        page.WaitForAssertion(() => page.Find("[data-testid=unplanned-receipt-doc-no]").TextContent.Should().Be(Number));
        page.Find("[data-testid=unplanned-receipt-status-chip]").TextContent.Should().Contain("입고됨");
        page.Field("unplanned-receipt-header-ur-dt").IsReadOnly.Should().BeTrue("a receipt with lines keeps its date (MM-BR-205)");
        page.Field("unplanned-receipt-header-requestor").IsReadOnly.Should().BeFalse("the requestor can change (MM-BR-205)");
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("저장한 줄은 고칠 수 없습니다.");
    }

    [Fact, Trait("Id", "MM-UC-005-T02"), Trait("Rule", "MM-BR-206")]
    public void SavedReceipt_LocksItsLines_AndSendsThemBackUnchanged_WithANewLine()
    {
        var page = Open();
        var lines = Lines(page);
        lines.Edit(0, "urQty", "99").Should().BeFalse("a saved line does not change (MM-BR-206)");
        lines.Edit(1, "lotNo", "L-2").Should().BeFalse();
        Button(page, "add-row").Click();
        lines = Lines(page);
        var added = Enumerable.Range(0, lines.Rows.Count).Single(i => !Frame(page).Lines.GetItem(lines.KeyOf(i)).IsSaved());
        lines.Edit(added, "itemCd", "BOLT").Should().BeTrue();
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(added)).ItemId.Should().Be(11L));
        lines.Edit(added, "urQty", "2").Should().BeTrue();
        lines.Edit(added, "urAmt", "900").Should().BeTrue();

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Updated.Should().ContainSingle());
        var request = _api.Updated[0];
        request.UpdatedAt.Should().Be(AuditTimes.Updated);
        request.Lines!.Select(l => (l.Id, l.ItemId, l.UrQty, l.UrAmt, l.WarehouseId, l.LocationId, l.LotId))
            .Should().BeEquivalentTo(new (long?, long?, decimal?, decimal?, long?, long?, long?)[]
            {
                (9801L, 11L, 5m, 2250m, 1L, 50L, 1L), (9802L, 14L, 3m, 9600m, 1L, 51L, 41L), (null, 11L, 2m, 900m, 1L, null, null),
            }, "saved lines go back unchanged (MM-BR-206)");
    }

    [Fact, Trait("Id", "MM-UC-005-T02"), Trait("Rule", "MM-BR-204"), Trait("Rule", "MM-BR-601")]
    public void DeletedSavedLine_IsLeftOut_SoTheApiTakesItBack()
    {
        var page = Open();
        var lines = Lines(page);
        lines.Select(0);
        Button(page, "mark-delete").Click();

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Updated.Should().ContainSingle());
        _api.Updated[0].Lines!.Select(l => l.Id).Should().Equal(9802L);
    }

    [Fact, Trait("Id", "MM-UC-005-T04")]
    public void SavedReceipt_Conflict_ShowsTheMessage()
    {
        var page = Open();
        page.Field("unplanned-receipt-header-remarks").Change("Late");
        _api.SaveProblem = """{"status":409,"code":"Common-E-004"}""";

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=unplanned-receipt-message]").TextContent
            .Should().Be("다른 사용자가 먼저 수정했습니다. 다시 조회한 뒤 저장하세요."));
    }

    [Fact, Trait("Id", "MM-UT-207"), Trait("Rule", "MM-BR-207")]
    public void Delete_AsksFirst_ThenDeletesWithTheVersion()
    {
        var page = Open();

        Button(page, "delete").Click();

        page.WaitForAssertion(() => _api.Deleted.Should().ContainSingle());
        _confirm.Questions.Should().ContainSingle();
        _api.Deleted[0].Should().StartWith("/api/mm/unplanned-receipts/801?updatedAt=");
    }

    [Fact, Trait("Id", "MM-UT-211"), Trait("Rule", "MM-BR-211")]
    public async Task UploadFile_OpensTheLineFileWindow_AndAddsItsLinesWithTheHeaderWarehouse()
    {
        var page = RenderAs("admin");
        Button(page, "add-row").Click();

        Button(page, "upload-file").Click();

        var upload = page.WaitForComponent<UnplannedReceiptLineUpload>();
        upload.Instance.HeaderWarehouseId.Should().Be(1L, "the window reads the file for the header warehouse (MM-BR-211)");
        await page.InvokeAsync(() => upload.Instance.LinesRead.InvokeAsync(
        [
            new UnplannedReceiptUploadLineDto(1, 14, "RESIN", "Resin", "INVENTORY", "KG", 4m, 12800m, 1),
            new UnplannedReceiptUploadLineDto(2, 11, "BOLT", "Hex Bolt", "INVENTORY", "EA", 6m, 0m, 1),
        ]));

        page.WaitForAssertion(() => page.FindAll("[data-testid=unplanned-receipt-upload-dialog]").Should().BeEmpty());
        var lines = Lines(page);
        lines.Column("itemCd").Should().Equal("", "RESIN", "BOLT");
        lines.Column("warehouseCode").Should().Equal("MAIN", "MAIN", "MAIN");
        Frame(page).Lines.GetItem(lines.KeyOf(1)).LotManaged.Should().BeTrue("the lot-managed item's Lot can be picked");
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_CanOnlyFind()
    {
        var page = RenderAs("user");

        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
        Button(page, "add-row").HasAttribute("disabled").Should().BeTrue();
        Button(page, "upload-file").HasAttribute("disabled").Should().BeTrue("disabled commands stay on the screen");
        page.Field("unplanned-receipt-header-remarks").IsReadOnly.Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UC-005-T01")]
    public void Labels_AreTheEnglishResources_InEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = Open();

        page.Find("[data-testid=unplanned-receipt-title] h1").TextContent.Should().Be("Unplanned Receipt");
        Button(page, "upload-file").TextContent.Should().Be("Upload File");
        page.Find("[data-testid=unplanned-receipt-status-chip]").TextContent.Should().Contain("Received");
        Lines(page).Headers.Select(h => h.Title).Should().Contain(
            ["Item Code", "Item Name", "Warehouse", "Location", "Lot", "Qty", "Amount", "On Hand"]);
    }

    private static void FillHeader(IRenderedComponent<UnplannedReceipt> page)
    {
        page.WaitForAssertion(() => page.Field("unplanned-receipt-header-dept").Options.Should().NotBeEmpty());
        page.Field("unplanned-receipt-header-dept").Change("SALES");
        page.Field("unplanned-receipt-header-requestor").Change("kim");
        page.Field("unplanned-receipt-header-remarks").Change("Opening stock");
    }

    private IRenderedComponent<UnplannedReceipt> RenderAs(string role, string? urNo = null)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<UnplannedReceipt>(p => p.Add(x => x.UrNo, urNo));
        page.WaitForElement("[data-testid=unplanned-receipt-header-ur-dt]");
        return page;
    }

    private IRenderedComponent<UnplannedReceipt> Open()
    {
        var page = RenderAs("admin", Number);
        page.WaitForAssertion(() => page.Find("[data-testid=unplanned-receipt-doc-no]").TextContent.Should().Be(Number));
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        return page;
    }

    private static DataGridPage<UnplannedReceiptLine> Lines(IRenderedComponent<UnplannedReceipt> page) =>
        page.DataGrid<UnplannedReceiptLine, UnplannedReceipt>("unplanned-receipt-line");

    private static QuroHeaderDetail<UnplannedReceiptHeader, UnplannedReceiptLine> Frame(IRenderedComponent<UnplannedReceipt> page) =>
        page.FindComponent<QuroHeaderDetail<UnplannedReceiptHeader, UnplannedReceiptLine>>().Instance;

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<UnplannedReceipt> page, string action) =>
        page.Find($"[data-testid={Screen}-toolbar-{action}], [data-testid={Screen}-line-{action}]");

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    // The saved receipt: BOLT 5 at 2,250 on '*' and RESIN 3 on A1 / L-1, both in MAIN
    private static UnplannedReceiptDto Receipt(SaveUnplannedReceiptRequest? saved = null)
    {
        IReadOnlyList<UnplannedReceiptLineDto> lines =
        [
            new(9801, 1, 11, "BOLT", "Hex Bolt", "EA", 1, "MAIN", 50, "*", 1, "*", 5m, 2250m, 15m),
            new(9802, 2, 14, "RESIN", "Resin", "KG", 1, "MAIN", 51, "A1", 41, "L-1", 3m, 9600m, 3m),
        ];
        if (saved?.Lines is { } requested)
        {
            lines = [.. requested.Select((l, i) => l.Id is { } id
                ? lines.First(s => s.Id == id)
                : new UnplannedReceiptLineDto(9900 + i, 10 + i, l.ItemId!.Value, "BOLT", "Hex Bolt", "EA", l.WarehouseId ?? 1, "MAIN", 50, "*", 1, "*",
                    l.UrQty!.Value, l.UrAmt!.Value, 0m))];
        }
        return new UnplannedReceiptDto(801, Number, new DateOnly(2026, 12, 5), saved?.Dept ?? "SALES", saved?.Requestor ?? "KIM",
            saved?.Remarks ?? "Opening stock", 1, "MAIN", lines.Sum(l => l.UrAmt), lines, AuditTimes.Updated, AuditTimes.Created, "setup", "kim");
    }

    /// <summary>Unplanned receipt, item, Location, Lot, localization, warehouse, profile and code API.</summary>
    private sealed class FakeUnplannedReceiptApi : HttpMessageHandler
    {
        private static readonly ItemDto[] Items =
        [
            Item(11, "BOLT", "Hex Bolt", "INVENTORY", "EA"),
            Item(12, "FREIGHT", "Freight", "SERVICE", "LOT"),
            Item(13, "TOOLKIT", "Tool Kit", "KIT", "EA"),
            Item(14, "RESIN", "Resin", "INVENTORY", "KG", lotManaged: true, locationManaged: true),
        ];

        public List<SaveUnplannedReceiptRequest> Created { get; } = [];

        public List<SaveUnplannedReceiptRequest> Updated { get; } = [];

        public List<string> Deleted { get; } = [];

        public List<System.Collections.Specialized.NameValueCollection> LotQueries { get; } = [];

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
                    "DEPARTMENT" => new CodeItemDto[] { new("SALES", "영업"), new("PURCHASE", "구매") },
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
                    return Json(new List<WarehouseOptionDto>
                    {
                        new(1, "MAIN", "Main Store", "NORMAL", true), new(2, "CONSIGN", "Consignment", "CONSIGNMENT", true),
                        new(3, "WEST", "West Store", "NORMAL", true),
                    });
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
                    LotQueries.Add(query);
                    return Json(new List<LotBalanceDto> { new(41, "L-1", 3m, 51, "A1") });
                case "/" + UnplannedReceiptRoutes.Base when request.Method == HttpMethod.Get:
                    var receipt = Receipt();
                    return Json(new List<UnplannedReceiptSummaryDto>
                    {
                        new(receipt.Id, receipt.UrNo, receipt.UrDt, receipt.Dept, receipt.Requestor, receipt.Remarks, receipt.WarehouseId,
                            receipt.WarehouseCode, receipt.Lines.Count, receipt.TotAmt, receipt.UpdatedAt),
                    });
                case "/" + UnplannedReceiptRoutes.Base when request.Method == HttpMethod.Post:
                    Created.Add((await request.Content!.ReadFromJsonAsync<SaveUnplannedReceiptRequest>(cancellationToken))!);
                    return Json(Receipt(Created[^1]));
                case "/api/mm/unplanned-receipts/801" when request.Method == HttpMethod.Put:
                    Updated.Add((await request.Content!.ReadFromJsonAsync<SaveUnplannedReceiptRequest>(cancellationToken))!);
                    if (SaveProblem is { } problem)
                    {
                        SaveProblem = null;
                        return new HttpResponseMessage(HttpStatusCode.Conflict) { Content = new StringContent(problem, null, "application/problem+json") };
                    }
                    return Json(Receipt(Updated[^1]));
                case "/api/mm/unplanned-receipts/801" when request.Method == HttpMethod.Delete:
                    Deleted.Add(request.RequestUri.PathAndQuery);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                case "/api/mm/unplanned-receipts/801":
                    return Json(Receipt());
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
