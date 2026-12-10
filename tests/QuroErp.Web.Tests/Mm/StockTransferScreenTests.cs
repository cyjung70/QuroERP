using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Quro.Grid.Data;
using QuroErp.Contracts.Bc.FieldPolicies;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Bc.UserProfiles;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Contracts.Mm.Locations;
using QuroErp.Contracts.Mm.Lots;
using QuroErp.Contracts.Mm.StockTransfers;
using QuroErp.Contracts.Mm.Warehouses;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Codes;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Bc.UserProfiles;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Locations;
using QuroErp.Web.Mm.Lots;
using QuroErp.Web.Mm.StockTransfers;
using QuroErp.Web.Mm.Warehouses;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>
/// Stock transfer screen /mm/stock-transfer (MM-UC-018, TASK-MM-028) against a fake API. The company is US (base USD). Warehouses:
/// MAIN (1, the user's default) and EAST (2) are general, CONS (9) is the consignment warehouse. Items: BOLT holds stock on
/// ('*', '*'); RESIN is Lot- and Location-managed with 3 in (A1, L1) and 1 in ('*', L2); SVC is a service.
/// </summary>
public class StockTransferScreenTests : BunitContext
{
    private const string Screen = "stock-transfer";
    private readonly FakeStockTransferApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public StockTransferScreenTests()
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
        Services.AddHttpClient<StockTransferApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<ItemApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<WarehouseApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<UserProfileApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LotApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<FieldPolicyApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<FieldPolicyCache>();
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "MM-UC-018-T01"), Trait("Rule", "MM-BR-702")]
    public void New_StartsTodayFromTheUsersWarehouse_WithDeleteDisabledNotHidden()
    {
        var page = RenderAs("admin");

        page.Find($"[data-testid={Screen}-doc-no]").TextContent.Should().Be("새 문서");
        page.Field($"{Screen}-header-from-warehouse-code").Value.Should().Be("MAIN");
        Frame(page).Header.TransferDt.Should().Be(DateOnly.FromDateTime(DateTime.Today));
        page.FindAll($"[data-testid={Screen}-status-chip] .quro-chip").Should().BeEmpty("a new document has no chip");
        Button(page, "delete").HasAttribute("disabled").Should().BeTrue("a blocked command is disabled, not hidden");
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("받는 창고를 먼저 고르세요");
    }

    [Fact, Trait("Id", "MM-UC-018-T01")]
    public void HeaderFields_ColorRequiredInputAndReadOnlyFields()
    {
        var page = RenderAs("admin");

        FieldBox(page, "from-warehouse-code").ClassList.Should().Contain(["quro-field-input", "quro-field-required"]);
        FieldBox(page, "to-warehouse-code").ClassList.Should().Contain(["quro-field-input", "quro-field-required"]);
        FieldBox(page, "transfer-dt").ClassList.Should().Contain("quro-field-required");
        FieldBox(page, "transfer-no").ClassList.Should().Contain("quro-field-readonly").And.NotContain("quro-field-input");
        FieldBox(page, "remarks").ClassList.Should().Contain("quro-field-input").And.NotContain("quro-field-required");
    }

    [Theory, Trait("Rule", "MM-BR-703"), Trait("Rule", "MM-BR-710")]
    [InlineData("XX")]
    [InlineData("CONS")]
    public void ReceivingWarehouse_ThatIsNotAGeneralWarehouse_IsClearedWithAMessage(string code)
    {
        var page = RenderAs("admin");

        page.Field($"{Screen}-header-to-warehouse-code").Change(code);

        page.WaitForAssertion(() => Frame(page).Header.ToWarehouseCode.Should().BeNull());
        page.Find($"[data-testid={Screen}-message]").TextContent.Should().Contain(code);
    }

    [Fact, Trait("Id", "MM-UT-716"), Trait("Rule", "MM-BR-716"), Trait("Rule", "MM-BR-362")]
    public async Task LotManagedLine_TakesTheFifoParts_SplitsPerPart_AndShowsTheSendingStock()
    {
        var page = RenderWithWarehouses();
        var lines = Lines(page);
        Button(page, "add-row").Click();

        (await lines.EditAsync(0, "itemCd", "resin")).Should().BeTrue();

        var key = lines.KeyOf(0);
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(key).LotNo.Should().Be("L1"));
        var first = Frame(page).Lines.GetItem(key);
        (first.FromLocationCode, first.FromOnHandQty).Should().Be(("A1", (decimal?)4m));

        (await lines.EditAsync(0, "qty", "5")).Should().BeTrue();

        page.WaitForAssertion(() => lines.Rows.Should().HaveCount(3));
        var rows = Enumerable.Range(0, 3).Select(i => Frame(page).Lines.GetItem(lines.KeyOf(i))).ToList();
        rows.Select(l => (l.FromLocationCode, l.LotNo, l.Qty)).Should().Equal(("A1", "L1", 3m), ("*", "L2", 1m), (null, null, 1m));
        Frame(page).Lines.GetCellMark(lines.KeyOf(2), "fromLocationCode")!.Level.Should().Be(CellMarkLevel.Warning);
        page.Find($"[data-testid={Screen}-message]").TextContent.Should().Contain("RESIN").And.Contain("1.00");
    }

    [Fact, Trait("Rule", "MM-BR-363"), Trait("Rule", "MM-BR-713")]
    public async Task UnmanagedItem_KeepsLotAndLocationsStar_Locked_AndAsksNoSuggestion()
    {
        var page = RenderWithWarehouses();
        var lines = Lines(page);
        Button(page, "add-row").Click();

        (await lines.EditAsync(0, "itemCd", "bolt")).Should().BeTrue();

        var key = lines.KeyOf(0);
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(key).FromOnHandQty.Should().Be(10m));
        var line = Frame(page).Lines.GetItem(key);
        (line.LotNo, line.FromLocationCode, line.ToLocationCode).Should().Be(("*", "*", "*"));
        lines.IsReadOnly(0, "fromOnHandQty").Should().BeTrue("the sending stock is shown only");
        (await lines.EditAsync(0, "lotNo", "L9")).Should().BeFalse("only a lot-managed item picks a Lot (MM-BR-363)");
        (await lines.EditAsync(0, "fromLocationCode", "A1")).Should().BeFalse("only a Location-managed item leaves '*' (MM-BR-713)");
        (await lines.EditAsync(0, "toLocationCode", "B1")).Should().BeFalse();
        _api.Requests.Should().NotContain(r => r.RequestUri!.AbsolutePath == "/" + LotRoutes.Suggestions);
    }

    [Fact, Trait("Id", "MM-UT-355"), Trait("Rule", "MM-BR-355"), Trait("Rule", "MM-BR-362")]
    public async Task LotLookup_ReadsTheLotsOfTheSendingWarehouse_OnTheTransferDate_InTheLinesLocation()
    {
        var page = RenderWithWarehouses();
        var lines = Lines(page);
        Button(page, "add-row").Click();
        (await lines.EditAsync(0, "itemCd", "RESIN")).Should().BeTrue();
        var key = lines.KeyOf(0);
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(key).LotNo.Should().Be("L1"));
        var frame = Frame(page);
        frame.Lines.MoveTo(key);
        await page.InvokeAsync(() => frame.Lines.SetValue(key, nameof(StockTransferLine.FromLocationCode), "*"));

        var rows = await page.InvokeAsync(() => frame.Lookup!(new LookupQuery("mmTrLot", null)));

        rows.Select(r => r["lotNo"]).Should().Equal("L2");
        var today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _api.Requests.Should().Contain(r => r.RequestUri!.PathAndQuery == $"/api/mm/lots?itemId=12&warehouseId=1&date={today}");
    }

    [Fact, Trait("Id", "MM-UC-018-T01"), Trait("Id", "MM-UT-705"), Trait("Rule", "MM-BR-705"), Trait("Rule", "MM-BR-357")]
    public async Task Save_PostsATrTransfer_WithTheLotAndLocationIds_AndOpensTheSavedTransfer()
    {
        var page = RenderWithWarehouses();
        var lines = Lines(page);
        Button(page, "add-row").Click();
        (await lines.EditAsync(0, "itemCd", "RESIN")).Should().BeTrue();
        var key = lines.KeyOf(0);
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(key).LotNo.Should().Be("L1"));
        (await lines.EditAsync(0, "toLocationCode", "b1")).Should().BeTrue();

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find($"[data-testid={Screen}-doc-no]").TextContent.Should().Be(TransferNo));
        var saved = _api.Saved.Should().ContainSingle().Subject;
        (saved.MovType, saved.FromWarehouseId, saved.ToWarehouseId, saved.UpdatedAt).Should().Be(("TR", (long?)1, (long?)2, (DateTimeOffset?)null));
        saved.Lines.Should().ContainSingle().Which.Should().Be(new SaveStockTransferLineRequest(12, 1m, 1, "L1", 21, 32, null));
        page.Find($"[data-testid={Screen}-status-chip] .quro-chip").ClassList.Should().Contain("quro-chip-ok");
        page.Find($"[data-testid={Screen}-status-chip]").TextContent.Should().Contain("창고 이동");
    }

    [Fact, Trait("Id", "MM-UC-018-T05"), Trait("Rule", "MM-BR-707")]
    public void SavedTransfer_ChangesWithItsUpdatedAt_AndIsDeletedAfterAQuestion()
    {
        var page = Open();
        _api.Requests.Should().Contain(r => r.RequestUri!.PathAndQuery.Contains("movType=TR", StringComparison.Ordinal));
        page.Find($"[data-testid={Screen}-totals-amt]").TextContent.Should().Contain("36.00").And.Contain("USD");

        page.Field($"{Screen}-header-remarks").Change("moved");
        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Changed.Should().ContainSingle());
        _api.Changed[0].UpdatedAt.Should().Be(FakeStockTransferApi.Updated);
        _api.Changed[0].Lines.Should().ContainSingle().Which.Should().Be(new SaveStockTransferLineRequest(12, 3m, 1, "L1", 21, null, null));

        _confirm.Answer = true;
        Button(page, "delete").Click();

        page.WaitForAssertion(() => _api.Deleted.Should().ContainSingle());
        _confirm.Questions.Should().NotBeEmpty();
    }

    [Fact, Trait("Rule", "BC-BR-214")]
    public void WithoutWriteAccess_SaveAndLookupsAreDisabled()
    {
        var page = RenderAs("user");

        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
        page.Find($"[data-testid={Screen}-header-to-warehouse-lookup]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void Labels_FollowTheLanguage()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = RenderAs("admin");

        page.Find($"[data-testid={Screen}-title] h1").TextContent.Should().Be("Stock Transfer");
        Lines(page).Headers.Select(h => h.Title).Should().Contain(["Item Code", "From Warehouse On Hand", "From Location", "Lot", "To Location"]);
        page.Find($"[data-testid={Screen}-header]").TextContent.Should().Contain("From Warehouse").And.Contain("To Warehouse");
    }

    private const string TransferNo = "TR26120000000001";

    private IRenderedComponent<StockTransfer> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<StockTransfer>();
        page.WaitForElement($"[data-testid={Screen}-header-from-warehouse-code]");
        return page;
    }

    // A new transfer from MAIN to EAST
    private IRenderedComponent<StockTransfer> RenderWithWarehouses()
    {
        var page = RenderAs("admin");
        page.Field($"{Screen}-header-to-warehouse-code").Change("EAST");
        page.WaitForAssertion(() => Frame(page).Header.ToWarehouseCode.Should().Be("EAST"));
        return page;
    }

    // The saved transfer, opened from the find dialog
    private IRenderedComponent<StockTransfer> Open()
    {
        var page = RenderAs("admin");
        Button(page, "search").Click();
        page.WaitForAssertion(() => page.LookupRows($"{Screen}-find").Should().NotBeEmpty());
        page.PickLookupRow<StockTransferHeader, StockTransfer>($"{Screen}-find", 0);
        page.WaitForAssertion(() => page.Find($"[data-testid={Screen}-doc-no]").TextContent.Should().Be(TransferNo));
        return page;
    }

    private static AngleSharp.Dom.IElement FieldBox(IRenderedComponent<StockTransfer> page, string prop) =>
        page.Find($"[data-testid={Screen}-header-{prop}]").Closest(".quro-field")!;

    private static DataGridPage<StockTransferLine> Lines(IRenderedComponent<StockTransfer> page) =>
        page.DataGrid<StockTransferLine, StockTransfer>($"{Screen}-line");

    private static QuroHeaderDetail<StockTransferHeader, StockTransferLine> Frame(IRenderedComponent<StockTransfer> page) =>
        page.FindComponent<QuroHeaderDetail<StockTransferHeader, StockTransferLine>>().Instance;

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<StockTransfer> page, string action) =>
        page.Find($"[data-testid={Screen}-toolbar-{action}], [data-testid={Screen}-line-{action}]");

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>Stock transfer, item, localization, warehouse, profile, lot, Location, code and field policy API.</summary>
    private sealed class FakeStockTransferApi : HttpMessageHandler
    {
        public static readonly DateTimeOffset Updated = new(2026, 12, 8, 1, 0, 0, TimeSpan.Zero);

        private static readonly ItemDto[] Items =
        [
            Item(11, "BOLT", "Hex Bolt", "INVENTORY"),
            Item(12, "RESIN", "Resin", "INVENTORY") with { LotManaged = true, LocationManaged = true },
            Item(13, "SVC", "Service", "SERVICE"),
        ];

        public List<HttpRequestMessage> Requests { get; } = [];

        public List<SaveStockTransferRequest> Saved { get; } = [];

        public List<SaveStockTransferRequest> Changed { get; } = [];

        public List<string> Deleted { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var path = request.RequestUri!.AbsolutePath;
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            if (path.StartsWith("/api/codes/", StringComparison.Ordinal))
            {
                return Json(new List<CodeItemDto>());
            }
            if (path.StartsWith("/" + FieldPolicyRoutes.Base, StringComparison.Ordinal))
            {
                return Json(new List<FieldPolicyDto>());
            }
            switch (path)
            {
                case "/" + LocalizationRoutes.Base:
                    return Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                        [new CurrencyDto("USD", "US Dollar", 2, "US")], [new CountryDecimalDto("US", "MM", 2)], [new DecimalSettingDto("MM", 2, "HALF_UP")]));
                case "/" + WarehouseRoutes.Options:
                    return Json(new List<WarehouseOptionDto>
                    {
                        new(1, "MAIN", "Main Store", "NORMAL", true), new(2, "EAST", "East Store", "NORMAL", true),
                        new(9, "CONS", "Consignment", "CONSIGNMENT", true),
                    });
                case "/" + WarehouseRoutes.Base:
                    return Json(new List<WarehouseDto> { new(1, "MAIN", "Main Store", true, true, "NORMAL", null, Updated) });
                case "/" + UserProfileRoutes.Base:
                    return Json(new UserProfileDto("kim", "Kim", null, null, "ko", 1, "MAIN", "Main Store", Updated));
                case "/" + LocationRoutes.Options:
                    return Json(query["warehouseId"] == "2"
                        ? new List<LocationOptionDto> { new(30, "*", null), new(32, "B1", "Bay 1") }
                        : new List<LocationOptionDto> { new(20, "*", null), new(21, "A1", "Aisle 1") });
                case "/" + ItemRoutes.Base:
                    var code = query["itemCd"];
                    var name = query["itemName"];
                    return Json(new ItemListDto([.. Items.Where(i =>
                        (string.IsNullOrEmpty(code) || i.ItemCd.StartsWith(code, StringComparison.OrdinalIgnoreCase))
                        && (string.IsNullOrEmpty(name) || (i.ItemName ?? "").Contains(name, StringComparison.OrdinalIgnoreCase)))], Items.Length));
                case "/" + LotRoutes.Base:
                    return Json(Balances(query["itemId"]));
                case "/" + LotRoutes.Suggestions:
                    return Json(Suggest(decimal.Parse(query["qty"]!, CultureInfo.InvariantCulture)));
                case "/" + StockTransferRoutes.Base when request.Method == HttpMethod.Get:
                    return Json(new List<StockTransferSummaryDto> { Summary() });
                case "/" + StockTransferRoutes.Base when request.Method == HttpMethod.Post:
                    Saved.Add((await request.Content!.ReadFromJsonAsync<SaveStockTransferRequest>(cancellationToken))!);
                    return Json(Transfer(), HttpStatusCode.Created);
                case "/api/mm/stock-transfers/5001" when request.Method == HttpMethod.Put:
                    Changed.Add((await request.Content!.ReadFromJsonAsync<SaveStockTransferRequest>(cancellationToken))!);
                    return Json(Transfer());
                case "/api/mm/stock-transfers/5001" when request.Method == HttpMethod.Delete:
                    Deleted.Add(query["updatedAt"]!);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                case "/api/mm/stock-transfers/5001":
                    return Json(Transfer());
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static StockTransferSummaryDto Summary() =>
            new(5001, TransferNo, "TR", new DateOnly(2026, 12, 8), 1, "MAIN", 2, "EAST", 1, 36m, null, Updated);

        private static StockTransferDto Transfer() =>
            new(Summary(), [new(7001, 1, 12, "RESIN", "Resin", "KG", 3m, 1, "L1", 21, "A1", 30, "*", null, null, 12m, 36m, 4m)]);

        // RESIN: 3 in (A1, L1) and 1 in ('*', L2); BOLT: 10 on ('*', '*')
        private static List<LotBalanceDto> Balances(string? itemId) => itemId == "12"
            ? [new(1, "L1", 3m, 21, "A1"), new(2, "L2", 1m, 20, "*")]
            : [new(3, "*", 10m, 20, "*")];

        private static StockSuggestionResultDto Suggest(decimal qty)
        {
            var first = Math.Min(qty, 3m);
            var second = Math.Min(qty - first, 1m);
            var lines = new List<StockSuggestionDto> { new(21, "A1", 1, "L1", first) };
            if (second > 0)
            {
                lines.Add(new StockSuggestionDto(20, "*", 2, "L2", second));
            }
            return new StockSuggestionResultDto(lines, qty - first - second);
        }

        private static ItemDto Item(long id, string code, string name, string type) => new(
            id, code, name, null, null, type, "EA", null, "Y", 0m, 10m, null, null, 0m, null, null, null, null, null, null, true,
            "TAXABLE", "", 0m, 0m, 0m, Updated, "setup", Updated, "kim");

        private static HttpResponseMessage Json<T>(T value, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = JsonContent.Create(value) };
    }
}

/// <summary>The stock transfer line model (TASK-MM-028): cell locks and the save line.</summary>
public class StockTransferLineTests
{
    private static readonly string[] PalletFields = ["itemCd", "qty", "lotNo", "fromLocationCode"];

    [Fact, Trait("Rule", "MM-BR-912")]
    public void PalletLine_LocksItsItemQtyLotAndSendingLocation_ButNotTheReceivingLocation()
    {
        var line = new StockTransferLine { PalletId = 3001, LotManaged = true, LocationManaged = true };

        PalletFields.Should().OnlyContain(f => line.IsCellLocked(f));
        line.IsCellLocked("toLocationCode").Should().BeFalse();
    }

    [Fact, Trait("Rule", "MM-BR-363"), Trait("Rule", "MM-BR-713")]
    public void StarLotAndLocations_AreSentAsNone()
    {
        var line = new StockTransferLine { ItemId = 11, Qty = 2m, LotNo = "*", LotId = 3, FromLocationId = 20, ToLocationId = 30 };

        line.ToRequest().Should().Be(new SaveStockTransferLineRequest(11, 2m, null, null, null, null, null));
    }
}
