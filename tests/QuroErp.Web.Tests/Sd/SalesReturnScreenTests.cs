using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.FieldPolicies;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Bc.UserProfiles;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Contracts.Mm.Warehouses;
using QuroErp.Contracts.Sd.SalesReturns;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Codes;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Bc.UserProfiles;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Pages.Sd.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Warehouses;
using QuroErp.Web.Sd.SalesReturns;
using QuroErp.Web.Sd.Shipments;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>
/// Sales return screen /sd/sales-return (SD-UC-052, TASK-SD-066) against a fake API. The company is US (base USD). Warehouses:
/// MAIN (1, the user's default) and EAST (2) are general, CONS (9) is the consignment warehouse. Shipment SH-100 (customer Beta)
/// has a bolt line from EAST with Lot '*' (returnable 10, unbilled 4), a lot-managed resin line from MAIN with Lot L1
/// (returnable 5) and a line returned in full.
/// </summary>
public class SalesReturnScreenTests : BunitContext
{
    private const string Screen = "sales-return";
    private const string ReturnNo = "SR2612000001";
    private readonly FakeSalesReturnApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public SalesReturnScreenTests()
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
        Services.AddHttpClient<SalesReturnApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<ShipmentApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<WarehouseApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<UserProfileApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<FieldPolicyApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<FieldPolicyCache>();
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "SD-UC-052-T04"), Trait("Rule", "MM-BR-703"), Trait("Rule", "SD-BR-554")]
    public void New_StartsTodayInTheUsersWarehouse_AsksForTheShipment_WithVoidDisabledNotHidden()
    {
        var page = RenderAs("admin");

        page.Find($"[data-testid={Screen}-doc-no]").TextContent.Should().Be("새 문서");
        page.Field($"{Screen}-header-warehouse-code").Value.Should().Be("MAIN");
        Frame(page).Header.ReturnDt.Should().Be(DateOnly.FromDateTime(DateTime.Today));
        page.FindAll($"[data-testid={Screen}-status-chip] .quro-chip").Should().BeEmpty("a new document has no chip");
        Button(page, "void").HasAttribute("disabled").Should().BeTrue("a blocked command is disabled, not hidden");
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("원 출하를 먼저 고르세요");
    }

    [Fact, Trait("Id", "SD-UC-052-T04")]
    public void HeaderFields_ColorRequiredInputAndReadOnlyFields()
    {
        var page = RenderAs("admin");

        FieldBox(page, "ship-no").ClassList.Should().Contain(["quro-field-input", "quro-field-required"]);
        FieldBox(page, "return-dt").ClassList.Should().Contain("quro-field-required");
        FieldBox(page, "warehouse-code").ClassList.Should().Contain("quro-field-input").And.NotContain("quro-field-required");
        FieldBox(page, "remarks").ClassList.Should().Contain("quro-field-input").And.NotContain("quro-field-required");
        foreach (var readOnly in new[] { "return-no", "customer-name", "credit-memo-no", "credit-memo-bal-amt", "void-dt" })
        {
            FieldBox(page, readOnly).ClassList.Should().Contain("quro-field-readonly").And.NotContain("quro-field-input");
        }
        page.FindAll($"[data-testid^={Screen}-header-reason-]").Should().HaveCount(8);
    }

    [Fact, Trait("Id", "SD-UT-551"), Trait("Rule", "SD-BR-551"), Trait("Rule", "SD-BR-553"), Trait("Rule", "SD-BR-555")]
    public void TypedShipment_SetsTheCustomer_AndTakesItsReturnableLines_InTheirWarehouseAndLot()
    {
        var page = RenderWithShipment();

        Frame(page).Header.CustomerName.Should().Be("Beta");
        Frame(page).Header.ShipmentId.Should().Be(100);
        var rows = Rows(page);
        rows.Select(l => (l.ShipSeq, l.ItemCd, l.WarehouseCode, l.LotNo, l.ReturnableQty, l.UnbilledQty, l.ReturnQty))
            .Should().Equal((1, "BOLT", "EAST", "*", (decimal?)10m, (decimal?)4m, (decimal?)0m), (2, "RESIN", "MAIN", "L1", 5m, 0m, 0m));
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("반품 수량을 넣으세요");
    }

    [Fact, Trait("Id", "SD-UT-553"), Trait("Rule", "MM-BR-359"), Trait("Rule", "MM-BR-353"), Trait("Rule", "MM-BR-363")]
    public async Task LotCell_TakesAValueOnlyOnALotManagedLine()
    {
        var page = RenderWithShipment();
        var lines = Lines(page);

        (await lines.EditAsync(0, "lotNo", "L9")).Should().BeFalse("an item without lot management stays '*' (MM-BR-363)");
        (await lines.EditAsync(1, "lotNo", "l2")).Should().BeTrue("a lot-managed line takes the Lot it comes back to (MM-BR-359)");
        lines.IsReadOnly(0, "returnableQty").Should().BeTrue();
        (await lines.EditAsync(1, "warehouseCode", "east")).Should().BeTrue();

        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(1)).WarehouseId.Should().Be(2));
    }

    [Fact, Trait("Id", "SD-UT-555"), Trait("Rule", "MM-BR-703")]
    public void HeaderWarehouse_SetsEveryLineWarehouse()
    {
        var page = RenderWithShipment();

        page.Field($"{Screen}-header-warehouse-code").Change("EAST");

        page.WaitForAssertion(() => Rows(page).Select(l => (l.WarehouseCode, l.WarehouseId)).Should().Equal(("EAST", (long?)2), ("EAST", 2)));
    }

    [Theory, Trait("Rule", "MM-BR-703"), Trait("Rule", "MM-BR-710")]
    [InlineData("XX")]
    [InlineData("CONS")]
    public void HeaderWarehouse_ThatIsNotAGeneralWarehouse_IsClearedWithAMessage(string code)
    {
        var page = RenderAs("admin");

        page.Field($"{Screen}-header-warehouse-code").Change(code);

        page.WaitForAssertion(() => Frame(page).Header.DefaultWarehouseCode.Should().BeNull());
        page.Find($"[data-testid={Screen}-message]").TextContent.Should().Contain(code);
    }

    [Fact, Trait("Rule", "SD-BR-551")]
    public void UnknownShipment_ClearsTheShipmentAndLines_WithAMessage()
    {
        var page = RenderWithShipment();

        page.Field($"{Screen}-header-ship-no").Change("SH-999");

        page.WaitForAssertion(() => Frame(page).Header.ShipmentId.Should().BeNull());
        Lines(page).Rows.Should().BeEmpty();
        page.Find($"[data-testid={Screen}-message]").TextContent.Should().Contain("SH-999");
    }

    [Fact, Trait("Id", "SD-UC-052-T02"), Trait("Rule", "SD-BR-556"), Trait("Rule", "SD-BR-557"), Trait("Rule", "SD-BR-560")]
    public async Task Save_PostsTheLinesWithAQtyAndTheReasons_AndOpensTheSavedReturnWithItsCreditMemo_ReadOnly()
    {
        var page = RenderWithShipment();
        var lines = Lines(page);
        (await lines.EditAsync(0, "returnQty", "6")).Should().BeTrue();
        (await lines.EditAsync(1, "returnQty", "1")).Should().BeTrue();
        (await lines.EditAsync(1, "lotNo", "")).Should().BeTrue();
        page.Find($"[data-testid={Screen}-header-reason-03]").Change(true);
        page.Field($"{Screen}-header-remarks").Change(" damaged ");

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find($"[data-testid={Screen}-doc-no]").TextContent.Should().Be(ReturnNo));
        var saved = _api.Saved.Should().ContainSingle().Subject;
        (saved.ShipmentId, saved.ReturnDt, saved.Remarks).Should().Be((100L, (DateOnly?)DateOnly.FromDateTime(DateTime.Today), "damaged"));
        saved.Reasons.Should().Equal(false, false, true, false, false, false, false, false);
        saved.Lines.Should().Equal(new SaveSalesReturnLineRequest(2001, 2, 6m), new SaveSalesReturnLineRequest(2002, 1, 1m, null));
        Frame(page).Header.CreditMemoNo.Should().Be("CM2612000009");
        Frame(page).Header.CreditMemoBalAmt.Should().Be(15m);
        page.Find($"[data-testid={Screen}-status-chip] .quro-chip").ClassList.Should().Contain("quro-chip-ok");
        Rows(page).Single().CreditQty.Should().Be(2m);
        page.Find($"[data-testid={Screen}-totals-amt]").TextContent.Should().Contain("27.00").And.Contain("USD");
        Button(page, "save").HasAttribute("disabled").Should().BeTrue("a saved return is never changed (SD-BR-559)");
        Lines(page).IsReadOnly(0, "returnQty").Should().BeTrue();
        page.Find($"[data-testid={Screen}-header-reason-03]").HasAttribute("disabled").Should().BeTrue();
        Button(page, "void").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Id", "SD-UT-559"), Trait("Rule", "SD-BR-559")]
    public void Void_AsksFirst_SendsTheUpdatedAt_AndShowsTheVoidReturn()
    {
        var page = Open();
        _confirm.Answer = true;

        Button(page, "void").Click();

        page.WaitForAssertion(() => _api.Voided.Should().ContainSingle());
        _confirm.Questions.Should().NotBeEmpty();
        _api.Voided[0].Should().Be(FakeSalesReturnApi.Updated);
        page.WaitForAssertion(() => page.Find($"[data-testid={Screen}-status-chip] .quro-chip").ClassList.Should().Contain("quro-chip-danger"));
        Button(page, "void").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "SD-UC-052-T03"), Trait("Rule", "SD-BR-559")]
    public void Void_OfAnAppliedCreditMemo_ShowsTheConflict()
    {
        var page = Open();
        _confirm.Answer = true;
        _api.RefuseVoid = true;

        Button(page, "void").Click();

        page.WaitForAssertion(() => page.Find($"[data-testid={Screen}-message]").TextContent.Should().Contain(ReturnNo));
        Frame(page).Header.Status.Should().Be(SalesReturnStatus.Open);
    }

    [Fact, Trait("Rule", "BC-BR-214")]
    public void WithoutWriteAccess_SaveAndLookupsAreDisabled()
    {
        var page = RenderAs("user");

        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
        page.Find($"[data-testid={Screen}-header-ship-lookup]").HasAttribute("disabled").Should().BeTrue();
        page.Find($"[data-testid={Screen}-header-warehouse-lookup]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void Labels_FollowTheLanguage()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = RenderAs("admin");

        page.Find($"[data-testid={Screen}-title] h1").TextContent.Should().Be("Sales Return");
        Lines(page).Headers.Select(h => h.Title).Should().Contain(["Return Warehouse", "Lot", "Returnable Qty", "Unbilled Qty", "Return Qty", "Credit Qty"]);
        page.Find($"[data-testid={Screen}-header]").TextContent.Should().Contain("Shipment").And.Contain("Credit Memo").And.Contain("Return Reasons");
    }

    private IRenderedComponent<SalesReturn> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<SalesReturn>();
        page.WaitForElement($"[data-testid={Screen}-header-ship-no]");
        return page;
    }

    // A new return from shipment SH-100
    private IRenderedComponent<SalesReturn> RenderWithShipment()
    {
        var page = RenderAs("admin");
        page.Field($"{Screen}-header-ship-no").Change("sh-100");
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        return page;
    }

    // The saved return, opened from the find dialog
    private IRenderedComponent<SalesReturn> Open()
    {
        var page = RenderAs("admin");
        Button(page, "search").Click();
        page.WaitForAssertion(() => page.LookupRows($"{Screen}-find").Should().NotBeEmpty());
        page.PickLookupRow<SalesReturnHeader, SalesReturn>($"{Screen}-find", 0);
        page.WaitForAssertion(() => page.Find($"[data-testid={Screen}-doc-no]").TextContent.Should().Be(ReturnNo));
        return page;
    }

    private static List<SalesReturnLine> Rows(IRenderedComponent<SalesReturn> page)
    {
        var lines = Lines(page);
        return [.. Enumerable.Range(0, lines.Rows.Count).Select(i => Frame(page).Lines.GetItem(lines.KeyOf(i)))];
    }

    private static AngleSharp.Dom.IElement FieldBox(IRenderedComponent<SalesReturn> page, string prop) =>
        page.Find($"[data-testid={Screen}-header-{prop}]").Closest(".quro-field")!;

    private static DataGridPage<SalesReturnLine> Lines(IRenderedComponent<SalesReturn> page) =>
        page.DataGrid<SalesReturnLine, SalesReturn>($"{Screen}-line");

    private static QuroHeaderDetail<SalesReturnHeader, SalesReturnLine> Frame(IRenderedComponent<SalesReturn> page) =>
        page.FindComponent<QuroHeaderDetail<SalesReturnHeader, SalesReturnLine>>().Instance;

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<SalesReturn> page, string action) =>
        page.Find($"[data-testid={Screen}-toolbar-{action}], [data-testid={Screen}-line-{action}]");

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>Sales return, shipment, localization, warehouse, profile, code and field policy API.</summary>
    private sealed class FakeSalesReturnApi : HttpMessageHandler
    {
        public static readonly DateTimeOffset Updated = new(2026, 12, 10, 1, 0, 0, TimeSpan.Zero);

        private string _status = SalesReturnStatus.Open;

        public List<SaveSalesReturnRequest> Saved { get; } = [];

        public List<DateTimeOffset> Voided { get; } = [];

        public bool RefuseVoid { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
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
                        [new CurrencyDto("USD", "US Dollar", 2, "US")], [new CountryDecimalDto("US", "SD", 2)], [new DecimalSettingDto("SD", 2, "HALF_UP")]));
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
                case "/" + ShipmentRoutes.Base:
                    return Json(query["shipNo"] is { } shipNo && !"SH-100".StartsWith(shipNo, StringComparison.Ordinal)
                        ? []
                        : new List<ShipmentSummaryDto> { new(100, "SH-100", "BL", "SHIP_THEN_BILL", new DateOnly(2026, 12, 1), 7, "Beta", "USD", null, 150m) });
                case "/" + SalesReturnRoutes.Base + "/" + SalesReturnRoutes.ReturnableLines:
                    return Json(new List<SalesReturnableLineDto>
                    {
                        new(2001, 1, 11, "BOLT", "Hex Bolt", "EA", 2, "EAST", "*", false, 10m, 0m, 10m, 4m),
                        new(2002, 2, 12, "RESIN", "Resin", "KG", 1, "MAIN", "L1", true, 5m, 0m, 5m, 0m),
                        new(2003, 3, 11, "BOLT", "Hex Bolt", "EA", 2, "EAST", "*", false, 3m, 3m, 0m, 0m),
                    });
                case "/" + SalesReturnRoutes.Base when request.Method == HttpMethod.Get:
                    return Json(new List<SalesReturnSummaryDto> { new(8001, ReturnNo, new DateOnly(2026, 12, 10), 7, "Beta", "SH-100", _status, "CM2612000009") });
                case "/" + SalesReturnRoutes.Base when request.Method == HttpMethod.Post:
                    Saved.Add((await request.Content!.ReadFromJsonAsync<SaveSalesReturnRequest>(cancellationToken))!);
                    return Json(new SalesReturnCreatedDto(8001, ReturnNo, 9001, "CM2612000009"), HttpStatusCode.Created);
                case "/api/sd/sales-returns/8001/void":
                    if (RefuseVoid)
                    {
                        return Json(new { status = 409, code = "SD-E-559", args = new[] { ReturnNo } }, HttpStatusCode.Conflict);
                    }
                    Voided.Add((await request.Content!.ReadFromJsonAsync<VoidSalesReturnRequest>(cancellationToken))!.UpdatedAt);
                    _status = SalesReturnStatus.Void;
                    return Json(Return());
                case "/api/sd/sales-returns/8001":
                    return Json(Return());
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        // 6 bolts back to EAST at the issue cost 4.50: 4 off the unbilled qty, 2 on the Credit Memo
        private SalesReturnDto Return() => new(
            8001, ReturnNo, 100, "SH-100", 7, "Beta", DateOnly.FromDateTime(DateTime.Today), _status,
            _status == SalesReturnStatus.Void ? DateOnly.FromDateTime(DateTime.Today) : null,
            [false, false, true, false, false, false, false, false], "damaged",
            [new(5001, 1, 2001, 1, 11, "BOLT", "Hex Bolt", "EA", 2, "EAST", "*", "*", 6m, 4m, 2m, 4.5m)],
            new SalesReturnCreditMemoDto(9001, "CM2612000009", _status == SalesReturnStatus.Void ? "VO" : "OP", 15m, 15m),
            Updated, Updated, "kim", "kim");

        private static HttpResponseMessage Json<T>(T value, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = JsonContent.Create(value) };
    }
}

