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
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Contracts.Mm.VendorReturns;
using QuroErp.Contracts.Mm.Warehouses;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Codes;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Bc.UserProfiles;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.GoodsReceipts;
using QuroErp.Web.Mm.VendorReturns;
using QuroErp.Web.Mm.Warehouses;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>
/// Vendor return screen /mm/vendor-return (MM-UC-033, TASK-MM-050) against a fake API. The company is US (base USD). Warehouses:
/// MAIN (1, the user's default) and EAST (2) are general, CONS (9) is the consignment warehouse. Receipt GR-100 (vendor Acme) has
/// a bolt line in MAIN with Lot '*' (returnable 10, uninvoiced 4), a lot-managed resin line in EAST with Lot L1 (returnable 5)
/// and a line returned in full.
/// </summary>
public class VendorReturnScreenTests : BunitContext
{
    private const string Screen = "vendor-return";
    private const string ReturnNo = "VR2612000001";
    private readonly FakeVendorReturnApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public VendorReturnScreenTests()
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
        Services.AddHttpClient<VendorReturnApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<GoodsReceiptApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<WarehouseApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<UserProfileApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<FieldPolicyApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<FieldPolicyCache>();
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "MM-UC-033-T01"), Trait("Rule", "MM-BR-703"), Trait("Rule", "MM-BR-784")]
    public void New_StartsTodayInTheUsersWarehouse_AsksForTheReceipt_WithVoidDisabledNotHidden()
    {
        var page = RenderAs("admin");

        page.Find($"[data-testid={Screen}-doc-no]").TextContent.Should().Be("새 문서");
        page.Field($"{Screen}-header-warehouse-code").Value.Should().Be("MAIN");
        Frame(page).Header.ReturnDt.Should().Be(DateOnly.FromDateTime(DateTime.Today));
        page.FindAll($"[data-testid={Screen}-status-chip] .quro-chip").Should().BeEmpty("a new document has no chip");
        Button(page, "void").HasAttribute("disabled").Should().BeTrue("a blocked command is disabled, not hidden");
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("원 입고를 먼저 고르세요");
    }

    [Fact, Trait("Id", "MM-UC-033-T01")]
    public void HeaderFields_ColorRequiredInputAndReadOnlyFields()
    {
        var page = RenderAs("admin");

        FieldBox(page, "gr-no").ClassList.Should().Contain(["quro-field-input", "quro-field-required"]);
        FieldBox(page, "return-dt").ClassList.Should().Contain("quro-field-required");
        FieldBox(page, "warehouse-code").ClassList.Should().Contain("quro-field-input").And.NotContain("quro-field-required");
        FieldBox(page, "remarks").ClassList.Should().Contain("quro-field-input").And.NotContain("quro-field-required");
        foreach (var readOnly in new[] { "return-no", "vendor-name", "debit-memo-no", "debit-memo-bal-amt", "void-dt" })
        {
            FieldBox(page, readOnly).ClassList.Should().Contain("quro-field-readonly").And.NotContain("quro-field-input");
        }
    }

    [Fact, Trait("Id", "MM-UT-781"), Trait("Rule", "MM-BR-781"), Trait("Rule", "MM-BR-783"), Trait("Rule", "MM-BR-785")]
    public void TypedReceipt_SetsTheVendor_AndTakesItsReturnableLines_InTheirWarehouseAndLot()
    {
        var page = RenderWithReceipt();

        Frame(page).Header.VendorName.Should().Be("Acme");
        Frame(page).Header.GoodsReceiptId.Should().Be(100);
        var rows = Rows(page);
        rows.Select(l => (l.GrSeq, l.ItemCd, l.WarehouseCode, l.LotNo, l.ReturnableQty, l.UninvoicedQty, l.ReturnQty))
            .Should().Equal((1, "BOLT", "MAIN", "*", (decimal?)10m, (decimal?)4m, (decimal?)0m), (2, "RESIN", "EAST", "L1", 5m, 0m, 0m));
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("반품 수량을 넣으세요");
    }

    [Fact, Trait("Id", "MM-UT-355"), Trait("Rule", "MM-BR-785"), Trait("Rule", "MM-BR-355"), Trait("Rule", "MM-BR-363")]
    public async Task Lines_KeepTheReceiptLot_ReadOnly_AndTakeTheReturnQtyAndWarehouse()
    {
        var page = RenderWithReceipt();
        var lines = Lines(page);

        lines.IsReadOnly(1, "lotNo").Should().BeTrue("the return issues the receipt line's Lot (MM-BR-785)");
        (await lines.EditAsync(1, "lotNo", "L9")).Should().BeFalse();
        lines.IsReadOnly(0, "returnableQty").Should().BeTrue();
        (await lines.EditAsync(1, "returnQty", "2")).Should().BeTrue();
        (await lines.EditAsync(1, "warehouseCode", "main")).Should().BeTrue();

        page.WaitForAssertion(() => Frame(page).Lines.GetItem(lines.KeyOf(1)).WarehouseId.Should().Be(1));
    }

    [Fact, Trait("Id", "MM-UT-703"), Trait("Rule", "MM-BR-703")]
    public void HeaderWarehouse_SetsEveryLineWarehouse()
    {
        var page = RenderWithReceipt();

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

    [Fact, Trait("Rule", "MM-BR-781")]
    public void UnknownReceipt_ClearsTheReceiptAndLines_WithAMessage()
    {
        var page = RenderWithReceipt();

        page.Field($"{Screen}-header-gr-no").Change("GR-999");

        page.WaitForAssertion(() => Frame(page).Header.GoodsReceiptId.Should().BeNull());
        Lines(page).Rows.Should().BeEmpty();
        page.Find($"[data-testid={Screen}-message]").TextContent.Should().Contain("GR-999");
    }

    [Fact, Trait("Id", "MM-UC-033-T02"), Trait("Rule", "MM-BR-786"), Trait("Rule", "MM-BR-787")]
    public async Task Save_PostsTheLinesWithAQty_AndOpensTheSavedReturnWithItsDebitMemo_ReadOnly()
    {
        var page = RenderWithReceipt();
        var lines = Lines(page);
        (await lines.EditAsync(0, "returnQty", "6")).Should().BeTrue();
        page.Field($"{Screen}-header-remarks").Change(" damaged ");

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find($"[data-testid={Screen}-doc-no]").TextContent.Should().Be(ReturnNo));
        var saved = _api.Saved.Should().ContainSingle().Subject;
        (saved.GoodsReceiptId, saved.ReturnDt, saved.Remarks).Should().Be((100L, (DateOnly?)DateOnly.FromDateTime(DateTime.Today), "damaged"));
        saved.Lines.Should().Equal(new SaveVendorReturnLineRequest(1001, 1, 6m));
        Frame(page).Header.DebitMemoNo.Should().Be("VI2612000009");
        page.Find($"[data-testid={Screen}-status-chip] .quro-chip").ClassList.Should().Contain("quro-chip-ok");
        Rows(page).Single().DebitQty.Should().Be(2m);
        page.Find($"[data-testid={Screen}-totals-amt]").TextContent.Should().Contain("27.00").And.Contain("USD");
        Button(page, "save").HasAttribute("disabled").Should().BeTrue("a saved return is never changed (MM-BR-789)");
        Lines(page).IsReadOnly(0, "returnQty").Should().BeTrue();
        Button(page, "void").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Id", "MM-UT-789"), Trait("Rule", "MM-BR-789")]
    public void Void_AsksFirst_SendsTheUpdatedAt_AndShowsTheVoidReturn()
    {
        var page = Open();
        _confirm.Answer = true;

        Button(page, "void").Click();

        page.WaitForAssertion(() => _api.Voided.Should().ContainSingle());
        _confirm.Questions.Should().NotBeEmpty();
        _api.Voided[0].Should().Be(FakeVendorReturnApi.Updated);
        page.WaitForAssertion(() => page.Find($"[data-testid={Screen}-status-chip] .quro-chip").ClassList.Should().Contain("quro-chip-danger"));
        Button(page, "void").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UC-033-T03"), Trait("Rule", "MM-BR-789")]
    public void Void_OfAClearedDebitMemo_ShowsTheConflict()
    {
        var page = Open();
        _confirm.Answer = true;
        _api.RefuseVoid = true;

        Button(page, "void").Click();

        page.WaitForAssertion(() => page.Find($"[data-testid={Screen}-message]").TextContent.Should().Contain(ReturnNo));
        Frame(page).Header.Status.Should().Be(VendorReturnStatus.Open);
    }

    [Fact, Trait("Rule", "BC-BR-214")]
    public void WithoutWriteAccess_SaveAndLookupsAreDisabled()
    {
        var page = RenderAs("user");

        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
        page.Find($"[data-testid={Screen}-header-gr-lookup]").HasAttribute("disabled").Should().BeTrue();
        page.Find($"[data-testid={Screen}-header-warehouse-lookup]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void Labels_FollowTheLanguage()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = RenderAs("admin");

        page.Find($"[data-testid={Screen}-title] h1").TextContent.Should().Be("Vendor Return");
        Lines(page).Headers.Select(h => h.Title).Should().Contain(["Issue Warehouse", "Lot", "Returnable Qty", "Return Qty", "Debit Qty"]);
        page.Find($"[data-testid={Screen}-header]").TextContent.Should().Contain("Goods Receipt").And.Contain("Debit Memo");
    }

    private IRenderedComponent<VendorReturn> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<VendorReturn>();
        page.WaitForElement($"[data-testid={Screen}-header-gr-no]");
        return page;
    }

    // A new return from receipt GR-100
    private IRenderedComponent<VendorReturn> RenderWithReceipt()
    {
        var page = RenderAs("admin");
        page.Field($"{Screen}-header-gr-no").Change("gr-100");
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        return page;
    }

    // The saved return, opened from the find dialog
    private IRenderedComponent<VendorReturn> Open()
    {
        var page = RenderAs("admin");
        Button(page, "search").Click();
        page.WaitForAssertion(() => page.LookupRows($"{Screen}-find").Should().NotBeEmpty());
        page.PickLookupRow<VendorReturnHeader, VendorReturn>($"{Screen}-find", 0);
        page.WaitForAssertion(() => page.Find($"[data-testid={Screen}-doc-no]").TextContent.Should().Be(ReturnNo));
        return page;
    }

    private static List<VendorReturnLine> Rows(IRenderedComponent<VendorReturn> page)
    {
        var lines = Lines(page);
        return [.. Enumerable.Range(0, lines.Rows.Count).Select(i => Frame(page).Lines.GetItem(lines.KeyOf(i)))];
    }

    private static AngleSharp.Dom.IElement FieldBox(IRenderedComponent<VendorReturn> page, string prop) =>
        page.Find($"[data-testid={Screen}-header-{prop}]").Closest(".quro-field")!;

    private static DataGridPage<VendorReturnLine> Lines(IRenderedComponent<VendorReturn> page) =>
        page.DataGrid<VendorReturnLine, VendorReturn>($"{Screen}-line");

    private static QuroHeaderDetail<VendorReturnHeader, VendorReturnLine> Frame(IRenderedComponent<VendorReturn> page) =>
        page.FindComponent<QuroHeaderDetail<VendorReturnHeader, VendorReturnLine>>().Instance;

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<VendorReturn> page, string action) =>
        page.Find($"[data-testid={Screen}-toolbar-{action}], [data-testid={Screen}-line-{action}]");

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>Vendor return, goods receipt, localization, warehouse, profile, code and field policy API.</summary>
    private sealed class FakeVendorReturnApi : HttpMessageHandler
    {
        public static readonly DateTimeOffset Updated = new(2026, 12, 9, 1, 0, 0, TimeSpan.Zero);

        private string _status = VendorReturnStatus.Open;

        public List<SaveVendorReturnRequest> Saved { get; } = [];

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
                case "/" + GoodsReceiptRoutes.Base:
                    return Json(query["grNo"] is { } grNo && !"GR-100".StartsWith(grNo, StringComparison.Ordinal)
                        ? []
                        : new List<GoodsReceiptSummaryDto> { new(100, "GR-100", "OP", new DateOnly(2026, 12, 1), 7, "Acme", "USD", 150m) });
                case "/" + VendorReturnRoutes.Base + "/" + VendorReturnRoutes.ReturnableLines:
                    return Json(new List<ReturnableLineDto>
                    {
                        new(1001, 1, 11, "BOLT", "Hex Bolt", "EA", 1, "MAIN", "*", 10m, 0m, 10m, 4m),
                        new(1002, 2, 12, "RESIN", "Resin", "KG", 2, "EAST", "L1", 5m, 0m, 5m, 0m),
                        new(1003, 3, 11, "BOLT", "Hex Bolt", "EA", 1, "MAIN", "*", 3m, 3m, 0m, 0m),
                    });
                case "/" + VendorReturnRoutes.Base when request.Method == HttpMethod.Get:
                    return Json(new List<VendorReturnSummaryDto> { new(8001, ReturnNo, new DateOnly(2026, 12, 9), 7, "Acme", "GR-100", _status, "VI2612000009") });
                case "/" + VendorReturnRoutes.Base when request.Method == HttpMethod.Post:
                    Saved.Add((await request.Content!.ReadFromJsonAsync<SaveVendorReturnRequest>(cancellationToken))!);
                    return Json(new VendorReturnCreatedDto(8001, ReturnNo, 9001, "VI2612000009"), HttpStatusCode.Created);
                case "/api/mm/vendor-returns/8001/void":
                    if (RefuseVoid)
                    {
                        return Json(new { status = 409, code = "MM-E-789", args = new[] { ReturnNo } }, HttpStatusCode.Conflict);
                    }
                    Voided.Add((await request.Content!.ReadFromJsonAsync<VoidVendorReturnRequest>(cancellationToken))!.UpdatedAt);
                    _status = VendorReturnStatus.Void;
                    return Json(Return());
                case "/api/mm/vendor-returns/8001":
                    return Json(Return());
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        // 6 bolts returned from MAIN at 4.50: 4 uninvoiced, 2 on the Debit Memo
        private VendorReturnDto Return() => new(
            8001, ReturnNo, 100, "GR-100", 7, "Acme", DateOnly.FromDateTime(DateTime.Today), _status,
            _status == VendorReturnStatus.Void ? DateOnly.FromDateTime(DateTime.Today) : null, "damaged",
            [new(5001, 1, 1001, 1, 11, "BOLT", "Hex Bolt", "EA", 1, "MAIN", "*", "*", 6m, 2m, 4.5m)],
            new VendorReturnDebitMemoDto(9001, "VI2612000009", _status, -9m, -9m), Updated, Updated, "kim", "kim");

        private static HttpResponseMessage Json<T>(T value, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = JsonContent.Create(value) };
    }
}

