using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Contracts.Mm.ApPayments;
using QuroErp.Contracts.Mm.Vendors;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.ApPayments;
using QuroErp.Web.Mm.Vendors;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>AP payment screen /mm/ap-payment (MM-UC-020, TASK-MM-031) against a fake API. The company is KR (base KRW).</summary>
public class ApPaymentScreenTests : BunitContext
{
    private const string Screen = "ap-payment";
    private readonly FakeApPaymentApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public ApPaymentScreenTests()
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
        Services.AddHttpClient<ApPaymentApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<VendorApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<ExchangeRateApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        // Screens ask IScreenAccess, which reads the role from this test authorization (security.md "화면 쓰기 권한")
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "MM-UC-020-T01"), Trait("Rule", "MM-BR-952"), Trait("Rule", "MM-BR-961")]
    public void New_IsPaidTodayByWireTransfer_AndImportWaitsForTheVendor()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=ap-payment-doc-no]").TextContent.Should().Be("새 문서");
        Frame(page).Header.PayMethod.Should().Be("WIRE_TRANSFER");
        Frame(page).Header.ClsDt.Should().Be(DateOnly.FromDateTime(DateTime.Today));
        page.Field("ap-payment-header-exchange-rate").Value.Should().Be("1");
        page.Field("ap-payment-header-pay-amt").Value.Should().Be("0");
        Enabled(page).Should().BeEquivalentTo("search", "new", "save");
        Button(page, "add-row").HasAttribute("disabled").Should().BeTrue("a line must pay an open invoice");
        Button(page, "import-invoices").HasAttribute("disabled").Should().BeTrue("the vendor comes first");
        Button(page, "open-invoice").HasAttribute("disabled").Should().BeTrue("there is no line");
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("거래처를 먼저 선택하세요.");
    }

    [Fact, Trait("Id", "MM-UC-020-T01"), Trait("Rule", "MM-BR-954"), Trait("Rule", "MM-BR-961")]
    public void ImportInvoices_PaysTheBalance_NegativeForADebitMemo_AndOffersOnlyInvoicesNotTaken()
    {
        var page = RenderAs("admin");
        PickVendor(page);
        page.WaitForAssertion(() => page.Field("ap-payment-header-exchange-rate").Value.Should().Be("1382.5"));
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("송장 불러오기로 줄을 넣으세요.");

        ImportInvoice(page, 0, 2);
        ImportInvoice(page, 0, 1);

        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        var lines = Frame(page).Lines;
        lines.RowKeys.Select(lines.GetItem).OrderBy(l => l.InvoiceNo).Select(l => (l.SupplierInvoiceId, l.Type, l.BalAmt, l.ClsAmt))
            .Should().Equal(((long?)811, "INV", (decimal?)59.40m, (decimal?)59.40m), ((long?)812, "DM", (decimal?)-10m, (decimal?)-10m));
        _api.OpenInvoiceQueries.Should().AllSatisfy(q => q.Should().Contain("vendorId=701").And.Contain("currencyCode=USD")
            .And.NotContain("excludePaymentId"));
        page.Field("ap-payment-header-currency-code").IsReadOnly.Should().BeTrue("lines fix the payment currency (MM-BR-964)");
        page.Find("[data-testid=ap-payment-header-vendor-lookup]").HasAttribute("disabled").Should().BeTrue();

        Button(page, "import-invoices").Click();
        page.WaitForAssertion(() => page.LookupRows("ap-payment-invoice-lookup").Should().BeEmpty("both invoices are on the payment"));
    }

    [Fact, Trait("Id", "MM-UT-957"), Trait("Rule", "MM-BR-957"), Trait("Rule", "MM-BR-958")]
    public async Task Totals_ShowTheLineSumAndTheUnappliedAmount_InDangerWhenNegative()
    {
        var page = RenderAs("admin");
        PickVendor(page);
        page.WaitForAssertion(() => page.Field("ap-payment-header-exchange-rate").Value.Should().Be("1382.5"));
        ImportInvoice(page, 0, 2);
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));

        page.WaitForAssertion(() => Totals(page, "total").TextContent.Should().Contain("59.40").And.Contain("USD"));
        Totals(page, "unapplied").TextContent.Should().Contain("-59.40");
        Totals(page, "unapplied").ClassList.Should().Contain("quro-totals-danger", "the lines pay more than the payment amount");
        Totals(page, "total").ClassList.Should().NotContain("quro-totals-danger");

        page.Field("ap-payment-header-pay-amt").Change("100");
        page.WaitForAssertion(() => Totals(page, "unapplied").TextContent.Should().Contain("40.60"));
        Totals(page, "unapplied").ClassList.Should().NotContain("quro-totals-danger");

        (await Lines(page).EditAsync(0, "clsAmt", "-5")).Should().BeTrue("a new line's amount can change");
        page.WaitForAssertion(() => Totals(page, "total").ClassList.Should().Contain("quro-totals-danger"));
        Totals(page, "unapplied").TextContent.Should().Contain("105.00");
    }

    [Fact, Trait("Id", "MM-UC-020-T01"), Trait("Rule", "MM-BR-951")]
    public void Save_PostsTheHeaderAndLines_AndShowsTheNumber()
    {
        var page = RenderAs("admin");
        PickVendor(page);
        page.WaitForAssertion(() => page.Field("ap-payment-header-exchange-rate").Value.Should().Be("1382.5"));
        ImportInvoice(page, 0, 2);
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));
        page.Field("ap-payment-header-pay-amt").Change("59.40");
        page.Field("ap-payment-header-ref-no").Change("tt-9");

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        var request = _api.Saved[0];
        (request.VendorId, request.PayMethod, request.CurrencyCode, request.ExchangeRate, request.RefNo, request.PayAmt, request.UpdatedAt)
            .Should().Be((701L, "WIRE_TRANSFER", "USD", (decimal?)1382.5m, "TT-9", 59.40m, (DateTimeOffset?)null));
        request.Lines.Select(l => (l.Id, l.SupplierInvoiceId, l.ClsAmt)).Should().Equal(((long?)null, 811L, 59.40m));
        page.WaitForAssertion(() => page.Find("[data-testid=ap-payment-doc-no]").TextContent.Should().Be("CP2611000001"));
        page.Field("ap-payment-header-vendor-name").IsReadOnly.Should().BeTrue("the vendor is locked once saved (MM-BR-966)");
    }

    [Fact, Trait("Id", "MM-UT-956"), Trait("Rule", "MM-BR-956"), Trait("Rule", "MM-BR-964"), Trait("Rule", "MM-BR-966")]
    public void OpenedByNumber_LocksTheVendorCurrencyAndSavedLines_ButTheLineCanBeDeleted()
    {
        var page = Open();
        var lines = Lines(page);

        _api.Searches.Should().ContainSingle().Which.Should().Contain("clsApNo=CP2611000001");
        page.Field("ap-payment-header-vendor-name").IsReadOnly.Should().BeTrue();
        page.Find("[data-testid=ap-payment-header-vendor-lookup]").HasAttribute("disabled").Should().BeTrue();
        page.Field("ap-payment-header-currency-code").IsReadOnly.Should().BeTrue("the payment has saved lines");
        page.Field("ap-payment-header-pay-amt").IsReadOnly.Should().BeFalse();
        page.Field("ap-payment-header-remarks").IsReadOnly.Should().BeFalse();
        Totals(page, "unapplied").TextContent.Should().Contain("40.60");
        lines.Edit(0, "clsAmt", "3").Should().BeFalse("a saved line is read-only");
        Enabled(page).Should().Contain(["save", "delete", "import-invoices"]);
        lines.Select(0);

        Button(page, "mark-delete").Click();
        Button(page, "import-invoices").Click();
        page.WaitForAssertion(() => page.LookupRows("ap-payment-invoice-lookup").Should().HaveCount(2));
        _api.OpenInvoiceQueries[^1].Should().Contain("excludePaymentId=901");
        page.Find("[data-testid=ap-payment-invoice-lookup-close]").Click();
        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        _api.Saved[0].Lines.Should().BeEmpty("the deleted saved line is left out");
        _api.Saved[0].UpdatedAt.Should().Be(AuditTimes.Updated);
    }

    [Fact, Trait("Id", "MM-UC-020-T01")]
    public void OpenedWithAnUnknownNumber_ShowsANewPayment_AndNoDataMessage()
    {
        var page = RenderAs("admin", "CP2611999999");

        page.WaitForAssertion(() => page.Find("[data-testid=ap-payment-message]").TextContent.Should().Be("조회된 내용이 없습니다."));
        page.Find("[data-testid=ap-payment-doc-no]").TextContent.Should().Be("새 문서");
        _api.Searches.Should().ContainSingle().Which.Should().Contain("clsApNo=CP2611999999");
    }

    [Fact, Trait("Id", "MM-UC-020-T01")]
    public void OpenInvoice_GoesToTheSupplierInvoiceOfTheCurrentLine()
    {
        var page = Open();

        Lines(page).Select(0);
        page.WaitForAssertion(() => Button(page, "open-invoice").HasAttribute("disabled").Should().BeFalse());
        Button(page, "open-invoice").Click();

        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/mm/supplier-invoice/VI2611000001");
    }

    [Fact, Trait("Id", "MM-UC-020-T01")]
    public void TheInvoiceNumber_IsALinkToItsInvoice_InItsPlace_ButNotOnADeletedLine()
    {
        var page = Open();
        var lines = Lines(page);

        page.WaitForAssertion(() => lines.Headers.Select(h => h.Field).Should()
            .Equal("seq", "dueDt", "invoiceNo", "invoiceDt", "invoiceRefNo", "type", "totAmt", "balAmt", "clsAmt"));
        lines.Href(0, "invoiceNo").Should().Be("/mm/supplier-invoice/VI2611000001");
        lines.Text(0, "invoiceNo").Should().Be("VI2611000001");
        lines.Href(0, "invoiceRefNo").Should().BeNull("only the invoice number is a link");

        // QuroGrid draws a line marked deleted without its link
        lines.Select(0);
        Button(page, "mark-delete").Click();
        page.WaitForAssertion(() => lines.Href(0, "invoiceNo").Should().BeNull());
        lines.Text(0, "invoiceNo").Should().Be("VI2611000001");
    }

    [Fact, Trait("Id", "MM-UC-020-T01")]
    public void FollowingTheInvoiceLink_WithChangesNotSaved_AsksFirst()
    {
        var page = Open();
        var navigation = Services.GetRequiredService<NavigationManager>();
        var href = Lines(page).Href(0, "invoiceNo")!;
        page.Field("ap-payment-header-remarks").Change("changed");
        var before = navigation.Uri;

        _confirm.Answer = false;
        navigation.NavigateTo(href);

        page.WaitForAssertion(() => _confirm.Questions.Should().ContainSingle());
        navigation.Uri.Should().Be(before, "the user kept the changes");

        _confirm.Answer = true;
        navigation.NavigateTo(href);

        page.WaitForAssertion(() => navigation.Uri.Should().EndWith("/mm/supplier-invoice/VI2611000001"));
        _confirm.Questions.Should().HaveCount(2);
    }

    [Fact, Trait("Id", "MM-UC-020-T01")]
    public void Find_SendsNumberVendorAndPeriod()
    {
        var page = RenderAs("admin");
        Button(page, "search").Click();
        page.WaitForAssertion(() => page.LookupRows("ap-payment-find").Should().ContainSingle());

        page.Find("[data-testid=ap-payment-find-keyword]").Change("cp2611");
        page.Find("[data-testid=ap-payment-find-vendor]").Change("acme");
        page.Find("[data-testid=ap-payment-find-from]").Change("2026-11-01");
        page.Find("[data-testid=ap-payment-find-to]").Change("2026-11-30");
        page.Find("form.quro-search").Submit();

        page.WaitForAssertion(() => _api.Searches[^1].Should().Contain("clsApNo=CP2611").And.Contain("vendorId=701")
            .And.Contain("fromDt=2026-11-01").And.Contain("toDt=2026-11-30"));
        page.LookupRows("ap-payment-find").Should().ContainSingle();
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_CanOnlyFind()
    {
        var page = RenderAs("user");

        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
        Button(page, "import-invoices").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=ap-payment-header-vendor-lookup]").HasAttribute("disabled").Should().BeTrue();
        page.Field("ap-payment-header-remarks").IsReadOnly.Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UC-020-T01")]
    public void Labels_AreTheEnglishResources_InEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = Open();

        page.Find("[data-testid=ap-payment-title] h1").TextContent.Should().Be("Pay Bills");
        Button(page, "import-invoices").TextContent.Should().Be("Import Invoices");
        Button(page, "open-invoice").TextContent.Should().Be("Open Invoice");
        Button(page, "delete").TextContent.Should().Contain("Delete Payment");
        Lines(page).Headers.Select(h => h.Title).Should().Contain(["Due Date", "Invoice No.", "Vendor Invoice No.", "Balance", "Payment"]);
        Totals(page, "unapplied").TextContent.Should().Contain("Unapplied Amount").And.Contain("40.60");
    }

    private IRenderedComponent<ApPayment> RenderAs(string role, string? clsApNo = null)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<ApPayment>(p => p.Add(x => x.ClsApNo, clsApNo));
        page.WaitForElement("[data-testid=ap-payment-header-vendor-name]");
        return page;
    }

    private IRenderedComponent<ApPayment> Open()
    {
        var page = RenderAs("admin", "CP2611000001");
        page.WaitForAssertion(() => page.Find("[data-testid=ap-payment-doc-no]").TextContent.Should().Be("CP2611000001"));
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));
        return page;
    }

    private static void PickVendor(IRenderedComponent<ApPayment> page)
    {
        page.Find("[data-testid=ap-payment-header-vendor-lookup]").Click();
        page.WaitForAssertion(() => page.LookupRows("ap-payment-vendor-lookup").Should().NotBeEmpty());
        page.PickLookupRow<VendorDto, ApPayment>("ap-payment-vendor-lookup", 0);
    }

    private static void ImportInvoice(IRenderedComponent<ApPayment> page, int row, int offered)
    {
        Button(page, "import-invoices").Click();
        page.WaitForAssertion(() => page.LookupRows("ap-payment-invoice-lookup").Should().HaveCount(offered));
        page.PickLookupRow<OpenSupplierInvoiceDto, ApPayment>("ap-payment-invoice-lookup", row);
    }

    private static AngleSharp.Dom.IElement Totals(IRenderedComponent<ApPayment> page, string part) =>
        page.Find($"[data-testid=ap-payment-totals-{part}]");

    private static DataGridPage<ApPaymentLine> Lines(IRenderedComponent<ApPayment> page) =>
        page.DataGrid<ApPaymentLine, ApPayment>("ap-payment-line");

    private static QuroHeaderDetail<ApPaymentHeader, ApPaymentLine> Frame(IRenderedComponent<ApPayment> page) =>
        page.FindComponent<QuroHeaderDetail<ApPaymentHeader, ApPaymentLine>>().Instance;

    private static readonly string[] LineCommands = ["add-row", "mark-delete", "restore-row", "import-invoices", "open-invoice"];

    // Row commands sit on the line panel (entry-frame.md 2), the rest on the command bar
    private static AngleSharp.Dom.IElement Button(IRenderedComponent<ApPayment> page, string action) =>
        page.Find($"[data-testid={Screen}-{(LineCommands.Contains(action) ? "line" : "toolbar")}-{action}]");

    private static IReadOnlyList<string> Enabled(IRenderedComponent<ApPayment> page) =>
        [.. page.FindAll("[role=toolbar] button:not([disabled])")
            .Select(b => b.GetAttribute("data-testid")!.Replace($"{Screen}-toolbar-", "").Replace($"{Screen}-line-", ""))];

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    // One line paying 59.40 USD of invoice VI2611000001 in full; the payment amount is 100
    private static ApPaymentDto Payment() => new(
        901, "CP2611000001", 701, "ACME", new DateOnly(2026, 11, 20), "WIRE_TRANSFER", "USD", 1390m, "TT-1", 100m, 59.4m, 40.6m, "Nov",
        [new ApPaymentLineDto(9901, 1, 801, "VI2611000001", "INV", new DateOnly(2026, 11, 5), new DateOnly(2026, 12, 5), "INV-77", 59.4m, 0m,
            59.4m, 0m)],
        AuditTimes.Updated, AuditTimes.Created, "setup", "kim");

    /// <summary>AP payment, vendor, rate, localization and code API.</summary>
    private sealed class FakeApPaymentApi : HttpMessageHandler
    {
        private static readonly VendorDto Acme = new(701, "ACME", "Kim", null, "555-0100", null, null, null, null, "NET_30", "Y", 0m,
            null, null, null, null, null, "USA", null, null, null, null, null, null, null,
            "ACME", "USD", 1, "VAT10", null, null, null, null, null, AuditTimes.Created, "setup", AuditTimes.Updated, "kim");

        private static readonly OpenSupplierInvoiceDto[] OpenInvoices =
        [
            new(811, "VI2611000011", "INV", new DateOnly(2026, 11, 6), new DateOnly(2026, 12, 6), "INV-81", "USD", 1390m, 59.4m, 59.4m),
            new(812, "VI2611000012", "DM", new DateOnly(2026, 11, 8), new DateOnly(2026, 11, 8), "RT-1", "USD", 1390m, -10m, -10m),
        ];

        public List<string> OpenInvoiceQueries { get; } = [];

        public List<string> Searches { get; } = [];

        public List<SaveApPaymentRequest> Saved { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            var payment = Payment();
            switch (path)
            {
                case "/" + LocalizationRoutes.Base:
                    return Json(new LocalizationDto("KR", "KRW", "ko", "Asia/Seoul", "VAT", "yyyy-MM-dd", "LINE", [],
                        [new CurrencyDto("KRW", "Won", 0, "KR"), new CurrencyDto("USD", "US Dollar", 2, "US")],
                        [new CountryDecimalDto("KR", "MM", 0), new CountryDecimalDto("US", "MM", 4)],
                        [new DecimalSettingDto("MM", 2, "HALF_UP")]));
                case "/" + CodeRoutes.Base + "/AP_PAYMENT_METHOD":
                    return Json(new List<CodeItemDto> { new("WIRE_TRANSFER", "Wire Transfer"), new("CHECK", "Check") });
                case "/" + VendorRoutes.Base:
                    return Json(new VendorListDto([Acme], 1));
                case "/api/mm/vendors/701":
                    return Json(Acme);
                case "/" + ExchangeRateRoutes.Base:
                    var day = DateOnly.Parse(query["from"]!, CultureInfo.InvariantCulture);
                    return Json(new List<ExchangeRateDto> { new(1, day, query["currencyCode"]!, 1382.5m, AuditTimes.Updated) });
                case "/api/mm/ap-payments/open-invoices":
                    OpenInvoiceQueries.Add(request.RequestUri.Query);
                    return Json(OpenInvoices.Where(i => query["currencyCode"] is not { } c || i.CurrencyCode == c).ToList());
                case "/" + ApPaymentRoutes.Base when request.Method == HttpMethod.Get:
                    Searches.Add(request.RequestUri.Query);
                    return Json(new List<ApPaymentSummaryDto>
                    {
                        new(payment.Id, payment.ClsApNo, payment.ClsDt, payment.VendorId, payment.VendorName, payment.PayMethod,
                            payment.CurrencyCode, payment.PayAmt, payment.TotalAmt),
                    });
                case "/" + ApPaymentRoutes.Base when request.Method == HttpMethod.Post:
                case "/api/mm/ap-payments/901" when request.Method == HttpMethod.Put:
                    Saved.Add((await request.Content!.ReadFromJsonAsync<SaveApPaymentRequest>(cancellationToken))!);
                    var saved = Saved[^1];
                    var lines = saved.Lines.Select((l, i) =>
                    {
                        var open = OpenInvoices.First(o => o.SupplierInvoiceId == l.SupplierInvoiceId);
                        return new ApPaymentLineDto(l.Id ?? 9800 + i, i + 1, l.SupplierInvoiceId, open.InvoiceNo, open.Type, open.InvoiceDt,
                            open.DueDt, open.RefNo, open.TotAmt, open.BalAmt - l.ClsAmt, l.ClsAmt, 0m);
                    }).ToList();
                    return Json(payment with
                    {
                        RefNo = saved.RefNo,
                        PayAmt = saved.PayAmt,
                        TotalAmt = lines.Sum(l => l.ClsAmt),
                        UnappliedAmt = saved.PayAmt - lines.Sum(l => l.ClsAmt),
                        Lines = lines,
                    });
                case "/api/mm/ap-payments/901":
                    return Json(payment);
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
