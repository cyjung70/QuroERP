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
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Contracts.Mm.Vendors;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Reports;
using QuroErp.Web.Mm.Vendors;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>Vendor transaction screen /mm/report-vendor-transactions (MM-UC-027, TASK-MM-039) against a fake API.</summary>
public class VendorTransactionScreenTests : BunitContext
{
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string Today = Iso(TodayDate);
    private static readonly string Start = Iso(TodayDate.AddDays(-120));

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public VendorTransactionScreenTests()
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
        Services.AddHttpClient<VendorTransactionApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<VendorApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "MM-UT-976"), Trait("Id", "MM-UC-027-T01"), Trait("Rule", "MM-BR-976")]
    public void OpenedForAVendor_ShowsItLocked_AndItsDocumentsOfTheLast120Days_LatestFirst()
    {
        var page = RenderAs("admin", vendorId: 701);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));
        page.Field("report-vendor-transactions-search-vname").Value.Should().Be("ACME");
        page.Find("[data-testid=report-vendor-transactions-search-from-dt]").GetAttribute("value").Should().Be(Start);
        page.Find("[data-testid=report-vendor-transactions-search-to-dt]").GetAttribute("value").Should().Be(Today);
        _api.Queries.Should().Equal($"/api/mm/reports/vendor-transactions?vendorId=701&from={Start}&to={Today}");
        Grid(page).Column("transNo").Should().Equal("CP2611000001", "VI2611000002", "GR2611000001", "VI2611000001", "PO2611000001");
        Grid(page).Column("typeName").Should().Equal("지급", "공급자 반품", "입고", "공급자 송장", "발주");
        Grid(page).Text(1, "amount").Should().Be("-100.00");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("거래일", "거래 번호", "거래 유형", "통화", "금액", "열기");
    }

    [Fact, Trait("Id", "MM-UT-976"), Trait("Id", "MM-UC-027-T02"), Trait("Rule", "MM-BR-976")]
    public void APickedVendor_AndThePeriod_AreSent()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-vendor-transactions-search-vendor-lookup]").Click();
        page.WaitForAssertion(() => page.LookupRows("report-vendor-transactions-search-vendor-dialog").Should().NotBeEmpty());
        page.PickLookupRow<VendorDto, VendorTransactionReport>("report-vendor-transactions-search-vendor-dialog", 0);
        page.Find("[data-testid=report-vendor-transactions-search-from-dt]").Change("2026-11-05");
        page.Find("[data-testid=report-vendor-transactions-search-to-dt]").Change("2026-11-20");

        Search(page);

        page.WaitForAssertion(() => _api.Queries.Should().Equal("/api/mm/reports/vendor-transactions?vendorId=701&from=2026-11-05&to=2026-11-20"));
        page.Field("report-vendor-transactions-search-vname").Value.Should().Be("ACME");
    }

    [Fact, Trait("Id", "MM-UT-976")]
    public void WithoutAVendor_TheSearchAsksForIt_WithoutCallingTheApi()
    {
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => page.Find("[data-testid=report-vendor-transactions-message]").TextContent.Should().Contain("공급자"));
        _api.Queries.Should().BeEmpty();
    }

    [Theory, Trait("Id", "MM-UT-976"), Trait("Id", "MM-UC-027-T03"), Trait("Rule", "MM-BR-976")]
    [InlineData(0, "/mm/ap-payment/CP2611000001")]
    [InlineData(1, "/mm/supplier-invoice/VI2611000002")]
    [InlineData(2, "/mm/goods-receipt/GR2611000001")]
    [InlineData(3, "/mm/supplier-invoice/VI2611000001")]
    [InlineData(4, "/mm/purchase-order/PO2611000001")]
    public void OpeningARow_OpensItsDocumentScreen(int row, string path)
    {
        var page = RenderAs("admin", vendorId: 701);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));

        Grid(page).Click(row, QuroMultiGrid<VendorTransactionRow>.OpenField);

        new Uri(Services.GetRequiredService<NavigationManager>().Uri).AbsolutePath.Should().Be(path);
    }

    [Fact, Trait("Id", "MM-UT-976")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin", vendorId: 701);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));

        page.Find("[data-testid=report-vendor-transactions-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/mm/reports/vendor-transactions.pdf?vendorId=701&from={Start}&to={Today}"));
        page.FindAll("[data-testid=report-vendor-transactions-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin", vendorId: 701);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(["Trans Date", "Trans No", "Trans Type", "Amount", "Open"]);
        Grid(page).Column("typeName").Should().Equal("Payment", "Vendor Return", "Goods Receipt", "Supplier Invoice", "Purchase Order");
        page.Markup.Should().Contain("Vendor Transactions").And.Contain("Vendor");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin", vendorId: 701);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(5));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-vendor-transactions(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void Search(IRenderedComponent<VendorTransactionReport> page) =>
        page.Find("[data-testid=report-vendor-transactions-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<VendorTransactionReport> RenderAs(string role, long? vendorId = null)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        if (vendorId is { } id)
        {
            Services.GetRequiredService<NavigationManager>()
                .NavigateTo("/mm/report-vendor-transactions?vendorId=" + id.ToString(CultureInfo.InvariantCulture));
        }
        var page = Render<VendorTransactionReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-vendor-transactions-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<VendorTransactionRow> Grid(IRenderedComponent<VendorTransactionReport> page) =>
        page.DataGrid<VendorTransactionRow, VendorTransactionReport>("report-vendor-transactions-grid");

    /// <summary>Vendor ACME (701) with one document of each type; USD 2 decimals, KRW 0.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly VendorDto Acme = new(701, "ACME", "Kim", null, "555-0100", null, null, null, null, "NET_30", "Y", 0m,
            null, null, null, null, null, "USA", null, null, null, null, null, null, null,
            "ACME", "USD", 1, "VAT10", null, null, null, null, null, AuditTimes.Created, "setup", AuditTimes.Updated, "kim");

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
            if (path == "/" + VendorRoutes.Base)
            {
                return Task.FromResult(Json(new VendorListDto([Acme], 1)));
            }
            if (path == "/api/mm/vendors/701")
            {
                return Task.FromResult(Json(Acme));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + VendorTransactionRoutes.Base)
            {
                Queries.Add(uri.PathAndQuery);
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                var from = DateOnly.Parse(query["from"]!, CultureInfo.InvariantCulture);
                var to = DateOnly.Parse(query["to"]!, CultureInfo.InvariantCulture);
                return Task.FromResult(Json(new VendorTransactionReportDto(701, "ACME", from, to,
                [
                    new("PY", 5, "CP2611000001", to, 900m, "USD"),
                    new("VR", 4, "VI2611000002", to.AddDays(-1), -100m, "USD"),
                    new("GR", 2, "GR2611000001", to.AddDays(-2), 1000m, "USD"),
                    new("SI", 3, "VI2611000001", to.AddDays(-2), 1000m, "USD"),
                    new("PO", 1, "PO2611000001", from, 1000m, "USD"),
                ])));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
