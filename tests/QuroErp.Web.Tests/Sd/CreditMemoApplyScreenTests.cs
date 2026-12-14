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
/// Credit Memo apply screen /sd/credit-memo-apply (SD-UC-030, TASK-SD-038) opened from the menu against a fake API. Invoice 901
/// has one saved line of 5 from CM0000008 and the customer's CM0000009 has 30 of credit left.
/// </summary>
public class CreditMemoApplyScreenTests : BunitContext
{
    private const string Screen = "credit-memo-apply";
    private readonly FakeApplyApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public CreditMemoApplyScreenTests()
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

    [Fact, Trait("Id", "SD-UC-030-T01")]
    public void FromTheMenu_AsksForTheInvoiceFirst_AndSaveNamesIt()
    {
        var page = RenderAs("admin");

        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("먼저 송장을 찾으세요 (F3).");
        page.Field("credit-memo-apply-header-dn-no").IsReadOnly.Should().BeTrue("the invoice is picked with the find dialog");
        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=credit-memo-apply-message]").TextContent.Should().Contain("송장 번호"));
        _api.Saved.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-030-T01"), Trait("Rule", "SD-BR-259"), Trait("Rule", "SD-BR-254")]
    public void PickedInvoice_ShowsItsAmounts_TheSavedLine_AndTheCreditMemosNotOnIt()
    {
        var page = Pick();

        page.Find("[data-testid=credit-memo-apply-doc-no]").TextContent.Should().Be("DN0000001");
        page.Find("[data-testid=credit-memo-apply-status-chip]").TextContent.Should().Contain("부분 입금");
        (page.Field("credit-memo-apply-header-tot-dn-amt").Value, page.Field("credit-memo-apply-header-paid-amt").Value,
            page.Field("credit-memo-apply-header-total-amt").Value, page.Field("credit-memo-apply-header-bal-amt").Value)
            .Should().Be(("100.00", "20.00", "5.00", "75.00"));
        page.Field("credit-memo-apply-header-cls-dt").Value.Should().NotBeNullOrEmpty("new lines are dated today by default");
        Lines(page).Column("cmNo").Should().Equal("CM0000008", "CM0000009");
        Lines(page).Column("applyDt").Should().HaveCount(2);
        _api.Requests.Should().Contain(r => r.RequestUri!.PathAndQuery == "/api/sd/sales-invoices/901/credit-applications?applyFlag=I");
    }

    [Fact, Trait("Id", "SD-UC-030-T01"), Trait("Rule", "SD-BR-258"), Trait("Rule", "SD-BR-256")]
    public async Task AmountToUse_ShowsTheCreditLeft_AndTheBalanceAfter()
    {
        var page = Pick();

        (await Lines(page).EditAsync(1, "clsAmt", "12")).Should().BeTrue();

        Lines(page).Column("remainingAmt").Should().Equal("15.00", "18.00");
        page.Find("[data-testid=credit-memo-apply-totals-total-amt]").TextContent.Should().Contain("17.00");
        page.Find("[data-testid=credit-memo-apply-totals-bal-amt]").TextContent.Should().Contain("63.00");
    }

    [Fact, Trait("Id", "SD-UC-030-T04"), Trait("Rule", "SD-BR-255")]
    public async Task SavedLine_CannotChange_ButCanBeMarkedForDelete()
    {
        var page = Pick();
        var frame = Frame(page);

        (await Lines(page).EditAsync(0, "clsAmt", "1")).Should().BeFalse("a saved line is deleted and applied again instead");
        frame.Lines.MoveTo(Lines(page).KeyOf(0));
        page.Render();
        Button(page, "mark-delete").HasAttribute("disabled").Should().BeFalse();
        frame.Lines.MoveTo(Lines(page).KeyOf(1));
        page.Render();
        Button(page, "mark-delete").HasAttribute("disabled").Should().BeTrue("a Credit Memo that is not applied has nothing to delete");
        Button(page, "add-row").HasAttribute("disabled").Should().BeTrue("lines come from the customer's Credit Memos");
    }

    [Fact, Trait("Id", "SD-UC-030-T04"), Trait("Rule", "SD-BR-253"), Trait("Rule", "SD-BR-255")]
    public async Task Save_SendsTheSavedLinesKept_AndTheNewAmounts_WithTheDate()
    {
        var page = Pick();
        (await Lines(page).EditAsync(1, "clsAmt", "12")).Should().BeTrue();
        page.Field("credit-memo-apply-header-cls-dt").Change("2026-12-05");

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        var request = _api.Saved[0];
        (request.ClsDt, request.UpdatedAt).Should().Be((new DateOnly(2026, 12, 5), (DateTimeOffset?)AuditTimes.Updated));
        request.Lines.Select(l => (l.Id, l.CreditMemoId, l.ClsAmt)).Should().Equal(((long?)9601L, 950L, 5m), ((long?)null, 951L, 12m));
    }

    [Fact, Trait("Id", "SD-UC-030-T04"), Trait("Rule", "SD-BR-253")]
    public void Save_LeavesOutTheSavedLineMarkedForDelete()
    {
        var page = Pick();
        var frame = Frame(page);
        frame.Lines.MoveTo(Lines(page).KeyOf(0));
        page.Render();
        Button(page, "mark-delete").Click();
        page.Find("[data-testid=credit-memo-apply-totals-bal-amt]").TextContent.Should().Contain("80.00");

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        _api.Saved[0].Lines.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-030-T03"), Trait("Rule", "SD-BR-252")]
    public async Task ServerRefusal_IsShownWithItsMessage()
    {
        var page = Pick();
        (await Lines(page).EditAsync(1, "clsAmt", "99")).Should().BeTrue();
        _api.SaveProblem = """{"status":422,"code":"SD-E-252","args":["CM0000009","99","30","75"]}""";

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=credit-memo-apply-message]").TextContent.Should().Contain("CM0000009"));
    }

