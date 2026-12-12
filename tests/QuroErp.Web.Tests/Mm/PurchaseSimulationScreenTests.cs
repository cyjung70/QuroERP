using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Contracts.Mm.PurchaseSimulations;
using QuroErp.Contracts.Mm.Vendors;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.PurchaseSimulations;
using QuroErp.Web.Mm.Vendors;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>Purchase simulation screen /mm/purchase-simulation (MM-UC-002, TASK-MM-004) against a fake API.</summary>
public class PurchaseSimulationScreenTests : BunitContext
{
    private const string Pick = QuroMasterMultiDetail<PurchaseSimulationSourceRow, PurchaseSimulationTargetRow>.PickField;

    private readonly FakeApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public PurchaseSimulationScreenTests()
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
        Services.AddHttpClient<PurchaseSimulationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<ItemApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<VendorApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "MM-UT-501"), Trait("Id", "MM-UT-505"), Trait("Id", "MM-UT-506"), Trait("Rule", "MM-BR-501"), Trait("Rule", "MM-BR-506")]
    public void Search_SendsTheConditions_AndShowsTheCalculatedRows_ReadOnly()
    {
        var page = RenderAs("admin");

        page.Find("input[data-testid=purchase-simulation-search-item-cd]").Change("bo");
        Search(page);

        page.WaitForAssertion(() => Sources(page).Rows.Should().HaveCount(3));
        _api.Calls.Should().Contain("GET /api/mm/purchase-simulations/sources?itemCd=BO&validFlag=Y");
        Sources(page).Column("itemCd").Should().Equal("BOLT", "NUT", "WASHER");
        Sources(page).Column("offsetRopQty").Should().Equal("110.000", "20.000", "30.000");
        Sources(page).Column("diffQty").Should().Equal("4.500", "-3.000", "12.000");
        Sources(page).Column("estimatedPoQty").Should().Equal("5.000", "0.000", "12.000");
        Sources(page).IsReadOnly(0, "estimatedPoQty").Should().BeTrue("the source list is for picking only");
        Sources(page).Edit(0, "estimatedPoQty", "9").Should().BeFalse();
        Sources(page).Column("estimatedPoQty")[0].Should().Be("5.000");
    }

    [Fact, Trait("Id", "MM-UC-002-T01"), Trait("Id", "MM-UT-507"), Trait("Rule", "MM-BR-507")]
    public void OnlyTheCheckedSourceRows_AreSentToTheTarget_Once()
    {
        var page = Searched();
        page.Find("[data-testid=purchase-simulation-toolbar-send]").HasAttribute("disabled").Should().BeTrue("no row is checked");

        Sources(page).Toggle(0, Pick).Should().BeTrue();
        Sources(page).Toggle(2, Pick).Should().BeTrue();
        page.Find("[data-testid=purchase-simulation-toolbar-send]").Click();

        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        Lines(page).Column("lineItemCd").Should().Equal("BOLT", "WASHER");
        // The order quantity starts as the recommended one
        Lines(page).Column("orderQty").Should().Equal("5.000", "12.000");
        Sources(page).IsChecked(0, Pick).Should().BeFalse("the checks are cleared after sending");

        // A row already on the target is not added again
        Sources(page).Toggle(0, Pick).Should().BeTrue();
        Sources(page).Toggle(1, Pick).Should().BeTrue();
        page.Find("[data-testid=purchase-simulation-toolbar-send]").Click();

        page.WaitForAssertion(() => Lines(page).Column("lineItemCd").Should().Equal("BOLT", "WASHER", "NUT"));
        Lines(page).IsReadOnly(0, "orderQty").Should().BeFalse();
        Lines(page).IsReadOnly(0, "recommendedQty").Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UC-002-T02"), Trait("Id", "MM-UT-510"), Trait("Rule", "MM-BR-510")]
    public void Save_PostsTheTargetRowsWithTheOffsetAndRemarks_AndShowsTheSavedSimulation()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=purchase-simulation-search-offset]").Change("10");
        Search(page);
        page.WaitForAssertion(() => Sources(page).Rows.Should().HaveCount(3));
        SendRows(page, 0, 2);
        Lines(page).Edit(1, "orderQty", "20").Should().BeTrue();
        page.Find("input[data-testid=purchase-simulation-target-remarks]").Change("Weekly");

        page.Find("[data-testid=purchase-simulation-toolbar-save]").Click();

        page.WaitForAssertion(() => _api.Bodies.Should().ContainKey("POST /api/mm/purchase-simulations"));
        var body = _api.Bodies["POST /api/mm/purchase-simulations"];
        body.GetProperty("offset").GetDecimal().Should().Be(10m);
        body.GetProperty("remarks").GetString().Should().Be("Weekly");
        body.GetProperty("lines").EnumerateArray().Select(l => (l.GetProperty("itemId").GetInt64(), l.GetProperty("orderQty").GetDecimal()))
            .Should().Equal((1L, 5m), (3L, 20m));
        page.WaitForAssertion(() => page.Find("input[data-testid=purchase-simulation-target-ps-no]").GetAttribute("value").Should().Be("PS2612000001"));
        page.Find("[data-testid=purchase-simulation-message]").TextContent.Should().Contain("저장");
        Lines(page).Column("rowState").Should().OnlyContain(s => s.Length == 0, "the saved rows are unchanged");
        page.Find("[data-testid=purchase-simulation-toolbar-send]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UC-002-T03"), Trait("Id", "MM-UT-507"), Trait("Rule", "MM-BR-507")]
    public void SaveError_ShowsTheMessage_AndKeepsTheRowsUnsaved()
    {
        _api.SaveProblem = "MM-E-507";
        var page = Searched();
        SendRows(page, 0);

        page.Find("[data-testid=purchase-simulation-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=purchase-simulation-message]").TextContent
            .Should().Be(Services.GetRequiredService<ProblemMessages>().Get("MM-E-507", "1")));
        Lines(page).Column("rowState").Should().Equal("신규");
        page.Find("input[data-testid=purchase-simulation-target-ps-no]").GetAttribute("value").Should().BeNullOrEmpty();
    }

    [Fact, Trait("Id", "MM-UT-508"), Trait("Rule", "MM-BR-508")]
    public void CreatePurchaseOrder_NeedsAVendorAndRows_AndShowsThePoNumber()
    {
        var page = Searched();
        CreatePo(page).HasAttribute("disabled").Should().BeTrue("there are no rows and no vendor");
        SendRows(page, 0, 2);
        CreatePo(page).HasAttribute("disabled").Should().BeTrue("there is no vendor");

        page.Find("[data-testid=purchase-simulation-target-vendor-lookup]").Click();
        page.WaitForAssertion(() => page.LookupRows("purchase-simulation-vendor-dialog").Should().NotBeEmpty());
        page.PickLookupRow<VendorDto, PurchaseSimulation>("purchase-simulation-vendor-dialog", 0);
        page.WaitForAssertion(() => CreatePo(page).HasAttribute("disabled").Should().BeFalse());
        CreatePo(page).Click();

        page.WaitForAssertion(() => _api.Bodies.Should().ContainKey("POST /api/mm/purchase-simulations/purchase-orders"));
        var body = _api.Bodies["POST /api/mm/purchase-simulations/purchase-orders"];
        body.GetProperty("vendorId").GetInt64().Should().Be(701);
        body.GetProperty("lines").EnumerateArray().Select(l => (l.GetProperty("itemId").GetInt64(), l.GetProperty("orderQty").GetDecimal()))
            .Should().Equal((1L, 5m), (3L, 12m));
        page.WaitForAssertion(() => page.Find("[data-testid=purchase-simulation-message]").TextContent.Should().Contain("PO2612000009"));
    }

    [Fact, Trait("Id", "MM-UT-511"), Trait("Id", "MM-UT-512"), Trait("Id", "MM-UT-513"), Trait("Rule", "MM-BR-511"), Trait("Rule", "MM-BR-512")]
    public void Find_OpensTheStoredValues_AndSaveSendsTheKeptLinesWithUpdatedAt()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=purchase-simulation-toolbar-find]").Click();
        page.WaitForAssertion(() => page.LookupRows("purchase-simulation-find").Should().NotBeEmpty());
        page.PickLookupRow<PurchaseSimulationSummaryDto, PurchaseSimulation>("purchase-simulation-find", 0);

        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        _api.Calls.Should().Contain("GET /api/mm/purchase-simulations/51");
        Lines(page).Column("lineItemCd").Should().Equal("BOLT", "NUT");
        // The stored values are shown
        Lines(page).Column("orderQty").Should().Equal("7.000", "2.000");
        page.Find("input[data-testid=purchase-simulation-target-ps-no]").GetAttribute("value").Should().Be("PS2612000001");

        Lines(page).Edit(0, "orderQty", "8").Should().BeTrue();
        Lines(page).Select(1);
        page.Find("[data-testid=purchase-simulation-toolbar-mark-delete]").Click();
        page.Find("[data-testid=purchase-simulation-toolbar-save]").Click();

        page.WaitForAssertion(() => _api.Bodies.Should().ContainKey("PUT /api/mm/purchase-simulations/51"));
        var body = _api.Bodies["PUT /api/mm/purchase-simulations/51"];
        body.GetProperty("lines").EnumerateArray().Select(l => (l.GetProperty("id").GetInt64(), l.GetProperty("orderQty").GetDecimal()))
            .Should().Equal((501L, 8m));
        body.GetProperty("updatedAt").GetDateTimeOffset().Should().Be(FakeApi.UpdatedAt);
    }

    [Fact, Trait("Id", "MM-UT-512"), Trait("Rule", "MM-BR-512")]
    public void ChangedRemarks_OfAnOpenedSimulation_CanBeSavedAlone()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=purchase-simulation-toolbar-find]").Click();
        page.WaitForAssertion(() => page.LookupRows("purchase-simulation-find").Should().NotBeEmpty());
        page.PickLookupRow<PurchaseSimulationSummaryDto, PurchaseSimulation>("purchase-simulation-find", 0);
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));

        page.Find("input[data-testid=purchase-simulation-target-remarks]").Change("Changed");
        page.Find("[data-testid=purchase-simulation-toolbar-save]").Click();

        page.WaitForAssertion(() => _api.Bodies.Should().ContainKey("PUT /api/mm/purchase-simulations/51"));
        _api.Bodies["PUT /api/mm/purchase-simulations/51"].GetProperty("remarks").GetString().Should().Be("Changed");
        _api.Bodies["PUT /api/mm/purchase-simulations/51"].GetProperty("lines").GetArrayLength().Should().Be(2);
    }

    [Fact, Trait("Id", "MM-UT-509"), Trait("Rule", "MM-BR-509")]
    public void Excel_DownloadsTheServersFileOfTheSearchedConditions()
    {
        var page = Searched();

        page.Find("[data-testid=purchase-simulation-toolbar-export]").Click();

        page.WaitForAssertion(() => _api.Calls.Should().Contain("GET /api/mm/purchase-simulations/sources.xlsx?validFlag=Y"));
    }

    [Fact]
    public void New_ClearsTheConditionsTheGridsAndTheOpenedSimulation()
    {
        var page = Searched();
        SendRows(page, 0);
        _confirm.Answer = true;

        page.Find("[data-testid=purchase-simulation-toolbar-new]").Click();

        page.WaitForAssertion(() => Lines(page).Rows.Should().BeEmpty());
        _confirm.Questions.Should().ContainSingle("the sent row was not saved");
        Sources(page).Rows.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void WithoutFullAccess_RowsAreShownButNothingCanChange()
    {
        var page = RenderAs("clerk");
        Search(page);
        page.WaitForAssertion(() => Sources(page).Rows.Should().HaveCount(3));

        Sources(page).Toggle(0, Pick);
        foreach (var command in new[] { "new", "save", "send", "create-po", "add-row" })
        {
            page.Find($"[data-testid=purchase-simulation-toolbar-{command}]").HasAttribute("disabled").Should().BeTrue(command);
        }
        page.Find("[data-testid=purchase-simulation-toolbar-find]").HasAttribute("disabled").Should().BeFalse();
        page.Find("[data-testid=purchase-simulation-target-vendor-lookup]").HasAttribute("disabled").Should().BeTrue();
    }

    [Theory]
    [InlineData("ko", "구매 시뮬레이션", new[] { "품목 코드", "품목명", "M-2", "M-1", "M-0", "판매 합계", "미결 수주", "미입고 발주", "재주문점", "기준량", "현재고", "차이", "추천 발주 수량", "선택" })]
    [InlineData("en", "Purchase Simulation", new[] { "Item Code", "Item Name", "M-2", "M-1", "M-0", "Sales Total", "Open SO", "Open PO", "ROP", "Offset ROP", "Onhand", "Diff", "Estimated PO", "Select" })]
    public void Labels_AreInTheUsersLanguage(string lang, string title, string[] headers)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(lang);

        var page = RenderAs("admin");

        page.WaitForAssertion(() => Sources(page).Headers.Select(h => h.Title).Should().ContainInOrder(headers));
        page.Markup.Should().Contain(title);
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = Searched();
        SendRows(page, 0);

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^purchase-simulation(-(search|grid|line|toolbar|message|target)(-[a-z0-9]+)*)?$"));
    }

    private static AngleSharp.Dom.IElement CreatePo(IRenderedComponent<PurchaseSimulation> page) =>
        page.Find("[data-testid=purchase-simulation-toolbar-create-po]");

    private static void Search(IRenderedComponent<PurchaseSimulation> page) =>
        page.Find("[data-testid=purchase-simulation-toolbar-search]").Click();

    private IRenderedComponent<PurchaseSimulation> Searched()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Sources(page).Rows.Should().HaveCount(3));
        return page;
    }

    private static void SendRows(IRenderedComponent<PurchaseSimulation> page, params int[] rows)
    {
        foreach (var row in rows)
        {
            Sources(page).Toggle(row, Pick).Should().BeTrue();
        }
        page.Find("[data-testid=purchase-simulation-toolbar-send]").Click();
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(rows.Length));
    }

    private static DataGridPage<PurchaseSimulationSourceRow> Sources(IRenderedComponent<PurchaseSimulation> page) =>
        page.DataGrid<PurchaseSimulationSourceRow, PurchaseSimulation>("purchase-simulation-grid");

    private static DataGridPage<PurchaseSimulationTargetRow> Lines(IRenderedComponent<PurchaseSimulation> page) =>
        page.DataGrid<PurchaseSimulationTargetRow, PurchaseSimulation>("purchase-simulation-line");

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<PurchaseSimulation> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse("token-kim", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<PurchaseSimulation>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=purchase-simulation-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    /// <summary>
    /// Three source rows (BOLT, NUT, WASHER) and saved simulation 51 (PS2612000001: BOLT 7, NUT 2). MM quantities have 3 decimals.
    /// </summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public static readonly DateTimeOffset UpdatedAt = new(2026, 12, 10, 9, 30, 0, TimeSpan.Zero);

        private static readonly PurchaseSimulationSourceDto[] Rows =
        [
            new(1, "BOLT", "Hex Bolt", "HW", 10m, 20m, 5m, 35m, 4m, 2m, 100m, 110m, 107.5m, 105.5m, 4.5m, 5m),
            new(2, "NUT", "Hex Nut", "HW", 0m, 1m, 0m, 1m, 0m, 0m, 20m, 20m, 23m, 23m, -3m, 0m),
            new(3, "WASHER", "Washer", "HW", 3m, 3m, 3m, 9m, 0m, 0m, 30m, 30m, 18m, 18m, 12m, 12m),
        ];

        private static readonly string[] LineOne = ["1"];

        private static readonly VendorDto Acme = new(701, "ACME", "Kim", null, "555-0100", null, null, null, null, "NET_30", "Y", 0m,
            null, null, null, null, null, "USA", null, null, null, null, null, null, null,
            "ACME", "USD", 1, "VAT10", null, null, null, null, null, AuditTimes.Created, "setup", AuditTimes.Updated, "kim");

        public List<string> Calls { get; } = [];

        public Dictionary<string, JsonElement> Bodies { get; } = [];

        public string? SaveProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            var call = $"{request.Method} {uri.PathAndQuery}";
            if (request.Content is not null)
            {
                Bodies[call] = JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken)).RootElement.Clone();
            }
            if (path.StartsWith("/api/codes/", StringComparison.Ordinal))
            {
                return Json(path["/api/codes/".Length..] switch
                {
                    "ITEM_CLASS" => new CodeItemDto[] { new("HW", "철물") },
                    "DISPLAY_OPTIONS" => [new("Y", "사용"), new("N", "미사용"), new("ALL", "전체")],
                    "OFFSET" => [new("10", "10%"), new("20", "20%")],
                    _ => [],
                });
            }
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US")], [], [new DecimalSettingDto("MM", 3, "HALF_UP")]));
            }
            if (path == "/" + VendorRoutes.Base)
            {
                return Json(new VendorListDto([Acme], 1));
            }
            if (path == "/" + ItemRoutes.Base)
            {
                return Json(new ItemListDto([], 0));
            }
            Calls.Add(call);
            const string Base = "/" + PurchaseSimulationRoutes.Base;
            return (request.Method.Method, path) switch
            {
                ("GET", Base + "/sources") => Json(Rows),
                ("GET", Base + "/sources.xlsx") => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) },
                ("POST", Base + "/purchase-orders") => Json(new SimulationPurchaseOrderDto(90, "PO2612000009"), HttpStatusCode.Created),
                ("GET", Base) => Json(new List<PurchaseSimulationSummaryDto> { new(51, "PS2612000001", new DateOnly(2026, 12, 10), "Weekly", 2, UpdatedAt) }),
                ("GET", Base + "/51") => Json(Saved("Weekly", (501, 1, "BOLT", 7m), (502, 2, "NUT", 2m))),
                ("POST", Base) when SaveProblem is { } code => Problem(code),
                ("POST", Base) => Json(Saved("Weekly", (501, 1, "BOLT", 5m), (503, 3, "WASHER", 20m)), HttpStatusCode.Created),
                ("PUT", Base + "/51") => Json(Saved("Weekly", (501, 1, "BOLT", 8m))),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }

        private static PurchaseSimulationDto Saved(string remarks, params (long Id, long ItemId, string ItemCd, decimal OrderQty)[] lines) => new(
            51, "PS2612000001", new DateOnly(2026, 12, 10), remarks,
            [.. lines.Select((l, i) => new PurchaseSimulationLineDto(l.Id, i + 1, l.ItemId, l.ItemCd, l.ItemCd, 0m, 0m, 0m, 0m, 0m, 0m, 10m, 0m, l.OrderQty, l.OrderQty))],
            UpdatedAt);

        private static HttpResponseMessage Problem(string code) => new(HttpStatusCode.UnprocessableEntity)
        {
            Content = JsonContent.Create(new { status = 422, code, args = LineOne }),
        };

        private static HttpResponseMessage Json<T>(T value, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = JsonContent.Create(value) };
    }
}
