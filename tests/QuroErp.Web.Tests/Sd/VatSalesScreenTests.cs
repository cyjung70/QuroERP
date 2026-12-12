using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Pages.Sd.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.Reports;
using QuroErp.Web.Sd.Customers;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>KR sales VAT summary screen /sd/report-vat-sales (SD-UC-050, TASK-SD-062) against a fake API.</summary>
public class VatSalesScreenTests : BunitContext
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static readonly DateOnly QuarterStart = new(Today.Year, ((Today.Month - 1) / 3 * 3) + 1, 1);
    private static readonly string From = QuarterStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly string To = QuarterStart.AddMonths(3).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public VatSalesScreenTests()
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
        Services.AddHttpClient<VatSalesApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CustomerApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UT-983"), Trait("Id", "SD-UC-050-T01"), Trait("Id", "SD-UC-050-T02"), Trait("Rule", "SD-BR-983")]
    public void Search_SendsThisQuarter_AndShowsTheKindsSplitByParty_ThenTheTotal()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-vat-sales-search-from-dt]").GetAttribute("value").Should().Be(From);
        page.Find("[data-testid=report-vat-sales-search-to-dt]").GetAttribute("value").Should().Be(To);

        Search(page);

        page.WaitForAssertion(() => Kinds(page).Rows.Should().HaveCount(4));
        _api.Queries.Should().Equal($"/api/sd/reports/vat-sales?fromDt={From}&toDt={To}");
        Kinds(page).Column("kindName").Should().Equal("과세", "영세율", "면세", "");
        Kinds(page).Column("businessPlaceName").Should().Equal("HEAD OFFICE", "HEAD OFFICE", "HEAD OFFICE", "합계");
        Kinds(page).Text(0, "businessSupplyAmt").Should().Be("80,000");
        Kinds(page).Text(0, "individualTaxAmt").Should().Be("4,000");
        Kinds(page).Text(3, "supplyAmt").Should().Be("200,000");
        Kinds(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "사업장", "사업자등록번호", "과세 구분", "공급가액", "세액", "사업자 공급가액", "사업자 세액", "개인 공급가액", "개인 세액");
    }

    [Fact, Trait("Id", "SD-UT-983"), Trait("Id", "SD-UC-050-T04"), Trait("Rule", "SD-BR-983")]
    public void ByCustomer_ShowsTheBusinessCustomerTaxInvoices_AndATypedCustomerIsSentById()
    {
        var page = RenderAs("admin");
        page.Field("report-vat-sales-search-customer").Change("beta export");
        page.Find("[data-testid=report-vat-sales-search-by-customer]").Change(true);

        page.WaitForAssertion(() => Customers(page).Rows.Should().HaveCount(3));
        _api.Queries.Last().Should().Be($"/api/sd/reports/vat-sales?fromDt={From}&toDt={To}&customerId=20");
        Customers(page).Column("cName").Should().Equal("ALPHA TRADING", "BETA EXPORT", "");
        Customers(page).Text(1, "supplyAmt").Should().Be("-20,000");
        Customers(page).Text(2, "invoiceCount").Should().Be("3");
        Customers(page).Headers.Select(h => h.Title).Should().ContainInOrder("사업장", "사업자등록번호", "상호", "매수", "공급가액", "세액");
    }

    [Fact, Trait("Id", "SD-UT-983")]
    public void ACustomerNameNoCustomerHas_StopsTheSearch_WithCommonE006()
    {
        var page = RenderAs("admin");
        page.Field("report-vat-sales-search-customer").Change("NOBODY");

        Search(page);

        page.WaitForAssertion(() => page.Find("[data-testid=report-vat-sales-message]").TextContent.Should().Contain("고객"));
        _api.Queries.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-984"), Trait("Rule", "SD-BR-984")]
    public void PrintAndCsv_SendTheConditionsOfTheShownRows()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-vat-sales-toolbar-csv]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-vat-sales-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Kinds(page).Rows.Should().HaveCount(4));
        page.Find("[data-testid=report-vat-sales-toolbar-print]").Click();
        page.Find("[data-testid=report-vat-sales-toolbar-csv]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal(
            $"/api/sd/reports/vat-sales/print.pdf?fromDt={From}&toDt={To}", $"/api/sd/reports/vat-sales/tax-invoices.csv?fromDt={From}&toDt={To}"));
        page.FindAll("[data-testid=report-vat-sales-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Kinds(page).Rows.Should().HaveCount(4));
        Kinds(page).Headers.Select(h => h.Title).Should().Contain(["Business Place", "Tax Type", "Supply Amount", "Business Supply Amount", "Individual Tax"]);
        Kinds(page).Column("kindName").Should().Contain(["Taxable", "Zero Rate", "Exempt"]);
        page.Markup.Should().Contain("Sales VAT Summary").And.Contain("By Customer").And.Contain("Tax Invoice CSV").And.Contain("From Date");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Kinds(page).Rows.Should().NotBeEmpty());

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-vat-sales(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<VatSalesReport> page) => page.Find("[data-testid=report-vat-sales-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<VatSalesReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<VatSalesReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-vat-sales-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<VatSalesKindRow> Kinds(IRenderedComponent<VatSalesReport> page) =>
        page.DataGrid<VatSalesKindRow, VatSalesReport>("report-vat-sales-grid");

    private static DataGridPage<VatSalesCustomerRow> Customers(IRenderedComponent<VatSalesReport> page) =>
        page.DataGrid<VatSalesCustomerRow, VatSalesReport>("report-vat-sales-grid");

    /// <summary>A KR company (base KRW, 0 decimals); the business customers ALPHA TRADING (10) and BETA EXPORT (20).</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public List<string> Queries { get; } = [];

        public List<string> Files { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Task.FromResult(Json(new LocalizationDto("KR", "KRW", "ko", "Asia/Seoul", "VAT", "yyyy-MM-dd", "LINE", [],
                    [new CurrencyDto("KRW", "Korean Won", 0, "KR"), new CurrencyDto("USD", "US Dollar", 2, "US")], [], [])));
            }
            if (path == "/" + CustomerRoutes.Base)
            {
                var name = System.Web.HttpUtility.ParseQueryString(uri.Query)["cName"] ?? "";
                var items = name.Equals("BETA EXPORT", StringComparison.OrdinalIgnoreCase) ? """[{"id":20,"cName":"BETA EXPORT"}]""" : "[]";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($$"""{"items":{{items}},"total":0}""", Encoding.UTF8, "application/json"),
                });
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal) || path.EndsWith(".csv", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + VatSalesRoutes.Base)
            {
                Queries.Add(uri.PathAndQuery);
                var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
                return Task.FromResult(Json(new VatSalesReportDto(
                    DateOnly.Parse(q["fromDt"]!, CultureInfo.InvariantCulture), DateOnly.Parse(q["toDt"]!, CultureInfo.InvariantCulture), "KRW",
                    [
                        new(1, "HEAD OFFICE", "1018204207", "VAT_STANDARD", new(120_000m, 12_000m, 80_000m, 8_000m, 40_000m, 4_000m)),
                        new(1, "HEAD OFFICE", "1018204207", "VAT_ZERO", new(50_000m, 0m, 50_000m, 0m, 0m, 0m)),
                        new(1, "HEAD OFFICE", "1018204207", "VAT_EXEMPT", new(30_000m, 0m, 0m, 0m, 30_000m, 0m)),
                    ],
                    new(200_000m, 12_000m, 130_000m, 8_000m, 70_000m, 4_000m),
                    [
                        new(1, "HEAD OFFICE", 10, "1234567891", "ALPHA TRADING", 2, 120_000m, 12_000m),
                        new(1, "HEAD OFFICE", 20, "2208123459", "BETA EXPORT", 1, -20_000m, -2_000m),
                    ],
                    new(3, 100_000m, 10_000m))));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
