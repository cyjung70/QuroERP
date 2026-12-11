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
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Pages.Sd.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.Customers;
using QuroErp.Web.Sd.Reports;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>Open balance screen /sd/report-open-balance (SD-UC-041, TASK-SD-050) against a fake API.</summary>
public class OpenBalanceScreenTests : BunitContext
{
    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public OpenBalanceScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddSingleton<IQuroConfirm>(new FakeConfirm());
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(Configure);
        Services.AddHttpClient<OpenBalanceApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CustomerApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-809"), Trait("Id", "SD-UT-821"), Trait("Id", "SD-UC-041-T02"), Trait("Rule", "SD-BR-809")]
    public void TheChosenCustomer_ShowsItsDocuments_ThenTheCurrencyTotalsAndTheBaseTotal()
    {
        var page = RenderAs("admin");
        ChooseCustomer(page);
        page.Field("report-open-balance-search-customer").Value.Should().Be("ALPHA TRADING");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));
        _api.Queries.Should().Equal("/api/sd/reports/open-balance?customerId=10");
        Grid(page).Column("dnNo").Should().Equal("DN0000003", "DN0000001", "CM2611000001", "KRW 합계", "USD 합계", "기준 통화 합계 (USD)");
        Grid(page).Column("typeName").Should().Equal("송장", "송장", "Credit Memo", "", "", "");
        Grid(page).Text(1, "payAmt").Should().Be("150.00");
        Grid(page).Text(1, "dcAmt").Should().Be("10.00");
        Grid(page).Text(2, "balAmt").Should().Be("-20.00");
        Grid(page).Text(5, "balAmt").Should().Be("1,319.00");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "통화", "유형", "송장일", "송장 번호", "송장 금액", "입금", "잔액", "할인", "적용 Credit");
    }

    [Fact, Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public void TheCurrency_IsSent()
    {
        var page = RenderAs("admin");
        ChooseCustomer(page);
        page.Find("[data-testid=report-open-balance-search-currency-code]").Change("USD");

        Search(page);

        page.WaitForAssertion(() => _api.Queries.Should().Equal("/api/sd/reports/open-balance?customerId=10&currencyCode=USD"));
    }

    [Fact, Trait("Id", "SD-UT-809"), Trait("Rule", "SD-BR-809")]
    public void WithoutACustomer_TheSearchAsksForIt_WithoutCallingTheApi()
    {
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => page.Find("[data-testid=report-open-balance-message]").TextContent.Should().Contain("고객"));
        _api.Queries.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-809"), Trait("Rule", "SD-BR-809")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-open-balance-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-open-balance-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        ChooseCustomer(page);
        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));
        page.Find("[data-testid=report-open-balance-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal("/api/sd/reports/open-balance.pdf?customerId=10"));
        page.FindAll("[data-testid=report-open-balance-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");
        ChooseCustomer(page);

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "Invoice Date", "Invoice No", "Invoice", "Payment", "Balance", "Discount", "Apply Credit");
        Grid(page).Column("dnNo").Should().Contain("Total in base currency (USD)");
        page.Markup.Should().Contain("Open Balance").And.Contain("Customer");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-open-balance-search-customer-find]").Click();
        page.WaitForAssertion(() => page.LookupRows("report-open-balance-search-customer-lookup").Should().NotBeEmpty());

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-open-balance(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void ChooseCustomer(IRenderedComponent<OpenBalanceReport> page)
    {
        page.Find("[data-testid=report-open-balance-search-customer-find]").Click();
        page.WaitForAssertion(() => page.LookupRows("report-open-balance-search-customer-lookup").Should().NotBeEmpty());
        page.PickLookupRow<CustomerDto, OpenBalanceReport>("report-open-balance-search-customer-lookup", 0);
        page.WaitForAssertion(() => page.Field("report-open-balance-search-customer").Value.Should().Be("ALPHA TRADING"));
    }

    private static void Search(IRenderedComponent<OpenBalanceReport> page) =>
        page.Find("[data-testid=report-open-balance-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    // TASK-SD-057: the customer center opens /sd/report-open-balance?customerId= (SD-BR-812)
    [Fact, Trait("Id", "SD-UT-812"), Trait("Rule", "SD-BR-812")]
    public void OpenedWithACustomerId_SearchesThatCustomer()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/sd/report-open-balance?customerId=10");

        var page = RenderAs("admin");

        page.WaitForAssertion(() => _api.Queries.Should().Equal("/api/sd/reports/open-balance?customerId=10"));
        page.Field("report-open-balance-search-customer").Value.Should().Be("ALPHA TRADING");
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(6));
    }

    private IRenderedComponent<OpenBalanceReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<OpenBalanceReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-open-balance-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<OpenBalanceRow> Grid(IRenderedComponent<OpenBalanceReport> page) =>
        page.DataGrid<OpenBalanceRow, OpenBalanceReport>("report-open-balance-grid");

    /// <summary>ALPHA TRADING (10) with a KRW invoice, a USD invoice and a USD Credit Memo; USD 2 decimals, KRW 0; base USD.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly CustomerDto Alpha = new(
            Id: 10, CName: "ALPHA TRADING", ShipName: null, Contact: null, Contact2: null, Phone1: null, Phone2: null, Phone3: null,
            FaxNo: null, Email: null, Rep: null, PriceLevel: null, FreightCharge: "N", BalAmt: 1_350_320m, Remarks: null, Memo2: null,
            Memo3: null, Terms: "NET_30", ValidFlag: "Y", Addr1: null, Addr2: null, City: null, State: null,
            Country: null, ZipCode: null, ShipAddr1: null, ShipAddr2: null, ShipCity: null, ShipState: null,
            ShipCountry: null, ShipZipCode: null, ShipPhone: null, ShipFax: null, CreditLimit: 0m, DcStatus: "A",
            StartDt: null, BillingFlow: "SHIP_THEN_BILL", CurrencyCode: "USD", TaxCodeId: null,
            TaxCode: null, TaxPartyType: null, BusinessRegNo: null, CeoName: null, BusinessType: null, BusinessItem: null,
            CreatedAt: AuditTimes.Created, CreatedBy: "setup", UpdatedAt: AuditTimes.Updated, UpdatedBy: "kim");

        private static readonly OpenBalanceAmountsDto Invoice = new(500m, 150m, 10m, 0m, 340m);
        private static readonly OpenBalanceAmountsDto Memo = new(-20m, 0m, 0m, 0m, -20m);
        private static readonly OpenBalanceAmountsDto Krw = new(1_350_000m, 0m, 0m, 0m, 1_350_000m);

        public List<string> Queries { get; } = [];

        public List<string> Files { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Task.FromResult(Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US"), new CurrencyDto("KRW", "Korean Won", 0, "KR")], [], [])));
            }
            if (path == "/" + CustomerRoutes.Base + "/10")
            {
                return Task.FromResult(Json(Alpha));
            }
            if (path == "/" + CustomerRoutes.Base)
            {
                return Task.FromResult(Json(new CustomerListDto([Alpha], 1)));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + OpenBalanceRoutes.Report)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new OpenBalanceReportDto(10, "ALPHA TRADING", "USD",
                    [
                        new(3, "IV", "DN0000003", new DateOnly(2026, 11, 1), "KRW", Krw),
                        new(1, "IV", "DN0000001", new DateOnly(2026, 10, 2), "USD", Invoice),
                        new(2, "CM", "CM2611000001", new DateOnly(2026, 11, 15), "USD", Memo),
                    ],
                    [new("KRW", Krw), new("USD", new(480m, 150m, 10m, 0m, 320m))], new(1479m, 150m, 10m, 0m, 1319m))));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