/// <summary>The sales return models (TASK-SD-066): the save request, the Lot cell and the chips.</summary>
public class SalesReturnModelTests
{
    [Fact, Trait("Id", "SD-UT-553"), Trait("Rule", "SD-BR-553"), Trait("Rule", "MM-BR-359")]
    public void Request_SendsOnlyTheLinesWithAQty_WithTheirWarehouseAndTheLotOfALotManagedLine()
    {
        var header = new SalesReturnHeader { ShipmentId = 100, ReturnDt = new DateOnly(2026, 12, 10), Remarks = "  ", CmReason08 = true };
        SalesReturnLine[] lines =
        [
            new() { ShipmentLineId = 2001, WarehouseId = 2, ReturnQty = 3m, LotNo = "*" },
            new() { ShipmentLineId = 2002, WarehouseId = 1, ReturnQty = 1m, LotManaged = true, LotNo = " l2 " },
            new() { ShipmentLineId = 2003, WarehouseId = 1, ReturnQty = 0m },
            new() { ShipmentLineId = 2004, WarehouseId = 1, ReturnQty = 2m, LotManaged = true, LotNo = " " },
        ];

        var request = header.ToRequest(lines);

        request.Should().BeEquivalentTo(new SaveSalesReturnRequest(100, new DateOnly(2026, 12, 10),
            [false, false, false, false, false, false, false, true], null,
            [new(2001, 2, 3m), new(2002, 1, 1m, "L2"), new(2004, 1, 2m, null)]));
    }