/// <summary>The vendor return models (TASK-MM-050): the save request and the chips.</summary>
public class VendorReturnModelTests
{
    [Fact, Trait("Id", "MM-UT-783"), Trait("Rule", "MM-BR-783")]
    public void Request_SendsOnlyTheLinesWithAQty_WithTheirWarehouse()
    {
        var header = new VendorReturnHeader { GoodsReceiptId = 100, ReturnDt = new DateOnly(2026, 12, 9), Remarks = "  " };
        VendorReturnLine[] lines =
        [
            new() { GoodsReceiptLineId = 1001, WarehouseId = 2, ReturnQty = 3m },
            new() { GoodsReceiptLineId = 1002, WarehouseId = 1, ReturnQty = 0m },
            new() { GoodsReceiptLineId = 1003, WarehouseId = 1 },
        ];

        var request = header.ToRequest(lines);

        request.Should().BeEquivalentTo(new SaveVendorReturnRequest(100, new DateOnly(2026, 12, 9), null, [new(1001, 2, 3m)]));
    }

    [Fact, Trait("Rule", "MM-BR-789")]
    public void Status_OpenIsOkAndVoidable_VoidIsDanger()
    {
        var open = new VendorReturnHeader { Id = 1, Status = VendorReturnStatus.Open };
        var voided = new VendorReturnHeader { Id = 1, Status = VendorReturnStatus.Void };

        (VendorReturnStatus.ChipOf(open.Status), VendorReturnStatus.CanVoid(open), VendorReturnStatus.CanSave(open))
            .Should().Be((ChipKind.Ok, true, false));
        (VendorReturnStatus.ChipOf(voided.Status), VendorReturnStatus.CanVoid(voided)).Should().Be((ChipKind.Danger, false));
        VendorReturnStatus.CanSave(new VendorReturnHeader()).Should().BeTrue();
    }
}
