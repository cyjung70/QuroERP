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

/// <summary>Customer transaction screen /sd/report-customer-transactions (SD-UC-040, TASK-SD-049) against a fake API.</summary>
public class CustomerTransactionScreenTests : BunitContext
{
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string Today = Iso(TodayDate);
    private static readonly string Start = Iso(TodayDate.AddDays(-120));

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public CustomerTransactionScreenTests()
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
        Services.AddHttpClient<CustomerTransactionApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CustomerApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-808"), Trait("Id", "SD-UC-040-T01"), Trait("Rule", "SD-BR-808")]
    public void OpenedForACustomer_ShowsItLocked_AndItsDocumentsOfTheLast120Days_ByDate()
    {
        var page = RenderAs("admin", customerId: 801);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));
        page.Field("report-customer-transactions-search-cname").Value.Should().Be("ACME");
        page.Find("[data-testid=report-customer-transactions-search-from-dt]").GetAttribute("value").Should().Be(Start);
        page.Find("[data-testid=report-customer-transactions-search-to-dt]").GetAttribute("value").Should().Be(Today);
        _api.Queries.Should().Equal($"/api/sd/reports/customer-transactions?customerId=801&from={Start}&to={Today}");
        Grid(page).Column("transNo").Should().Equal("SO2611000001", "DN000001", "DN000002", "DN000003", "CR2611000001");
        Grid(page).Column("typeName").Should().Equal("수주", "송장", "송장", "Credit Memo", "입금");
        Grid(page).Text(0, "soAmt").Should().Be("1,000.00");
        Grid(page).Text(2, "invoiceAmt").Should().Be("0.00");
        Grid(page).Text(3, "invoiceAmt").Should().Be("-100.00");
        Grid(page).Text(3, "balAmt").Should().Be("-40.00");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "거래일", "거래 번호", "거래 유형", "통화", "수주", "송장", "입금", "잔액", "적용 Credit", "할인", "열기");
    }

    [Fact, Trait("Id", "SD-UT-808"), Trait("Id", "SD-UC-040-T02"), Trait("Rule", "SD-BR-808")]
    public void AReceiptRow_ShowsItsAmount_AppliedCredit_AndDiscount()
    {
        var page = RenderAs("admin", customerId: 801);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));
        Grid(page).Text(4, "paymentAmt").Should().Be("300.00");
        Grid(page).Text(4, "applyCreditAmt").Should().Be("60.00");
        Grid(page).Text(4, "dcAmt").Should().Be("20.00");
    }

    [Fact, Trait("Id", "SD-UT-808"), Trait("Id", "SD-UC-040-T03"), Trait("Rule", "SD-BR-808")]
    public void APickedCustomer_AndThePeriod_AreSent()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-customer-transactions-search-customer-lookup]").Click();
        page.WaitForAssertion(() => page.LookupRows("report-customer-transactions-search-customer-dialog").Should().NotBeEmpty());
        page.PickLookupRow<CustomerDto, CustomerTransactionReport>("report-customer-transactions-search-customer-dialog", 0);
        page.Find("[data-testid=report-customer-transactions-search-from-dt]").Change("2026-11-05");
        page.Find("[data-testid=report-customer-transactions-search-to-dt]").Change("2026-11-20");

        Search(page);

        page.WaitForAssertion(() => _api.Queries.Should().Equal("/api/sd/reports/customer-transactions?customerId=801&from=2026-11-05&to=2026-11-20"));
        page.Field("report-customer-transactions-search-cname").Value.Should().Be("ACME");
    }

    [Fact, Trait("Id", "SD-UT-808")]
    public void WithoutACustomer_TheSearchAsksForIt_WithoutCallingTheApi()
    {
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => page.Find("[data-testid=report-customer-transactions-message]").TextContent.Should().Contain("고객"));
        _api.Queries.Should().BeEmpty();
    }

    [Theory, Trait("Id", "SD-UT-808"), Trait("Rule", "SD-BR-808")]
    [InlineData(0, "/sd/sales-order/SO2611000001")]
    [InlineData(1, "/sd/sales-invoice/DN000001")]
    [InlineData(3, "/sd/credit-memo/DN000003")]
    [InlineData(4, "/sd/ar-receipt/CR2611000001")]
    public void OpeningARow_OpensItsDocumentScreen(int row, string path)
    {
        var page = RenderAs("admin", customerId: 801);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));

        Grid(page).Click(row, QuroMultiGrid<CustomerTransactionRow>.OpenField);

        new Uri(Services.GetRequiredService<NavigationManager>().Uri).AbsolutePath.Should().Be(path);
    }

    [Fact, Trait("Id", "SD-UT-808")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin", customerId: 801);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));

        page.Find("[data-testid=report-customer-transactions-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/customer-transactions.pdf?customerId=801&from={Start}&to={Today}"));
        page.FindAll("[data-testid=report-customer-transactions-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin", customerId: 801);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(
            ["Trans Date", "Trans No", "Trans Type", "Sales Order", "Invoice", "Payment", "Balance", "Apply Credit", "Discount", "Open"]);
        Grid(page).Column("typeName").Should().Equal("Sales Order", "Invoice", "Invoice", "Credit Memo", "Payment");
        page.Markup.Should().Contain("Customer Transactions").And.Contain("Customer");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin", customerId: 801);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-customer-transactions(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void Search(IRenderedComponent<CustomerTransactionReport> page) =>
        page.Find("[data-testid=report-customer-transactions-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<CustomerTransactionReport> RenderAs(string role, long? customerId = null)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        if (customerId is { } id)
        {
            Services.GetRequiredService<NavigationManager>()
                .NavigateTo("/sd/report-customer-transactions?customerId=" + id.ToString(CultureInfo.InvariantCulture));
        }
        var page = Render<CustomerTransactionReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-customer-transactions-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<CustomerTransactionRow> Grid(IRenderedComponent<CustomerTransactionReport> page) =>
        page.DataGrid<CustomerTransactionRow, CustomerTransactionReport>("report-customer-transactions-grid");

    /// <summary>Customer ACME (801) with one document of each type and a void invoice; USD 2 decimals, KRW 0.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly CustomerDto Acme = new(
            Id: 801, CName: "ACME", ShipName: "ACME DOCK", Contact: "Kim", Contact2: null, Phone1: "555-0100", Phone2: null, Phone3: null,
            FaxNo: null, Email: null, Rep: "KIM", PriceLevel: "ACME", FreightCharge: "N", BalAmt: 70.5m, Remarks: null, Memo2: null,
            Memo3: null, Terms: "NET_30", ValidFlag: "Y", Addr1: "1 Main St", Addr2: null, City: "Springfield", State: "CA",
            Country: "USA", ZipCode: "90001", ShipAddr1: "1 Main St", ShipAddr2: null, ShipCity: "Springfield", ShipState: "CA",
            ShipCountry: "USA", ShipZipCode: "90001", ShipPhone: null, ShipFax: null, CreditLimit: 1000m, DcStatus: "A",
            StartDt: new DateOnly(2026, 1, 5), BillingFlow: "SHIP_THEN_BILL", CurrencyCode: "USD", TaxCodeId: 1,
            TaxCode: "ST10", TaxPartyType: null, BusinessRegNo: null, CeoName: null, BusinessType: null, BusinessItem: null,
            CreatedAt: AuditTimes.Created, CreatedBy: "setup", UpdatedAt: AuditTimes.Updated, UpdatedBy: "kim");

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
            if (path == "/api/sd/customers")
            {
                return Task.FromResult(Json(new CustomerListDto([Acme], 1)));
            }
            if (path == "/api/sd/customers/801")
            {
                return Task.FromResult(Json(Acme));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + CustomerTransactionRoutes.Base)
            {
                Queries.Add(uri.PathAndQuery);
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                var from = DateOnly.Parse(query["from"]!, CultureInfo.InvariantCulture);
                var to = DateOnly.Parse(query["to"]!, CultureInfo.InvariantCulture);
                return Task.FromResult(Json(new CustomerTransactionReportDto(801, "ACME", from, to,
                [
                    new("SO", 1, "SO2611000001", from, "USD", 1000m, null, null, null, null, null),
                    new("IV", 2, "DN000001", from.AddDays(3), "USD", null, 1000m, null, 640m, null, null),
                    new("IV", 3, "DN000002", from.AddDays(4), "USD", null, 0m, null, 0m, null, null),
                    new("CM", 4, "DN000003", to.AddDays(-1), "USD", null, -100m, null, -40m, null, null),
                    new("CR", 5, "CR2611000001", to, "USD", null, null, 300m, null, 60m, 20m),
                ])));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
