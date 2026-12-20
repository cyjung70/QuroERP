using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Pages.Sd.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.SalesOrders;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>
/// Sales order review grid /sd/sales-order-review (TASK-CORE-119, review-grid.md) against a fake sales order API: bulk confirm with
/// a result per row, the warning question asked once, and the unconfirm button with the reason it is disabled.
/// </summary>
public class SalesOrderReviewScreenTests : BunitContext
{
    private const string Screen = "sales-order-review";
    private readonly FakeOrderApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public SalesOrderReviewScreenTests()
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
        Services.AddHttpClient<SalesOrderApiClient>(http => http.BaseAddress = new Uri("http://api.test"))
            .ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "CORE-119-UT-01"), Trait("Rule", "BC-BR-601")]
    public void Open_ShowsTheDraftsWithTheirChip_AndTheLinesOfTheFirst()
    {
        _api.Add(1, "SO2612000001", "DR");
        _api.Add(2, "SO2612000002", "CF");
        _api.Add(3, "SO2612000003", "DR");

        var page = RenderAs("admin");

        var grid = Docs(page);
        page.WaitForAssertion(() => grid.Column("DocNo").Should().Equal("SO2612000001", "SO2612000003"));
        Statuses(grid).Should().Equal("임시", "임시");
        page.WaitForAssertion(() => page.Find($"[data-testid={Screen}-line-title]").TextContent.Should().Contain("SO2612000001"));
        Lines(page).Column("ItemCd").Should().Equal("DEMO-BOLT-10");
    }

    [Fact, Trait("Id", "CORE-119-UT-02"), Trait("Rule", "BC-BR-606")]
    public void ConfirmChecked_PartlyConfirmed_ShowsEachRowsResult_AndOneMessageLine()
    {
        _api.Add(1, "SO2612000001", "DR");
        _api.Add(2, "SO2612000002", "DR");
        _api.Add(3, "SO2612000003", "DR");
        _api.Results = [
            [
                new ConfirmDocumentResult(1, true),
                new ConfirmDocumentResult(2, false, "Validation.Required", [],
                    [new FieldErrorDto(0, "remarks", null, "Validation.Required", []), new FieldErrorDto(1, "soQty", "0", "Validation.Required", [])]),
                new ConfirmDocumentResult(3, false, "BC-E-601", ["SO2612000003"]),
            ],
        ];
        var page = RenderAs("admin");
        var grid = Docs(page);
        page.WaitForAssertion(() => grid.Rows.Should().HaveCount(3));

        for (var i = 0; i < 3; i++)
        {
            grid.ToggleRowCheck(i).Should().BeTrue();
        }
        page.Find($"[data-testid={Screen}-toolbar-confirm]").Click();

        page.WaitForAssertion(() => Message(page).Should().Be("성공 1건, 실패 2건. 표시한 행을 확인하세요."));
        _api.ConfirmRequests.Should().ContainSingle();
        _api.ConfirmRequests[0].ConfirmWarnings.Should().BeFalse();
        _api.ConfirmRequests[0].Items!.Select(i => i.Id).Should().Equal(1, 2, 3);
        // The confirmed row gets the confirmed badge and loses its check; the failed rows keep theirs and show the row mark
        grid.RowState(0).Should().Be(("확정", "success", (string?)null));
        grid.RowState(1).Mark.Should().Be("error");
        grid.RowState(2).Mark.Should().Be("error");
        grid.IsRowChecked(0).Should().BeFalse();
        grid.IsRowChecked(1).Should().BeTrue();
        grid.IsRowChecked(2).Should().BeTrue();
        // The failed rows keep their marks: the cell errors on their cells, the reason on the row
        var docs = page.FindComponent<QuroReviewGrid<SalesOrderReviewRow, SalesOrderLine>>().Instance.Documents;
        var keys = docs.RowKeys.ToList();
        docs.GetCellMark(keys[1], "Remarks").Should().NotBeNull();
        docs.GetRowMark(keys[2])!.MessageKey.Should().Contain("SO2612000003");
        grid.RowState(2).Text.Should().Contain("SO2612000003");
        keys.Select(k => docs.GetItem(k).ConfirmStatus).Should().Equal("CF", "DR", "DR");
        // A confirmed row stays where it is: no new search
        _api.SearchCalls.Should().Be(1);
    }

    [Fact, Trait("Id", "CORE-119-UT-03"), Trait("Rule", "BC-BR-606")]
    public void ConfirmChecked_WithWarnings_AsksOnce_ThenSendsThoseAgainWithConfirmWarnings()
    {
        _api.Add(1, "SO2612000001", "DR");
        _api.Add(2, "SO2612000002", "DR");
        _api.Add(3, "SO2612000003", "DR");
        IReadOnlyList<ApiWarning> credit = [new ApiWarning("SD-W-309", ["BLUE RIVER MARKET", "1,000.00"])];
        _api.Results = [
            [new ConfirmDocumentResult(1, false, "SD-W-309", [], null, credit), new ConfirmDocumentResult(2, true),
                new ConfirmDocumentResult(3, false, "SD-W-309", [], null, credit)],
            [new ConfirmDocumentResult(1, true), new ConfirmDocumentResult(3, true)],
        ];
        var page = RenderAs("admin");
        var grid = Docs(page);
        page.WaitForAssertion(() => grid.Rows.Should().HaveCount(3));
        for (var i = 0; i < 3; i++)
        {
            grid.ToggleRowCheck(i);
        }

        page.Find($"[data-testid={Screen}-toolbar-confirm]").Click();

        page.WaitForAssertion(() => Message(page).Should().Be("3건을 확정했습니다."));
        _confirm.Questions.Should().Equal("경고 2건 포함, 그래도 확정할까요?");
        _api.ConfirmRequests.Should().HaveCount(2);
        _api.ConfirmRequests[1].ConfirmWarnings.Should().BeTrue();
        _api.ConfirmRequests[1].Items!.Select(i => i.Id).Should().Equal(1, 3);
        Statuses(grid).Should().Equal("확정", "확정", "확정");
    }

    [Fact, Trait("Id", "CORE-119-UT-04"), Trait("Rule", "BC-BR-606")]
    public void ConfirmChecked_WarningDeclined_LeavesThoseDrafts()
    {
        _api.Add(1, "SO2612000001", "DR");
        _api.Results = [[new ConfirmDocumentResult(1, false, "SD-W-309", [], null, [new ApiWarning("SD-W-309", ["A", "1"])])]];
        _confirm.Answer = false;
        var page = RenderAs("admin");
        var grid = Docs(page);
        page.WaitForAssertion(() => grid.Rows.Should().HaveCount(1));
        grid.ToggleRowCheck(0);

        page.Find($"[data-testid={Screen}-toolbar-confirm]").Click();

        page.WaitForAssertion(() => Message(page).Should().Be("성공 0건, 실패 1건. 표시한 행을 확인하세요."));
        _api.ConfirmRequests.Should().ContainSingle();
        Statuses(grid).Should().Equal("임시");
    }

    [Fact, Trait("Id", "CORE-119-UT-05"), Trait("Rule", "BC-BR-610")]
    public void Unconfirm_IsDisabledWithItsReason_UnlessTheSelectedRowIsConfirmedAndCanUnconfirm()
    {
        _api.Add(1, "SO2612000001", "DR");
        _api.Add(2, "SO2612000002", "CF", canUnconfirm: false);
        _api.Add(3, "SO2612000003", "CF", canUnconfirm: true);
        var page = RenderAs("admin");
        var grid = Docs(page);
        page.WaitForAssertion(() => grid.Rows.Should().HaveCount(1));
        var button = $"[data-testid={Screen}-toolbar-unconfirm]";

        // The first draft is selected
        page.WaitForAssertion(() => page.Find(button).GetAttribute("title").Should().Be("임시 문서라 확정 취소할 수 없습니다."));
        page.Find(button).HasAttribute("disabled").Should().BeTrue();

        // The confirmed orders
        page.Field($"{Screen}-search-confirm-status").Change("CF");
        page.Find($"[data-testid={Screen}-toolbar-search]").Click();
        page.WaitForAssertion(() => grid.Column("DocNo").Should().Equal("SO2612000002", "SO2612000003"));

        grid.Select(0);
        page.WaitForAssertion(() => page.Find(button).GetAttribute("title").Should().StartWith("다음 단계 문서가 있거나"));
        page.Find(button).HasAttribute("disabled").Should().BeTrue();

        grid.Select(1);
        page.WaitForAssertion(() => page.Find(button).HasAttribute("disabled").Should().BeFalse());
        page.Find(button).HasAttribute("title").Should().BeFalse();

        page.Find(button).Click();

        page.WaitForAssertion(() => _api.Unconfirmed.Should().Equal(3L));
        _confirm.Questions.Should().Equal("SO2612000003의 확정을 취소할까요? 문서는 임시로 돌아갑니다.");
        page.WaitForAssertion(() => Statuses(grid)[1].Should().Be("임시"));
    }

    [Fact, Trait("Id", "CORE-119-UT-07"), Trait("Rule", "BC-BR-604")]
    public void Save_SendsTheChangedHeaderFieldAndLines_OfTheDraftOnly()
    {
        _api.Add(1, "SO2612000001", "DR");
        _api.Add(2, "SO2612000002", "DR");
        var page = RenderAs("admin");
        var grid = Docs(page);
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));

        // A check alone is not a change
        grid.ToggleRowCheck(1);
        page.Find($"[data-testid={Screen}-toolbar-save]").Click();
        page.WaitForAssertion(() => Message(page).Should().Be("저장할 변경 내용이 없습니다."));

        grid.Edit(0, "Remarks", "Checked by phone").Should().BeTrue();
        Lines(page).Edit(0, "SoQty", "12").Should().BeTrue();
        page.Find($"[data-testid={Screen}-toolbar-save]").Click();

        page.WaitForAssertion(() => Message(page).Should().Be("저장했습니다."));
        var (id, saved) = _api.Updates.Should().ContainSingle().Subject;
        id.Should().Be(1);
        saved.Remarks.Should().Be("Checked by phone");
        saved.Lines.Should().ContainSingle().Which.SoQty.Should().Be(12m);
        saved.UpdateCustomerShipTo.Should().BeFalse();
        saved.UpdatePriceLevel.Should().BeFalse();
    }

    [Fact, Trait("Id", "CORE-119-UT-06"), Trait("Rule", "BC-BR-609")]
    public void UserWithoutFullAccess_CannotConfirmOrUnconfirm()
    {
        _api.Add(1, "SO2612000001", "DR");

        var page = RenderAs("user");

        page.WaitForAssertion(() => Docs(page).Rows.Should().HaveCount(1));
        page.Find($"[data-testid={Screen}-toolbar-confirm]").HasAttribute("disabled").Should().BeTrue();
        page.Find($"[data-testid={Screen}-toolbar-unconfirm]").HasAttribute("disabled").Should().BeTrue();
        page.Find($"[data-testid={Screen}-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
    }

    private IRenderedComponent<SalesOrderReview> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<SalesOrderReview>();
        page.WaitForAssertion(() => _api.SearchCalls.Should().BeGreaterThan(0));
        return page;
    }

    private static DataGridPage<SalesOrderReviewRow> Docs(IRenderedComponent<SalesOrderReview> page) =>
        page.DataGrid<SalesOrderReviewRow, SalesOrderReview>($"{Screen}-grid");

    private static DataGridPage<SalesOrderLine> Lines(IRenderedComponent<SalesOrderReview> page) =>
        page.DataGrid<SalesOrderLine, SalesOrderReview>($"{Screen}-line-grid");

    // The confirm status badges in the row state column (their tooltip is the status name)
    private static IReadOnlyList<string?> Statuses(DataGridPage<SalesOrderReviewRow> grid) =>
        [.. Enumerable.Range(0, grid.Rows.Count).Select(i => grid.RowState(i).Text)];

    private static string Message(IRenderedComponent<SalesOrderReview> page) =>
        page.Find($"[data-testid={Screen}-message]").TextContent.Trim();

    /// <summary>Sales order API over a list of orders: list, read, bulk confirm with set results, unconfirm.</summary>
    private sealed class FakeOrderApi : HttpMessageHandler
    {
        private readonly List<SalesOrderDto> _orders = [];

        public List<IReadOnlyList<ConfirmDocumentResult>> Results { get; set; } = [];

        public List<ConfirmDocumentsRequest> ConfirmRequests { get; } = [];

        public List<long> Unconfirmed { get; } = [];

        public List<(long Id, SaveSalesOrderRequest Request)> Updates { get; } = [];

        public int SearchCalls { get; private set; }

        public void Add(long id, string soNo, string confirmStatus, bool canUnconfirm = false) =>
            _orders.Add(Order(id, soNo, confirmStatus, canUnconfirm));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            var basePath = SalesOrderRoutes.Base;
            if (request.Method == HttpMethod.Get && path == basePath)
            {
                SearchCalls++;
                return Json(_orders.Select(o => new SalesOrderSummaryDto(
                    o.Id, o.SoNo, o.Status, o.SoDt, o.CustomerId, o.CustomerName, o.CurrencyCode, o.TotSoAmt, o.ConfirmStatus)).ToList());
            }
            if (request.Method == HttpMethod.Post && path == $"{basePath}/{DocumentConfirmRoutes.Confirm}")
            {
                var confirm = (await request.Content!.ReadFromJsonAsync<ConfirmDocumentsRequest>(cancellationToken))!;
                ConfirmRequests.Add(confirm);
                var results = Results[ConfirmRequests.Count - 1];
                foreach (var ok in results.Where(r => r.Ok))
                {
                    Replace(ok.Id, o => o with { ConfirmStatus = "CF", UpdatedAt = o.UpdatedAt.AddMinutes(1) });
                }
                return Json(new ConfirmDocumentsResponse(results));
            }
            var parts = path[(basePath.Length + 1)..].Split('/');
            var id = long.Parse(parts[0], CultureInfo.InvariantCulture);
            if (request.Method == HttpMethod.Get && parts.Length == 1)
            {
                return Json(_orders.Single(o => o.Id == id));
            }
            if (request.Method == HttpMethod.Put && parts.Length == 1)
            {
                var save = (await request.Content!.ReadFromJsonAsync<SaveSalesOrderRequest>(cancellationToken))!;
                Updates.Add((id, save));
                return Json(Replace(id, o => o with { Remarks = save.Remarks, UpdatedAt = o.UpdatedAt.AddMinutes(1) }));
            }
            if (request.Method == HttpMethod.Post && parts is [_, DocumentConfirmRoutes.Unconfirm])
            {
                Unconfirmed.Add(id);
                return Json(Replace(id, o => o with { ConfirmStatus = "DR", CanUnconfirm = false }));
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private SalesOrderDto Replace(long id, Func<SalesOrderDto, SalesOrderDto> change)
        {
            var index = _orders.FindIndex(o => o.Id == id);
            _orders[index] = change(_orders[index]);
            return _orders[index];
        }

        private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

        private static SalesOrderDto Order(long id, string soNo, string confirmStatus, bool canUnconfirm) => new(
            id, soNo, "SO", 7, "BLUE RIVER MARKET", new DateOnly(2026, 12, 1), null, null, "USD", 1m, "SHIP_AND_BILL", false,
            null, null, null, null, null, null, null, null, null, null, null, null, null, "From an interface", null,
            9m, 0m, 9m, 9m,
            [new SalesOrderLineDto(id * 10, 1, 5, "DEMO-BOLT-10", "Demo bolt", 10m, 0.9m, 9m, null, 0m, 0.9m, 1, 9m, 0m, 0m, 0m, null, "EA")],
            new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), ConfirmStatus: confirmStatus, CanUnconfirm: canUnconfirm);
    }
}
