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
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Contracts.Sd.SalesInvoices;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Codes;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Pages.Sd.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.CreditApplications;
using QuroErp.Web.Sd.SalesInvoices;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>
/// Credit Memo apply (receipt) screen /sd/credit-memo-apply-receipt (SD-UC-031, TASK-SD-040) against a fake API. Invoice 901 has
/// 5 applied here (path C, CM0000008) and 7 applied from the invoice screen (path I); CM0000009 has 30 of credit left. The
/// history lists both paths.
/// </summary>
public class CreditMemoApplyReceiptScreenTests : BunitContext
{
    private const string Screen = "credit-memo-apply-receipt";
    private readonly FakeApplyApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public CreditMemoApplyReceiptScreenTests()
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
        Services.AddHttpClient<CreditApplicationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<SalesInvoiceApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<FieldPolicyApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<FieldPolicyCache>();
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "SD-UC-031-T01")]
    public void FromTheMenu_AsksForTheInvoiceFirst_AndShowsNoHistory()
    {
        var page = RenderAs("admin");

        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("먼저 송장을 찾으세요 (F3).");
        page.Find("[data-testid=credit-memo-apply-receipt-title] h1").TextContent.Should().Be("Credit Memo 적용 (입금)");
        page.Find("[data-testid=credit-memo-apply-receipt-history-empty]").TextContent.Should().Be("아직 적용한 Credit이 없습니다.");
        _api.Requests.Should().NotContain(r => r.RequestUri!.AbsolutePath == "/api/sd/credit-applications");
    }

    [Fact, Trait("Id", "SD-UC-031-T01"), Trait("Rule", "SD-BR-260"), Trait("Rule", "SD-BR-259")]
    public void PickedInvoice_ShowsBothPathsAmounts_AndReadsPathC()
    {
        var page = Pick();

        page.Find("[data-testid=credit-memo-apply-receipt-doc-no]").TextContent.Should().Be("DN0000001");
        (page.Field("credit-memo-apply-receipt-header-tot-dn-amt").Value, page.Field("credit-memo-apply-receipt-header-paid-amt").Value,
            page.Field("credit-memo-apply-receipt-header-total-amt").Value, page.Field("credit-memo-apply-receipt-header-other-path-amt").Value,
            page.Field("credit-memo-apply-receipt-header-bal-amt").Value)
            .Should().Be(("100.00", "20.00", "5.00", "7.00", "68.00"));
        Lines(page).Column("cmNo").Should().Equal("CM0000008", "CM0000009");
        _api.Requests.Should().Contain(r => r.RequestUri!.PathAndQuery == "/api/sd/sales-invoices/901/credit-applications?applyFlag=C");
    }

    [Fact, Trait("Id", "SD-UC-031-T02"), Trait("Rule", "SD-BR-260")]
    public void History_ListsBothPathsOfTheInvoice()
    {
        var page = Pick();

        page.WaitForAssertion(() => History(page).Rows.Should().HaveCount(2));
        _api.Requests.Should().Contain(r => r.RequestUri!.PathAndQuery == "/api/sd/credit-applications?salesInvoiceIds=901");
        History(page).Column("c2").Should().Equal("DN0000001", "DN0000001");
        History(page).Column("c3").Should().Equal("송장", "입금");
        History(page).Column("c6").Should().Equal("7.00", "5.00");
        page.FindAll("[data-testid=credit-memo-apply-receipt-history-empty]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-031-T01"), Trait("Rule", "SD-BR-253"), Trait("Rule", "SD-BR-260")]
    public async Task Save_UsesPathC_AndReadsTheHistoryAgain()
    {
        var page = Pick();
        page.WaitForAssertion(() => History(page).Rows.Should().HaveCount(2));
        (await Lines(page).EditAsync(1, "clsAmt", "12")).Should().BeTrue();

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        _api.Requests.Should().Contain(r => r.Method == HttpMethod.Put
            && r.RequestUri!.PathAndQuery == "/api/sd/sales-invoices/901/credit-applications?applyFlag=C");
        _api.Saved[0].Lines.Select(l => (l.Id, l.CreditMemoId, l.ClsAmt)).Should().Equal(((long?)9601L, 950L, 5m), ((long?)null, 951L, 12m));
        page.WaitForAssertion(() => _api.Requests.Count(r => r.RequestUri!.AbsolutePath == "/api/sd/credit-applications").Should().Be(2));
    }

    [Fact, Trait("Id", "SD-UC-031-T04"), Trait("Rule", "SD-BR-252")]
    public async Task ServerRefusal_IsShownWithItsMessage()
    {
        var page = Pick();
        (await Lines(page).EditAsync(1, "clsAmt", "99")).Should().BeTrue();
        _api.SaveProblem = """{"status":422,"code":"SD-E-252","args":["CM0000009","99","30","68"]}""";

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=credit-memo-apply-receipt-message]").TextContent.Should().Contain("CM0000009"));
    }

    [Fact, Trait("Id", "SD-UC-031-T02")]
    public void HistoryRefusal_IsShownUnderTheFrame()
    {
        _api.HistoryProblem = """{"status":422,"code":"Common-E-005","args":["salesInvoiceIds"]}""";

        var page = Pick();

        page.WaitForAssertion(() => page.Find("[data-testid=credit-memo-apply-receipt-history-message]").TextContent
            .Should().Contain("salesInvoiceIds"));
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_LooksOnly()
    {
        var page = Pick("user");

        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
        page.Field("credit-memo-apply-receipt-header-cls-dt").IsReadOnly.Should().BeTrue();
        page.WaitForAssertion(() => History(page).Rows.Should().HaveCount(2));
    }

    [Fact, Trait("Id", "SD-UC-031-T01")]
    public void Labels_AreTheEnglishResources_InEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = Pick();

        page.Find("[data-testid=credit-memo-apply-receipt-title] h1").TextContent.Should().Be("Credit Memo Apply (Receipt)");
        Lines(page).Headers.Select(h => h.Title).Should()
            .Equal("Apply Date", "Credit Date", "Credit No", "Credit Amount", "Amount to Use", "Credit Balance");
        page.Find("[data-testid=credit-memo-apply-receipt-history-panel] h3").TextContent.Should().Be("Applied credit of the receipt invoices");
        page.WaitForAssertion(() => History(page).Headers.Select(h => h.Title).Should().Equal(
            "Apply Date", "Credit Date", "Invoice No", "Apply On", "Credit No", "Credit Amount", "Amount to Use", "Credit Balance"));
        History(page).Column("c3").Should().Equal("Invoice", "Receipt");
    }

    private IRenderedComponent<CreditMemoApplyReceipt> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<CreditMemoApplyReceipt>();
        page.WaitForElement("[data-testid=credit-memo-apply-receipt-header-dn-no]");
        return page;
    }

    // From the menu: the find dialog lists the invoices and the first one opens
    private IRenderedComponent<CreditMemoApplyReceipt> Pick(string role = "admin")
    {
        var page = RenderAs(role);
        page.Find("[data-testid=credit-memo-apply-receipt-toolbar-search]").Click();
        page.WaitForAssertion(() => page.LookupRows("credit-memo-apply-receipt-find").Should().NotBeEmpty());
        page.PickLookupRow<CreditApplicationHeader, CreditMemoApplyReceipt>("credit-memo-apply-receipt-find", 0);
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        return page;
    }

    private static DataGridPage<CreditApplicationLine> Lines(IRenderedComponent<CreditMemoApplyReceipt> page) =>
        page.DataGrid<CreditApplicationLine, CreditMemoApplyReceipt>("credit-memo-apply-receipt-line");

    private static DataGridPage<CreditApplicationHistoryDto> History(IRenderedComponent<CreditMemoApplyReceipt> page) =>
        page.DataGrid<CreditApplicationHistoryDto, CreditMemoApplyReceipt>("credit-memo-apply-receipt-history");

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<CreditMemoApplyReceipt> page, string action) =>
        page.Find($"[data-testid={Screen}-toolbar-{action}], [data-testid={Screen}-line-{action}]");

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>Invoice search, credit applications and their history, localization, code and field policy API.</summary>
    private sealed class FakeApplyApi : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public List<SaveCreditApplicationRequest> Saved { get; } = [];

        /// <summary>The body of the next save's error; a save without one passes.</summary>
        public string? SaveProblem { get; set; }

        /// <summary>The body of every history read's error.</summary>
        public string? HistoryProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var path = request.RequestUri!.AbsolutePath;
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
                case "/api/sd/sales-invoices":
                    return Json(new List<SalesInvoiceSummaryDto>
                    {
                        new(901, "DN0000001", "PA", "SHIP_THEN_BILL", new DateOnly(2026, 11, 5), 801, "ACME", "USD", 100m, 68m),
                    });
                case "/api/sd/sales-invoices/901/credit-applications" when request.Method == HttpMethod.Put:
                    Saved.Add((await request.Content!.ReadFromJsonAsync<SaveCreditApplicationRequest>(cancellationToken))!);
                    if (SaveProblem is { } problem)
                    {
                        SaveProblem = null;
                        return Problem(problem);
                    }
                    return Json(Application());
                case "/api/sd/sales-invoices/901/credit-applications":
                    return Json(Application());
                case "/api/sd/credit-applications":
                    return HistoryProblem is { } historyProblem ? Problem(historyProblem) : Json(History());
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        // Path C: CM0000008 is on it with 5 of 20; CM0000009 has 30 left. Path I took 7 more, so 12 of every path (SD-BR-259)
        private static CreditApplicationDto Application() => new(
            901, "DN0000001", "PA", 801, "ACME", "USD", "C", 100m, 20m, 12m, 5m, 68m, new DateOnly(2026, 12, 1),
            [
                new AvailableCreditMemoDto(950, "CM0000008", new DateOnly(2026, 11, 10), 20m, 8m),
                new AvailableCreditMemoDto(951, "CM0000009", new DateOnly(2026, 11, 20), 30m, 30m),
            ],
            [new CreditApplicationLineDto(9601, 950, "CM0000008", new DateOnly(2026, 11, 10), new DateOnly(2026, 12, 1), 20m, 13m, 5m, 8m, 0m)],
            AuditTimes.Updated, 38m);

        private static List<CreditApplicationHistoryDto> History() =>
        [
            new(9500, 901, "DN0000001", "I", new DateOnly(2026, 11, 28), 950, "CM0000008", new DateOnly(2026, 11, 10), 20m, 7m, 13m),
            new(9601, 901, "DN0000001", "C", new DateOnly(2026, 12, 1), 950, "CM0000008", new DateOnly(2026, 11, 10), 13m, 5m, 8m),
        ];

        private static HttpResponseMessage Problem(string body)
        {
            var status = body.Contains("409", StringComparison.Ordinal) ? HttpStatusCode.Conflict : HttpStatusCode.UnprocessableEntity;
            return new HttpResponseMessage(status) { Content = new StringContent(body, null, "application/problem+json") };
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