    [Fact, Trait("Rule", "MM-BR-363")]
    public void LotCell_IsLockedOnASavedLineAndALineWithoutLotManagement()
    {
        new SalesReturnLine { LotManaged = true }.IsCellLocked("lotNo").Should().BeFalse();
        new SalesReturnLine { LotManaged = false }.IsCellLocked("lotNo").Should().BeTrue();
        new SalesReturnLine { Id = 1, LotManaged = true }.IsCellLocked("lotNo").Should().BeTrue();
        new SalesReturnLine { LotManaged = false }.IsCellLocked("returnQty").Should().BeFalse();
    }

    [Fact, Trait("Rule", "SD-BR-559")]
    public void Status_OpenIsOkAndVoidable_VoidIsDanger()
    {
        var open = new SalesReturnHeader { Id = 1, Status = SalesReturnStatus.Open };
        var voided = new SalesReturnHeader { Id = 1, Status = SalesReturnStatus.Void };

        (SalesReturnStatus.ChipOf(open.Status), SalesReturnStatus.CanVoid(open), SalesReturnStatus.CanSave(open))
            .Should().Be((ChipKind.Ok, true, false));
        (SalesReturnStatus.ChipOf(voided.Status), SalesReturnStatus.CanVoid(voided)).Should().Be((ChipKind.Danger, false));
        SalesReturnStatus.CanSave(new SalesReturnHeader()).Should().BeTrue();
    }
}
