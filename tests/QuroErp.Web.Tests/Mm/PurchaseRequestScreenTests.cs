using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.FieldPolicies;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Bc.UserProfiles;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Mm.PurchaseRequests;
using QuroErp.Contracts.Mm.Vendors;
using QuroErp.Contracts.Mm.Warehouses;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Bc.UserProfiles;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.PurchaseRequests;
using QuroErp.Web.Mm.Vendors;
using QuroErp.Web.Mm.Warehouses;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>Purchase request screen /mm/purchase-request (MM-UC-031, TASK-MM-046) against a fake API.</summary>
public class PurchaseRequestScreenTests : BunitContext
{
    private const string Screen = "purchase-request";
    private const string Number = "PR2612000001";
    private readonly FakePurchaseRequestApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public PurchaseRequestScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddSingleton<IQuroConfirm>(_confirm);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddScoped<FieldPolicyCache>();
        Services.AddHttpClient<AuthApiClient>(http => http.BaseAddress = new Uri("http://api.test"));
        Services.AddHttpClient<PurchaseRequestApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<ItemApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<VendorApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<WarehouseApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<UserProfileApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<FieldPolicyApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        // Screens ask IScreenAccess, which reads the role from this test authorization (security.md "화면 쓰기 권한")
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "MM-UT-551"), Trait("Rule", "MM-BR-551")]
    public void New_IsTheSignedInUsers_DatedToday_WithTheEntryFrameStyles()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=purchase-request-doc-no]").TextContent.Should().Be("새 문서");
        page.FindAll("[data-testid=purchase-request-status-chip]").Should().BeEmpty("a new document has no chip (entry-frame.md 1)");
        var today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        page.Field("purchase-request-header-request-dt").Value.Should().Be(today);
        page.Field("purchase-request-header-need-dt").Value.Should().Be(today);
        page.Field("purchase-request-header-requester-id").Value.Should().Be("Kim", "the requester is the signed-in user (MM-BR-551)");
        foreach (var field in new[] { "request-dt", "need-dt" })
        {
            page.Find($"[data-testid=purchase-request-header-{field}]").Closest(".quro-field")!.ClassList
                .Should().Contain(["quro-field-input", "quro-field-required"], $"{field} is required");
        }
        page.Find("[data-testid=purchase-request-header-remarks]").Closest(".quro-field")!.ClassList
            .Should().Contain("quro-field-input").And.NotContain("quro-field-required");
        foreach (var field in new[] { "request-no", "requester-id", "status" })
        {
            page.Field($"purchase-request-header-{field}").IsReadOnly.Should().BeTrue($"{field} is shown only");
        }
        Button(page, "save").HasAttribute("disabled").Should().BeFalse();
        Button(page, "delete").HasAttribute("disabled").Should().BeTrue("disabled commands stay on the screen");
        Button(page, "close").HasAttribute("disabled").Should().BeTrue();
        Button(page, "reopen").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-TS-008"), Trait("Rule", "BC-BR-430")]
    public void FieldPolicies_AreReadForThePurchaseRequest_AndDrawTheSpecificationFields()
    {
        var page = RenderAs("admin");

        page.WaitForAssertion(() => _api.PolicyScreens.Should().Contain("Mm.PurchaseRequest"));
        foreach (var field in new[] { "request-no", "requester-id", "request-dt", "need-dt", "status", "remarks" })
        {
            page.FindAll($"[data-testid=purchase-request-header-{field}]").Should().ContainSingle($"{field} is a specification field");
        }
        page.Find("[data-testid=purchase-request-header-need-dt]").Closest(".quro-field")!.QuerySelector("label")!.TextContent
            .Should().Be("필요일*", "the label comes from the policy's label key");
        Lines(page).Headers.Select(h => h.Title).Should().ContainInOrder("품목", "수량", "창고", "희망 공급자", "발주 수량");
    }

    [Fact, Trait("Id", "BC-UT-434"), Trait("Rule", "BC-BR-434")]
    public void CompanyPolicies_ApplyToTheHeaderAndTheLineColumns()
    {
        _api.Policies =
        [
            Policy("Remarks", FieldPolicyStates.Required),
            Policy("Line.VendorId", FieldPolicyStates.Hidden),
        ];

        var page = RenderAs("admin");

        page.WaitForAssertion(() => page.Find("[data-testid=purchase-request-header-remarks]").Closest(".quro-field")!.ClassList
            .Should().Contain("quro-field-required"));
        Lines(page).Headers.Select(h => h.Title).Should().NotContain("희망 공급자", "a HIDDEN column is not drawn");
    }

    [Fact, Trait("Id", "MM-UC-031-T01"), Trait("Rule", "MM-BR-551"), Trait("Rule", "MM-BR-552"), Trait("Rule", "MM-BR-554")]
    public void Save_PostsTheHeaderAndLines_ThenShowsTheNumberAndTheOpenChip()
    {
        var page = RenderAs("admin");
        page.Field("purchase-request-header-need-dt").Change(DateTime.Today.AddDays(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        page.Field("purchase-request-header-remarks").Change("Restock");
        Button(page, "add-row").Click();
        var lines = Lines(page);
        lines.Text(0, "warehouseCode").Should().Be("MAIN", "a new line takes the user's warehouse");
        lines.Edit(0, "itemCd", "BOLT").Should().BeTrue();
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(0)).ItemId.Should().Be(11L));
        lines.Edit(0, "qty", "5").Should().BeTrue();
        lines.Edit(0, "vendorName", "ACME").Should().BeTrue();
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(0)).VendorId.Should().Be(701L));

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Created.Should().ContainSingle());
        var request = _api.Created[0];
        (request.RequestDt, request.NeedDt, request.Remarks, request.UpdatedAt).Should().Be(
            (DateOnly.FromDateTime(DateTime.Today), (DateOnly?)DateOnly.FromDateTime(DateTime.Today.AddDays(7)), "Restock",
                (DateTimeOffset?)null));
        JsonSerializer.Serialize(request, JsonSerializerOptions.Web).Should().NotContainEquivalentOf("requester",
            "the API takes the signed-in user as the requester (MM-BR-551)");
        request.Lines.Should().ContainSingle().Which.Should().Be(
            new SavePurchaseRequestLineRequest { Id = null, ItemId = 11, Qty = 5m, WarehouseId = 1, VendorId = 701 });
        page.WaitForAssertion(() => page.Find("[data-testid=purchase-request-doc-no]").TextContent.Should().Be(Number));
        page.Find("[data-testid=purchase-request-status-chip]").TextContent.Should().Contain("미결");
        Button(page, "close").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Id", "MM-UT-014"), Trait("Rule", "MM-BR-014")]
    public void KitItem_IsNotOffered()
    {
        var page = RenderAs("admin");
        Button(page, "add-row").Click();
        var lines = Lines(page);

        lines.Edit(0, "itemCd", "TOOLKIT");

        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(0)).ItemId.Should().BeNull("only Inventory and Service (MM-BR-014)"));
    }

    [Fact, Trait("Id", "MM-UT-556"), Trait("Rule", "MM-BR-556"), Trait("Rule", "MM-BR-555")]
    public void OrderedLine_KeepsItsItem_AndCannotBeRemoved_ButItsQtyCanChange()
    {
        var page = Open();
        var lines = Lines(page);

        lines.Column("orderedQty").Should().Equal("5.00", "0.00");
        lines.Edit(0, "itemCd", "PAPER").Should().BeFalse("an ordered line keeps its item (MM-BR-556)");
        lines.Edit(0, "qty", "8").Should().BeTrue("the API keeps the qty at or above the ordered qty");
        lines.Edit(0, "orderedQty", "1").Should().BeFalse("purchase orders set the ordered qty (MM-BR-555)");
        lines.Select(0);
        Button(page, "mark-delete").HasAttribute("disabled").Should().BeTrue("an ordered line cannot be removed (MM-BR-556)");
        lines.Select(1);
        Button(page, "mark-delete").HasAttribute("disabled").Should().BeFalse();
        lines.Edit(1, "itemCd", "BOLT").Should().BeTrue();
        Button(page, "delete").HasAttribute("disabled").Should().BeTrue("a request with ordered lines cannot be deleted");
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("발주된 줄은 지울 수 없고");
    }

    [Fact, Trait("Id", "MM-UT-553"), Trait("Rule", "MM-BR-553")]
    public void Close_AsksFirst_ThenClosesWithTheVersion_AndLocksTheRequest()
    {
        var page = Open();

        Button(page, "close").Click();

        page.WaitForAssertion(() => _api.Actions.Should().ContainSingle().Which.Should().Be(("close", AuditTimes.Updated)));
        _confirm.Questions.Should().ContainSingle();
        page.WaitForAssertion(() => page.Find("[data-testid=purchase-request-status-chip]").TextContent.Should().Contain("닫힘"));
        Button(page, "save").HasAttribute("disabled").Should().BeTrue("a closed request does not change (MM-BR-553)");
        Button(page, "close").HasAttribute("disabled").Should().BeTrue();
        Button(page, "reopen").HasAttribute("disabled").Should().BeFalse();
        page.Field("purchase-request-header-remarks").IsReadOnly.Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UT-553"), Trait("Rule", "MM-BR-553")]
    public void Reopen_OpensAClosedRequest()
    {
        _api.Status = PurchaseRequestStatus.Closed;
        var page = Open();
        Button(page, "reopen").HasAttribute("disabled").Should().BeFalse();

        Button(page, "reopen").Click();

        page.WaitForAssertion(() => _api.Actions.Should().ContainSingle().Which.Action.Should().Be("reopen"));
        page.WaitForAssertion(() => page.Find("[data-testid=purchase-request-status-chip]").TextContent.Should().Contain("발주됨"));
        Button(page, "save").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Id", "MM-UC-031-T04")]
    public void SavedRequest_SendsItsLinesWithIds_AndTheVersion()
    {
        var page = Open();
        page.Field("purchase-request-header-remarks").Change("Later");

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Updated.Should().ContainSingle());
        var request = _api.Updated[0];
        request.UpdatedAt.Should().Be(AuditTimes.Updated);
        JsonSerializer.Serialize(request, JsonSerializerOptions.Web).Should().NotContainEquivalentOf("requester",
            "a change keeps the stored requester (MM-BR-551)");
        request.Lines.Select(l => (l.Id, l.ItemId, l.Qty, l.WarehouseId, l.VendorId)).Should().Equal(
            (9801L, 11L, 5m, 1L, 701L), (9802L, 14L, 3m, 3L, (long?)null));
    }

    [Fact, Trait("Id", "MM-UC-031-T04")]
    public void Conflict_ShowsTheMessage()
    {
        var page = Open();
        page.Field("purchase-request-header-remarks").Change("Late");
        _api.SaveProblem = """{"status":409,"code":"Common-E-004"}""";

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=purchase-request-message]").TextContent
            .Should().Be("다른 사용자가 먼저 수정했습니다. 다시 조회한 뒤 저장하세요."));
    }

    [Fact, Trait("Id", "MM-UT-556"), Trait("Rule", "MM-BR-556")]
    public void Delete_OfARequestWithoutOrderedLines_AsksFirst_ThenDeletesWithTheVersion()
    {
        _api.Ordered = 0m;
        var page = Open();

        Button(page, "delete").Click();

        page.WaitForAssertion(() => _api.Deleted.Should().ContainSingle());
        _api.Deleted[0].Should().StartWith("/api/mm/purchase-requests/801?updatedAt=");
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_CanOnlyFind()
    {
        var page = RenderAs("user");

        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
        Button(page, "add-row").HasAttribute("disabled").Should().BeTrue();
        Button(page, "close").HasAttribute("disabled").Should().BeTrue("disabled commands stay on the screen");
        page.Field("purchase-request-header-remarks").IsReadOnly.Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UC-031-T04")]
    public void Labels_AreTheEnglishResources_InEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = Open();

        page.Find("[data-testid=purchase-request-title] h1").TextContent.Should().Be("Purchase Request");
        Button(page, "close").TextContent.Should().Be("Close");
        Button(page, "reopen").TextContent.Should().Be("Reopen");
        page.Find("[data-testid=purchase-request-status-chip]").TextContent.Should().Contain("Ordered");
        Lines(page).Headers.Select(h => h.Title).Should().Contain(
            ["Item", "Item Name", "Qty", "Warehouse", "Preferred Vendor", "Ordered Qty", "Remaining Qty"]);
    }

    private static FieldPolicyDto Policy(string property, string state) =>
        new($"Mm.PurchaseRequest.{property}", state, null, $"Mm.PurchaseRequest.{property}", "COMPANY");

    private IRenderedComponent<PurchaseRequest> RenderAs(string role, string? requestNo = null)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<PurchaseRequest>(p => p.Add(x => x.RequestNo, requestNo));
        page.WaitForElement("[data-testid=purchase-request-header-request-dt]");
        return page;
    }

    private IRenderedComponent<PurchaseRequest> Open()
    {
        var page = RenderAs("admin", Number);
        page.WaitForAssertion(() => page.Find("[data-testid=purchase-request-doc-no]").TextContent.Should().Be(Number));
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        return page;
    }

    private static DataGridPage<PurchaseRequestLine> Lines(IRenderedComponent<PurchaseRequest> page) =>
        page.DataGrid<PurchaseRequestLine, PurchaseRequest>("purchase-request-line");

    private static QuroHeaderDetail<PurchaseRequestHeader, PurchaseRequestLine> Frame(IRenderedComponent<PurchaseRequest> page) =>
        page.FindComponent<QuroHeaderDetail<PurchaseRequestHeader, PurchaseRequestLine>>().Instance;

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<PurchaseRequest> page, string action) =>
        page.Find($"[data-testid={Screen}-toolbar-{action}], [data-testid={Screen}-line-{action}]");

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>Purchase request, item, vendor, warehouse, localization, profile and field policy API.</summary>
    private sealed class FakePurchaseRequestApi : HttpMessageHandler
    {
        private static readonly ItemDto[] Items =
        [
            Item(11, "BOLT", "Hex Bolt", "INVENTORY", "EA"),
            Item(12, "FREIGHT", "Freight", "SERVICE", "LOT"),
            Item(13, "TOOLKIT", "Tool Kit", "KIT", "EA"),
            Item(14, "PAPER", "Copy Paper", "INVENTORY", "BOX"),
        ];

        private static readonly VendorDto Acme = new(701, "ACME", "Kim", null, "555-0100", null, null, null, null, "NET_30", "Y", 0m,
            null, null, null, null, null, "USA", "90001", null, null, null, null, null, null, null, "USD", 7, "NONE", null, null, null,
            null, null, AuditTimes.Created, "setup", AuditTimes.Updated, "kim");

        public List<SavePurchaseRequestRequest> Created { get; } = [];

        public List<SavePurchaseRequestRequest> Updated { get; } = [];

        public List<string> Deleted { get; } = [];

        public List<(string Action, DateTimeOffset UpdatedAt)> Actions { get; } = [];

        public List<string> PolicyScreens { get; } = [];

        public IReadOnlyList<FieldPolicyDto> Policies { get; set; } = [];

        /// <summary>The stored request's status.</summary>
        public string Status { get; set; } = PurchaseRequestStatus.Ordered;

        /// <summary>The ordered qty of the stored request's first line.</summary>
        public decimal Ordered { get; set; } = 5m;

        /// <summary>The body of the next save's error; the save after it passes.</summary>
        public string? SaveProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            switch (path)
            {
                case "/" + FieldPolicyRoutes.Base:
                    PolicyScreens.Add(query["screen"] ?? "");
                    return Json(Policies);
                case "/" + LocalizationRoutes.Base:
                    return Json(new LocalizationDto("KR", "KRW", "ko", "Asia/Seoul", "VAT", "yyyy-MM-dd", "LINE", [],
                        [new CurrencyDto("KRW", "Won", 0, "KR")], [], [new DecimalSettingDto("MM", 2, "HALF_UP")]));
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
                case "/" + VendorRoutes.Base:
                    var vName = query["vName"];
                    return Json(new VendorListDto(
                        string.IsNullOrEmpty(vName) || Acme.VName.Contains(vName, StringComparison.OrdinalIgnoreCase) ? [Acme] : [], 1));
                case "/" + PurchaseRequestRoutes.Base when request.Method == HttpMethod.Get:
                    var stored = Request();
                    return Json(new List<PurchaseRequestSummaryDto>
                    {
                        new(stored.Id, stored.RequestNo, stored.Status, stored.RequesterId, stored.RequesterName, stored.RequestDt, stored.NeedDt,
                            stored.Lines.Count),
                    });
                case "/" + PurchaseRequestRoutes.Base when request.Method == HttpMethod.Post:
                    Created.Add((await request.Content!.ReadFromJsonAsync<SavePurchaseRequestRequest>(cancellationToken))!);
                    return Json(Request(Created[^1], PurchaseRequestStatus.Open));
                case "/api/mm/purchase-requests/801" when request.Method == HttpMethod.Put:
                    Updated.Add((await request.Content!.ReadFromJsonAsync<SavePurchaseRequestRequest>(cancellationToken))!);
                    if (SaveProblem is { } problem)
                    {
                        SaveProblem = null;
                        return new HttpResponseMessage(HttpStatusCode.Conflict) { Content = new StringContent(problem, null, "application/problem+json") };
                    }
                    return Json(Request(Updated[^1]));
                case "/api/mm/purchase-requests/801" when request.Method == HttpMethod.Delete:
                    Deleted.Add(request.RequestUri.PathAndQuery);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                case "/api/mm/purchase-requests/801":
                    return Json(Request());
                case "/api/mm/purchase-requests/801/close":
                case "/api/mm/purchase-requests/801/reopen":
                    var action = path[(path.LastIndexOf('/') + 1)..];
                    var body = (await request.Content!.ReadFromJsonAsync<PurchaseRequestActionRequest>(cancellationToken))!;
                    Actions.Add((action, body.UpdatedAt));
                    Status = action == "close" ? PurchaseRequestStatus.Closed : PurchaseRequestStatus.Ordered;
                    return Json(Request());
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        // The stored request: BOLT 5 for ACME in MAIN (ordered as set) and PAPER 3 for any vendor in WEST
        private PurchaseRequestDto Request(SavePurchaseRequestRequest? saved = null, string? status = null)
        {
            IReadOnlyList<PurchaseRequestLineDto> lines =
            [
                new(9801, 1, 11, "BOLT", "Hex Bolt", "EA", 5m, 1, "Main Store", 701, "ACME", Ordered, 5m - Ordered),
                new(9802, 2, 14, "PAPER", "Copy Paper", "BOX", 3m, 3, "West Store", null, null, 0m, 3m),
            ];
            if (saved is not null)
            {
                lines = [.. saved.Lines.Select((l, i) => l.Id is { } id
                    ? lines.First(s => s.Id == id)
                    : new PurchaseRequestLineDto(9900 + i, i + 1, l.ItemId, "BOLT", "Hex Bolt", "EA", l.Qty, l.WarehouseId, "Main Store",
                        l.VendorId, l.VendorId is null ? null : "ACME", 0m, l.Qty))];
            }
            return new PurchaseRequestDto(801, Number, status ?? Status, 7, "Kim", saved?.RequestDt ?? new DateOnly(2026, 12, 5),
                saved?.NeedDt ?? new DateOnly(2026, 12, 12), saved?.Remarks ?? "Restock", lines, AuditTimes.Updated, AuditTimes.Created,
                "setup", "kim");
        }

        private static ItemDto Item(long id, string code, string name, string type, string unit) => new(
            id, code, name, null, null, type, unit, null, "Y", 0m, 0m, null, null, 0m, null, null, null, null, null, null, true, "TAXABLE",
            "", 0m, 0m, 0m, AuditTimes.Created, "setup", AuditTimes.Updated, "kim", false, null, false);

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
