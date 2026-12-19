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
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Contracts.Mm.SupplierInvoices;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.GoodsReceipts;
using QuroErp.Web.Mm.SupplierInvoices;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>
/// Goods receipt and supplier invoice review grids (TASK-CORE-120, review-grid.md) on the frame of TASK-CORE-119, against fake
/// APIs: the drafts show first, a save sends only the editable header fields with the saved lines unchanged (MM-BR-107,
/// MM-BR-760), and the checked drafts go to the document's bulk confirm API.
/// </summary>
public class MmReviewScreenTests : BunitContext
{
    private readonly FakeMmApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public MmReviewScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddSingleton<IQuroConfirm>(new FakeConfirm());
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(http => http.BaseAddress = new Uri("http://api.test"));
        Services.AddHttpClient<GoodsReceiptApiClient>(http => http.BaseAddress = new Uri("http://api.test"))
            .ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<SupplierInvoiceApiClient>(http => http.BaseAddress = new Uri("http://api.test"))
            .ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "CORE-120-UT-10"), Trait("Rule", "BC-BR-604")]
    public void GoodsReceiptReview_ShowsTheDrafts_AndASaveSendsTheHeaderFieldsWithTheLinesAsRead()
    {
        _api.Receipts.Add(Receipt(1, "GR2612000001", "DR"));
        _api.Receipts.Add(Receipt(2, "GR2612000002", "CF"));
        SignIn();
        var page = Render<GoodsReceiptReview>();
        var grid = page.DataGrid<GoodsReceiptReviewRow, GoodsReceiptReview>("goods-receipt-review-grid");
        page.WaitForAssertion(() => grid.Column("DocNo").Should().Equal("GR2612000001"));
        grid.Column(QuroReviewGrid<GoodsReceiptReviewRow, GoodsReceiptLine>.StatusField).Should().Equal("임시");
        var lines = page.DataGrid<GoodsReceiptLine, GoodsReceiptReview>("goods-receipt-review-line-grid");
        page.WaitForAssertion(() => lines.Column("ItemCd").Should().Equal("DEMO-RESIN-LOT"));
        lines.IsReadOnly(0, "GrQty").Should().BeTrue();

        grid.Edit(0, "RefNo", "dn-7781").Should().BeTrue();
        grid.Edit(0, "Remarks", "Checked with the driver").Should().BeTrue();
        page.Find("[data-testid=goods-receipt-review-toolbar-save]").Click();

        page.WaitForAssertion(() => _api.ReceiptUpdates.Should().ContainSingle());
        var (id, saved) = _api.ReceiptUpdates[0];
        id.Should().Be(1);
        saved.RefNo.Should().Be("dn-7781");
        saved.Remarks.Should().Be("Checked with the driver");
        saved.GrDt.Should().BeNull();
        saved.Lines.Should().ContainSingle().Which.Should().Match<SaveGoodsReceiptLineRequest>(l => l.Id == 10 && l.GrQty == 5m && l.LocationId == 3);
    }

    [Fact, Trait("Id", "CORE-120-UT-11"), Trait("Rule", "BC-BR-606")]
    public void SupplierInvoiceReview_SavesTheDueDate_AndConfirmsTheCheckedDraftsThroughTheInvoiceApi()
    {
        _api.Invoices.Add(Invoice(5, "AP2612000005"));
        _api.Invoices.Add(Invoice(6, "AP2612000006"));
        SignIn();
        var page = Render<SupplierInvoiceReview>();
        var grid = page.DataGrid<SupplierInvoiceReviewRow, SupplierInvoiceReview>("supplier-invoice-review-grid");
        page.WaitForAssertion(() => grid.Column("DocNo").Should().Equal("AP2612000005", "AP2612000006"));
        page.WaitForAssertion(() => page.DataGrid<SupplierInvoiceLine, SupplierInvoiceReview>("supplier-invoice-review-line-grid")
            .Column("GrNo").Should().Equal("GR2612000001"));

        grid.Edit(0, "DueDt", "2027-01-31").Should().BeTrue();
        page.Find("[data-testid=supplier-invoice-review-toolbar-save]").Click();
        page.WaitForAssertion(() => _api.InvoiceUpdates.Should().ContainSingle());
        _api.InvoiceUpdates[0].Request.DueDt.Should().Be(new DateOnly(2027, 1, 31));
        _api.InvoiceUpdates[0].Request.Lines.Should().ContainSingle().Which.Should().Be(new SaveSupplierInvoiceLineRequest(50, 10, 5m, 3.2m, 1, true));

        grid.Toggle(0, "Selected");
        grid.Toggle(1, "Selected");
        page.Find("[data-testid=supplier-invoice-review-toolbar-confirm]").Click();

        page.WaitForAssertion(() => _api.InvoiceConfirms.Should().ContainSingle());
        _api.InvoiceConfirms[0].Items!.Select(i => i.Id).Should().Equal(5, 6);
        page.WaitForAssertion(() => grid.Column(QuroReviewGrid<SupplierInvoiceReviewRow, SupplierInvoiceLine>.StatusField)
            .Should().Equal("확정", "확정"));
    }

    private void SignIn()
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse("token-admin", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", "admin", false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles("admin");
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
    }

    private static readonly DateTimeOffset Version = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static GoodsReceiptDto Receipt(long id, string grNo, string confirmStatus) => new(
        id, grNo, "OP", 4, "NORTH STAR SUPPLY", null, 1, null, null, "USD", 1m, 16m, 0m, 16m, 16m,
        [new GoodsReceiptLineDto(id * 10, 1, 9, "DEMO-RESIN-LOT", "Demo Resin (Lot)", "KG", 1, "WH01", null, "*", 5m, 3.2m, 16m, 1,
            "NT", 16m, 0m, true, null, null, null, null, null, 0m, 0m, LocationId: 3, LocationCode: "A-01")],
        Version, ConfirmStatus: confirmStatus);

    private static SupplierInvoiceDto Invoice(long id, string invoiceNo) => new(
        id, invoiceNo, "INV", "OP", 4, "NORTH STAR SUPPLY", $"NS-{id}", new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 31), null,
        "USD", 1m, false, null, 16m, 0m, 16m, 16m, 0m, 16m, null,
        [new SupplierInvoiceLineDto(id * 10, 1, 10, "GR2612000001", 1, 9, "DEMO-RESIN-LOT", "Demo Resin (Lot)", "KG", 5m, 3.2m, 5m,
            3.2m, 1, "NT", 16m, 0m, true, 0m)],
        Version, ConfirmStatus: "DR");

    /// <summary>Goods receipt and supplier invoice APIs over lists: list, read, change and bulk confirm (every draft succeeds).</summary>
    private sealed class FakeMmApi : HttpMessageHandler
    {
        public List<GoodsReceiptDto> Receipts { get; } = [];

        public List<SupplierInvoiceDto> Invoices { get; } = [];

        public List<(long Id, SaveGoodsReceiptRequest Request)> ReceiptUpdates { get; } = [];

        public List<(long Id, SaveSupplierInvoiceRequest Request)> InvoiceUpdates { get; } = [];

        public List<ConfirmDocumentsRequest> InvoiceConfirms { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            if (path.StartsWith(GoodsReceiptRoutes.Base, StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Get && path == GoodsReceiptRoutes.Base)
                {
                    return Json(Receipts.Select(r => new GoodsReceiptSummaryDto(
                        r.Id, r.GrNo, r.Status, r.GrDt, r.VendorId, r.VendorName, r.CurrencyCode, r.TotGrAmt, r.ConfirmStatus)).ToList());
                }
                var id = long.Parse(path[(GoodsReceiptRoutes.Base.Length + 1)..], CultureInfo.InvariantCulture);
                var index = Receipts.FindIndex(r => r.Id == id);
                if (request.Method == HttpMethod.Put)
                {
                    var save = (await request.Content!.ReadFromJsonAsync<SaveGoodsReceiptRequest>(cancellationToken))!;
                    ReceiptUpdates.Add((id, save));
                    Receipts[index] = Receipts[index] with { RefNo = save.RefNo, Remarks = save.Remarks, UpdatedAt = Receipts[index].UpdatedAt.AddMinutes(1) };
                }
                return Json(Receipts[index]);
            }
            if (request.Method == HttpMethod.Get && path == SupplierInvoiceRoutes.Base)
            {
                return Json(Invoices.Select(i => new SupplierInvoiceSummaryDto(i.Id, i.InvoiceNo, i.Type, i.Status, i.InvoiceDt, i.DueDt,
                    i.VendorId, i.VendorName, i.RefNo, i.CurrencyCode, i.TotAmt, i.BalAmt, i.ConfirmStatus)).ToList());
            }
            if (request.Method == HttpMethod.Post && path == $"{SupplierInvoiceRoutes.Base}/{DocumentConfirmRoutes.Confirm}")
            {
                var confirm = (await request.Content!.ReadFromJsonAsync<ConfirmDocumentsRequest>(cancellationToken))!;
                InvoiceConfirms.Add(confirm);
                foreach (var item in confirm.Items!)
                {
                    var i = Invoices.FindIndex(x => x.Id == item.Id);
                    Invoices[i] = Invoices[i] with { ConfirmStatus = "CF", UpdatedAt = Invoices[i].UpdatedAt.AddMinutes(1) };
                }
                return Json(new ConfirmDocumentsResponse([.. confirm.Items!.Select(i => new ConfirmDocumentResult(i.Id, true))]));
            }
            var invoiceId = long.Parse(path[(SupplierInvoiceRoutes.Base.Length + 1)..], CultureInfo.InvariantCulture);
            var at = Invoices.FindIndex(i => i.Id == invoiceId);
            if (request.Method == HttpMethod.Put)
            {
                var save = (await request.Content!.ReadFromJsonAsync<SaveSupplierInvoiceRequest>(cancellationToken))!;
                InvoiceUpdates.Add((invoiceId, save));
                Invoices[at] = Invoices[at] with { DueDt = save.DueDt ?? Invoices[at].DueDt, UpdatedAt = Invoices[at].UpdatedAt.AddMinutes(1) };
            }
            return Json(Invoices[at]);
        }

        private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }
}