    [Fact, Trait("Id", "SD-UC-030-T01")]
    public async Task SaveAfterSomeoneElseSaved_Shows409Message()
    {
        var page = Pick();
        (await Lines(page).EditAsync(1, "clsAmt", "1")).Should().BeTrue();
        _api.SaveProblem = """{"status":409,"code":"Common-E-004"}""";

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=credit-memo-apply-message]").TextContent
            .Should().Be("다른 사용자가 먼저 수정했습니다. 다시 조회한 뒤 저장하세요."));
    }

    [Fact, Trait("Id", "SD-UC-030-T02"), Trait("Rule", "SD-BR-251")]
    public void VoidInvoice_IsNotOffered()
    {
        _api.InvoiceStatus = "VO";
        var page = RenderAs("admin");

        page.Find("[data-testid=credit-memo-apply-toolbar-search]").Click();

        page.WaitForAssertion(() => _api.Requests.Should().Contain(r => r.RequestUri!.AbsolutePath == "/api/sd/sales-invoices"));
        page.LookupRows("credit-memo-apply-find").Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_LooksOnly()
    {
        var page = Pick("user");

        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
        page.Field("credit-memo-apply-header-cls-dt").IsReadOnly.Should().BeTrue();
    }

    [Fact, Trait("Id", "SD-UC-030-T01")]
    public void Labels_AreTheEnglishResources_InEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = Pick();

        page.Find("[data-testid=credit-memo-apply-title] h1").TextContent.Should().Be("Credit Memo Apply");
        Lines(page).Headers.Select(h => h.Title).Should()
            .Equal("Apply Date", "Credit Date", "Credit No", "Credit Amount", "Amount to Use", "Credit Balance");
        page.Find("[data-testid=credit-memo-apply-totals-bal-amt]").TextContent.Should().Contain("Balance after apply");
    }

    private IRenderedComponent<CreditMemoApply> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<CreditMemoApply>();
        page.WaitForElement("[data-testid=credit-memo-apply-header-dn-no]");
        return page;
    }

    // From the menu: the find dialog lists the invoices and the first one opens
    private IRenderedComponent<CreditMemoApply> Pick(string role = "admin")
    {
        var page = RenderAs(role);
        page.Find("[data-testid=credit-memo-apply-toolbar-search]").Click();
        page.WaitForAssertion(() => page.LookupRows("credit-memo-apply-find").Should().NotBeEmpty());
        page.PickLookupRow<CreditApplicationHeader, CreditMemoApply>("credit-memo-apply-find", 0);
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        return page;
    }

    private static DataGridPage<CreditApplicationLine> Lines(IRenderedComponent<CreditMemoApply> page) =>
        page.DataGrid<CreditApplicationLine, CreditMemoApply>("credit-memo-apply-line");

    private static QuroHeaderDetail<CreditApplicationHeader, CreditApplicationLine> Frame(IRenderedComponent<CreditMemoApply> page) =>
        page.FindComponent<QuroHeaderDetail<CreditApplicationHeader, CreditApplicationLine>>().Instance;

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<CreditMemoApply> page, string action) =>
        page.Find($"[data-testid={Screen}-toolbar-{action}], [data-testid={Screen}-line-{action}]");

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>Invoice search, credit applications, localization, code and field policy API.</summary>
    private sealed class FakeApplyApi : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public List<SaveCreditApplicationRequest> Saved { get; } = [];

        public string InvoiceStatus { get; set; } = "PA";

        /// <summary>The body of the next save's error; a save without one passes.</summary>
        public string? SaveProblem { get; set; }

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
                        new(901, "DN0000001", InvoiceStatus, "SHIP_THEN_BILL", new DateOnly(2026, 11, 5), 801, "ACME", "USD", 100m, 75m),
                    });
                case "/api/sd/sales-invoices/901/credit-applications" when request.Method == HttpMethod.Put:
                    Saved.Add((await request.Content!.ReadFromJsonAsync<SaveCreditApplicationRequest>(cancellationToken))!);
                    if (SaveProblem is { } problem)
                    {
                        SaveProblem = null;
                        var status = problem.Contains("409", StringComparison.Ordinal) ? HttpStatusCode.Conflict : HttpStatusCode.UnprocessableEntity;
                        return new HttpResponseMessage(status) { Content = new StringContent(problem, null, "application/problem+json") };
                    }
                    return Json(Application());
                case "/api/sd/sales-invoices/901/credit-applications":
                    return Json(Application());
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        // CM0000008 is on the application with 5 of 20; CM0000009 has 30 left. Both are listed as available (SD-BR-259)
        private CreditApplicationDto Application() => new(
            901, "DN0000001", InvoiceStatus, 801, "ACME", "USD", "I", 100m, 20m, 5m, 5m, 75m, new DateOnly(2026, 12, 1),
            [
                new AvailableCreditMemoDto(950, "CM0000008", new DateOnly(2026, 11, 10), 20m, 15m),
                new AvailableCreditMemoDto(951, "CM0000009", new DateOnly(2026, 11, 20), 30m, 30m),
            ],
            [new CreditApplicationLineDto(9601, 950, "CM0000008", new DateOnly(2026, 11, 10), new DateOnly(2026, 12, 1), 20m, 20m, 5m, 15m, 0m)],
            AuditTimes.Updated, 45m);

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
