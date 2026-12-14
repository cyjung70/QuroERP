using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Mm.Inventory;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Inventory;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>Inventory month closing screen /mm/inventory-closing (MM-UC-008, TASK-MM-016) against a fake API. The company is KR (base KRW).</summary>
public class InventoryClosingScreenTests : BunitContext
{
    private const string Screen = "inventory-closing";
    private readonly FakeClosingApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public InventoryClosingScreenTests()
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
        Services.AddHttpClient<InventoryClosingApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "MM-UT-406"), Trait("Rule", "MM-BR-406"), Trait("Rule", "MM-BR-417")]
    public void Open_ShowsTheMonths_AndTheDraftOfTheTargetMonth()
    {
        var page = Open();

        page.Field("inventory-closing-header-last-closed-month").Value.Should().Be("2026-10");
        page.Field("inventory-closing-header-target-month").Value.Should().Be("2026-11");
        page.Field("inventory-closing-header-adjust-no").Value.Should().Be("CA2611000001");
        page.Field("inventory-closing-header-status").Value.Should().Be("초안");
        page.Field("inventory-closing-header-target-month").IsReadOnly.Should().BeTrue();
        page.Find("[data-testid=inventory-closing-status-chip-value]").TextContent.Should().Be("초안");
        var lines = Lines(page);
        lines.Column("itemCode").Should().Equal("BOLT", "RESIN");
        lines.Text(1, "movingAvgAmt").Should().Be("32,000");
        page.Find("[data-testid=inventory-closing-totals-moving-avg-amt]").TextContent.Should().Contain("36,500");
        page.Find("[data-testid=inventory-closing-totals-period-avg-amt]").TextContent.Should().Contain("36,000");
        page.Find("[data-testid=inventory-closing-totals-adjust-amt]").TextContent.Should().Contain("-500");
        Button(page, "add-row").HasAttribute("disabled").Should().BeTrue("lines come from Calculate only");
    }

    [Fact, Trait("Id", "MM-UT-406"), Trait("Rule", "MM-BR-406")]
    public void NoClosedMonth_ShowsNone_AndNoDraft_LeavesTheLinesEmpty()
    {
        _api.LastClosedMonth = null;
        _api.DraftId = null;

        var page = RenderAs("admin");

        page.WaitForAssertion(() => page.Field("inventory-closing-header-last-closed-month").Value.Should().Be("없음"));
        page.Field("inventory-closing-header-adjust-no").Value.Should().BeNullOrEmpty();
        Lines(page).Rows.Should().BeEmpty();
        Button(page, "calculate").HasAttribute("disabled").Should().BeFalse();
        Button(page, "close").HasAttribute("disabled").Should().BeTrue("there is no DRAFT to confirm");
        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UT-416"), Trait("Rule", "MM-BR-416"), Trait("Rule", "MM-BR-420")]
    public void Calculate_OverADraft_AsksFirst_ThenShowsTheNewDraft()
    {
        var page = Open();
        _confirm.Answer = false;

        Button(page, "calculate").Click();

        page.WaitForAssertion(() => _confirm.Questions.Should().ContainSingle().Which
            .Should().Be("다시 계산하면 수정한 조정 금액이 없어집니다. 계산할까요?"));
        _api.Calculated.Should().BeEmpty("no calculation after no");

        _confirm.Answer = true;
        Button(page, "calculate").Click();

        page.WaitForAssertion(() => _api.Calculated.Should().ContainSingle().Which.YearMonth.Should().Be("2026-11"));
        page.WaitForAssertion(() => page.Field("inventory-closing-header-adjust-no").Value.Should().Be("CA2611000002"));
        page.Find("[data-testid=inventory-closing-message]").TextContent.Should().Contain("CA2611000002");
    }

    [Fact, Trait("Id", "MM-UT-416"), Trait("Rule", "MM-BR-416")]
    public void Calculate_WithoutADraft_RunsAtOnce()
    {
        _api.DraftId = null;
        var page = RenderAs("admin");
        page.WaitForAssertion(() => page.Field("inventory-closing-header-target-month").Value.Should().Be("2026-11"));

        Button(page, "calculate").Click();

        page.WaitForAssertion(() => _api.Calculated.Should().ContainSingle());
        _confirm.Questions.Should().BeEmpty();
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
    }

    [Fact, Trait("Id", "MM-UT-407"), Trait("Rule", "MM-BR-407")]
    public void Calculate_NegativeClosing_ShowsTheItems()
    {
        _api.DraftId = null;
        _api.CalculateProblem = """{"status":422,"code":"MM-E-407","args":["RESIN / MAIN"]}""";
        var page = RenderAs("admin");
        page.WaitForAssertion(() => page.Field("inventory-closing-header-target-month").Value.Should().Be("2026-11"));

        Button(page, "calculate").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=inventory-closing-message]").TextContent
            .Should().Contain("RESIN / MAIN"));
    }

    [Fact, Trait("Id", "MM-UT-420"), Trait("Rule", "MM-BR-420"), Trait("Rule", "MM-BR-421")]
    public void AdjustAmount_IsEditable_OnlyWhenAllowed_AndTheItemEndsAboveZero()
    {
        var page = Open();
        var lines = Lines(page);

        lines.Edit(1, "adjustAmt", "-300").Should().BeTrue();
        lines.Edit(1, "editReason", "Freight").Should().BeTrue();
        lines.Edit(0, "adjustAmt", "10").Should().BeFalse("BOLT ends the month at 0 (MM-BR-421)");
        lines.Edit(1, "issueQty", "1").Should().BeFalse("only the amount and the reason are edited");
    }

    [Fact, Trait("Id", "MM-UT-420"), Trait("Rule", "MM-BR-420")]
    public void AdjustAmount_IsReadOnly_WhenTheSettingDoesNotAllowIt()
    {
        _api.AllowEdit = false;
        var page = Open();

        Lines(page).Edit(1, "adjustAmt", "-300").Should().BeFalse();
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("재고 설정이 조정 금액 수정을 허용하지 않습니다.");
    }

    [Fact, Trait("Id", "MM-UT-420"), Trait("Rule", "MM-BR-420")]
    public void Save_PutsTheEditedLinesOnly_AndAsksForTheReason()
    {
        var page = Open();
        var lines = Lines(page);
        lines.Edit(1, "adjustAmt", "-300").Should().BeTrue();
        Button(page, "close").HasAttribute("disabled").Should().BeTrue("the edits are saved before the confirm");

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=inventory-closing-message]").TextContent
            .Should().Be("조정 금액을 고친 사유를 넣으세요."));
        _api.UpdatedLines.Should().BeEmpty();

        lines.Edit(1, "editReason", "Freight").Should().BeTrue();
        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.UpdatedLines.Should().ContainSingle());
        _api.UpdatedLines[0].Should().Be(("/api/mm/cost-adjustments/700/lines/72", new UpdateCostAdjustmentLineRequest(-300m, "Freight", AuditTimes.Updated)));
        page.WaitForAssertion(() => Button(page, "close").HasAttribute("disabled").Should().BeFalse());
    }

    [Fact, Trait("Id", "MM-UT-404"), Trait("Rule", "MM-BR-404"), Trait("Rule", "MM-BR-418")]
    public void Close_AsksTheTargetMonth_ThenClosesIt()
    {
        var page = Open();

        Button(page, "close").Click();

        page.WaitForAssertion(() => _api.Closed.Should().ContainSingle().Which.Should().Be(new CloseInventoryRequest("2026-11", 700)));
        _confirm.Questions.Should().ContainSingle().Which.Should().StartWith("2026-11");
        page.WaitForAssertion(() => page.Field("inventory-closing-header-status").Value.Should().Be("확정"));
        page.Find("[data-testid=inventory-closing-message]").TextContent.Should().Be("2026-11을(를) 마감했습니다.");
        Button(page, "close").HasAttribute("disabled").Should().BeTrue();
        Lines(page).Edit(1, "adjustAmt", "1").Should().BeFalse("a confirmed document is read-only");
    }

    [Fact, Trait("Id", "MM-UC-008-T01"), Trait("Rule", "MM-BR-418")]
    public void Close_ChangedSinceTheCalculation_AsksToCalculateAgain()
    {
        var page = Open();
        _api.CloseProblem = """{"status":409,"code":"MM-E-418"}""";

        Button(page, "close").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=inventory-closing-message]").TextContent
            .Should().Be("계산 뒤 그 달 재고 이동이 바뀌었습니다. 계산을 다시 누른 뒤 확인하세요."));
        page.Find("[data-testid=inventory-closing-message]").GetAttribute("data-level").Should().Be("error");
        page.Field("inventory-closing-header-status").Value.Should().Be("초안");
        Button(page, "calculate").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Id", "MM-UT-417"), Trait("Rule", "MM-BR-417")]
    public void Find_OpensAConfirmedDocument_ReadOnly()
    {
        var page = Open();

        page.Find("[data-testid=inventory-closing-toolbar-search]").Click();
        page.WaitForAssertion(() => page.LookupRows("inventory-closing-find").Should().HaveCount(2));
        page.PickLookupRow<InventoryClosingHeader, InventoryClosing>("inventory-closing-find", 1);

        page.WaitForAssertion(() => page.Field("inventory-closing-header-adjust-no").Value.Should().Be("CA2610000001"));
        page.Field("inventory-closing-header-status").Value.Should().Be("확정");
        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
        Button(page, "close").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_CanOnlyRead()
    {
        var page = Open("user");

        Button(page, "calculate").HasAttribute("disabled").Should().BeTrue("disabled commands stay on the screen");
        Button(page, "close").HasAttribute("disabled").Should().BeTrue();
        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
        Lines(page).Edit(1, "adjustAmt", "-300").Should().BeFalse();
    }

    [Fact]
    public void Labels_AreTheEnglishResources_InEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = Open();

        page.Find("[data-testid=inventory-closing-title] h1").TextContent.Should().Be("Inventory Closing");
        Button(page, "calculate").TextContent.Should().Be("Calculate");
        Button(page, "close").TextContent.Should().Be("Confirm Closing");
        Lines(page).Headers.Select(h => h.Title).Should().Contain(
            ["Item Code", "Issue Qty", "Moving Average Cost", "Month Average Price", "Month Average Cost", "Calculated Adjustment",
             "Adjustment Amount", "Edit Reason", "Closing Qty"]);
        page.Find("[data-testid=inventory-closing-status-chip-value]").TextContent.Should().Be("Draft");
    }

    [Fact]
    public void Line_SendsAnEmptyAmountAsZero_AndATrimmedReason()
    {
        new CostAdjustmentLine { AdjustAmt = null, EditReason = " x ", UpdatedAt = AuditTimes.Updated }.ToRequest()
            .Should().Be(new UpdateCostAdjustmentLineRequest(0m, "x", AuditTimes.Updated));
        new CostAdjustmentLine { CalcAdjustAmt = 5m, AdjustAmt = 5m }.NeedsReason.Should().BeFalse();
        new CostAdjustmentLine { CalcAdjustAmt = 5m, AdjustAmt = 4m }.NeedsReason.Should().BeTrue();
        new CostAdjustmentLine { EndingQty = 0m }.CanEdit(true).Should().BeFalse();
        new CostAdjustmentLine { EndingQty = 1m }.CanEdit(false).Should().BeFalse();
    }

    private IRenderedComponent<InventoryClosing> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<InventoryClosing>();
        page.WaitForElement("[data-testid=inventory-closing-header-target-month]");
        return page;
    }

    private IRenderedComponent<InventoryClosing> Open(string role = "admin")
    {
        var page = RenderAs(role);
        page.WaitForAssertion(() => page.Find("[data-testid=inventory-closing-doc-no]").TextContent.Should().Be("CA2611000001"));
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        return page;
    }

    private static DataGridPage<CostAdjustmentLine> Lines(IRenderedComponent<InventoryClosing> page) =>
        page.DataGrid<CostAdjustmentLine, InventoryClosing>("inventory-closing-line");

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<InventoryClosing> page, string action) =>
        page.Find($"[data-testid={Screen}-toolbar-{action}], [data-testid={Screen}-line-{action}]");

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>Inventory closing and localization API: 2026-10 closed, the DRAFT 700 of 2026-11 and the confirmed 690 of 2026-10.</summary>
    private sealed class FakeClosingApi : HttpMessageHandler
    {
        public string? LastClosedMonth { get; set; } = "2026-10";

        public long? DraftId { get; set; } = 700;

        public bool AllowEdit { get; set; } = true;

        public string? CalculateProblem { get; set; }

        public string? CloseProblem { get; set; }

        public List<CalculateClosingRequest> Calculated { get; } = [];

        public List<CloseInventoryRequest> Closed { get; } = [];

        public List<(string Path, UpdateCostAdjustmentLineRequest Request)> UpdatedLines { get; } = [];

        private string _draftNo = "CA2611000001";
        private string _draftStatus = "DRAFT";
        private readonly Dictionary<long, (decimal Amt, string? Reason)> _edits = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            switch (path)
            {
                case "/" + LocalizationRoutes.Base:
                    return Json(new LocalizationDto("KR", "KRW", "ko", "Asia/Seoul", "VAT", "yyyy-MM-dd", "LINE", [],
                        [new CurrencyDto("KRW", "Won", 0, "KR")], [new CountryDecimalDto("KR", "MM", 2)], [new DecimalSettingDto("MM", 2, "HALF_UP")]));
                case "/" + InventoryClosingRoutes.Base:
                    var open = DraftId is { } id && _draftStatus == "DRAFT";
                    return Json(new InventoryClosingDto(LastClosedMonth, _draftStatus == "CONFIRMED" ? "2026-12" : "2026-11",
                        open ? new CostAdjustmentDraftDto(DraftId!.Value, _draftNo, "2026-11", AuditTimes.Created) : null, AllowEdit));
                case "/" + InventoryClosingRoutes.Calculate:
                    Calculated.Add((await request.Content!.ReadFromJsonAsync<CalculateClosingRequest>(cancellationToken))!);
                    if (CalculateProblem is { } calculateProblem)
                    {
                        return Problem(HttpStatusCode.UnprocessableEntity, calculateProblem);
                    }
                    _draftNo = DraftId is null ? "CA2611000001" : "CA2611000002";
                    DraftId = 700;
                    _edits.Clear();
                    return Json(new CalculateClosingResult(700, _draftNo), HttpStatusCode.Created);
                case "/" + InventoryClosingRoutes.Close:
                    Closed.Add((await request.Content!.ReadFromJsonAsync<CloseInventoryRequest>(cancellationToken))!);
                    if (CloseProblem is { } closeProblem)
                    {
                        return Problem(HttpStatusCode.Conflict, closeProblem);
                    }
                    _draftStatus = "CONFIRMED";
                    return Json(new CloseInventoryResult("2026-11", _draftNo));
                case "/" + InventoryClosingRoutes.CostAdjustments:
                    return Json(new List<CostAdjustmentSummaryDto>
                    {
                        new(700, _draftNo, "2026-11", _draftStatus, AuditTimes.Created, null, null),
                        new(690, "CA2610000001", "2026-10", "CONFIRMED", AuditTimes.Created, AuditTimes.Updated, null),
                    });
                case "/api/mm/cost-adjustments/700":
                    return Json(Document(700, _draftNo, "2026-11", _draftStatus));
                case "/api/mm/cost-adjustments/690":
                    return Json(Document(690, "CA2610000001", "2026-10", "CONFIRMED"));
                default:
                    if (request.Method == HttpMethod.Put && path.StartsWith("/api/mm/cost-adjustments/700/lines/", StringComparison.Ordinal))
                    {
                        var body = (await request.Content!.ReadFromJsonAsync<UpdateCostAdjustmentLineRequest>(cancellationToken))!;
                        UpdatedLines.Add((path, body));
                        var lineId = long.Parse(path[(path.LastIndexOf('/') + 1)..], CultureInfo.InvariantCulture);
                        _edits[lineId] = (body.AdjustAmt, body.EditReason);
                        return Json(Document(700, _draftNo, "2026-11", _draftStatus).Lines.Single(l => l.LineId == lineId));
                    }
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        // BOLT: 10 issued, ends at 0; RESIN: 10 issued at 3,200 moving / 3,150 month average, ends at 4
        private CostAdjustmentDto Document(long id, string no, string month, string status)
        {
            var resin = _edits.TryGetValue(72, out var edit) && id == 700 ? edit : (-500m, (string?)null);
            return new CostAdjustmentDto(id, no, month, status, AuditTimes.Created, "kim",
                status == "CONFIRMED" ? AuditTimes.Updated : null, status == "CONFIRMED" ? "kim" : null, null, null,
                [
                    new CostAdjustmentLineDto(71, 11, "BOLT", "Hex Bolt", 10m, 4500m, 450m, 4500m, 0m, 0m, null, 0m, null, AuditTimes.Updated),
                    new CostAdjustmentLineDto(72, 14, "RESIN", "Resin", 10m, 32000m, 3150m, 31500m, -500m, resin.Item1, resin.Item2, 4m, null,
                        AuditTimes.Updated),
                ]);
        }

        private static HttpResponseMessage Problem(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, null, "application/problem+json") };

        private static HttpResponseMessage Json<T>(T value, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = JsonContent.Create(value) };
    }
}
