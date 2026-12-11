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
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Reports;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>Vendor balance screen /mm/report-vendor-balance (MM-UC-016, MM-UC-023, TASK-MM-024) against a fake API.</summary>
public class VendorBalanceScreenTests : BunitContext
{
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string Today = TodayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly string From = TodayDate.AddDays(-120).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public VendorBalanceScreenTests()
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
        Services.AddHttpClient<VendorBalanceApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "MM-UT-978"), Trait("Id", "MM-UT-981"), Trait("Id", "MM-UC-016-T02"), Trait("Rule", "MM-BR-978")]
    public void Summary_SendsTheLast120Days_AndShowsTheVendorsThenTheCurrencyTotalsAndTheBaseTotal()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-vendor-balance-search-from-dt]").GetAttribute("value").Should().Be(From);
        page.Find("[data-testid=report-vendor-balance-search-to-dt]").GetAttribute("value").Should().Be(Today);

        Search(page);

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        _api.Queries.Should().Equal($"/api/mm/reports/vendor-balance?fromDt={From}&toDt={Today}");
        Summary(page).Column("vName").Should().Equal(
            "ACME PARTS", "ACME PARTS", "BOLT WORKS", "KRW 합계", "USD 합계", "기준 통화 합계 (USD)");
        Summary(page).Column("currencyCode").Should().Equal("KRW", "USD", "USD", "KRW", "USD", "USD");
        Summary(page).Text(1, "balAmt").Should().Be("320.00");
        Summary(page).Text(5, "balAmt").Should().Be("1,349.00");
        Summary(page).Headers.Select(h => h.Title).Should().ContainInOrder("통화", "공급자 이름", "미지급 잔액", "열기");
    }

    [Fact, Trait("Id", "MM-UT-978"), Trait("Rule", "MM-BR-978")]
    public void TheVendorName_AndTheCurrency_AreSent()
    {
        var page = RenderAs("admin");
        page.Field("report-vendor-balance-search-v-name").Change("acme");
        page.Find("[data-testid=report-vendor-balance-search-currency-code]").Change("USD");

        Search(page);

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        _api.Queries.Should().Equal($"/api/mm/reports/vendor-balance?fromDt={From}&toDt={Today}&vName=ACME&currencyCode=USD");
    }

    [Fact, Trait("Id", "MM-UT-975"), Trait("Id", "MM-UC-023-T04"), Trait("Rule", "MM-BR-975")]
    public void OpeningAVendorRow_ShowsThatVendorsInvoicesOfItsCurrency_WithTheSameConditions()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));

        Summary(page).Click(1, QuroMultiGrid<VendorBalanceRow>.OpenField);

        page.WaitForAssertion(() => Detail(page).Rows.Should().HaveCount(4));
        _api.Queries.Last().Should().Be($"/api/mm/reports/vendor-balance-detail?fromDt={From}&toDt={Today}&currencyCode=USD&vendorIds=10");
        page.Find("[data-testid=report-vendor-balance-search-detail]").HasAttribute("checked").Should().BeTrue();
        page.Field("report-vendor-balance-search-vendor").Value.Should().Be("ACME PARTS");
        Detail(page).Column("typeName").Should().Equal("송장", "Debit Memo", "", "");
        Detail(page).Text(1, "balAmt").Should().Be("-20.00");
        Detail(page).Text(1, "runAmt").Should().Be("320.00");
        Detail(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "통화", "공급자 이름", "유형", "송장 일자", "송장 번호", "공급자 송장 번호", "지급 예정일", "합계", "지급", "잔액", "누계 잔액");
    }

    [Fact, Trait("Id", "MM-UT-981"), Trait("Rule", "MM-BR-981")]
    public void ShowDetailAlone_ShowsEveryVendor_AndTheBaseTotal_OpensEverything()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-vendor-balance-search-detail]").Change(true);

        page.WaitForAssertion(() => _api.Queries.Last().Should().Be($"/api/mm/reports/vendor-balance-detail?fromDt={From}&toDt={Today}"));
        page.FindAll("[data-testid=report-vendor-balance-search-vendor]").Should().BeEmpty();

        page.Find("[data-testid=report-vendor-balance-search-detail]").Change(false);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        Summary(page).Click(5, QuroMultiGrid<VendorBalanceRow>.OpenField);

        page.WaitForAssertion(() => _api.Queries.Last().Should().Be($"/api/mm/reports/vendor-balance-detail?fromDt={From}&toDt={Today}"));
    }

    [Fact, Trait("Id", "MM-UT-975"), Trait("Rule", "MM-BR-975")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-vendor-balance-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-vendor-balance-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        Summary(page).Click(0, QuroMultiGrid<VendorBalanceRow>.OpenField);
        page.WaitForAssertion(() => Detail(page).Rows.Should().NotBeEmpty());
        page.Find("[data-testid=report-vendor-balance-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal(
            $"/api/mm/reports/vendor-balance-detail.pdf?fromDt={From}&toDt={Today}&currencyCode=KRW&vendorIds=10"));
        page.FindAll("[data-testid=report-vendor-balance-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        Summary(page).Headers.Select(h => h.Title).Should().Contain(["Currency", "Vendor Name", "Amount Due", "Open"]);
        Summary(page).Column("vName").Should().Contain("Total in base currency (USD)");
        page.Markup.Should().Contain("Vendor Balance").And.Contain("Show Detail");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Summary(page).Rows.Should().HaveCount(6));
        Summary(page).Click(0, QuroMultiGrid<VendorBalanceRow>.OpenField);
        page.WaitForAssertion(() => Detail(page).Rows.Should().NotBeEmpty());

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-vendor-balance(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<VendorBalanceReport> page) =>
        page.Find("[data-testid=report-vendor-balance-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<VendorBalanceReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<VendorBalanceReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-vendor-balance-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<VendorBalanceRow> Summary(IRenderedComponent<VendorBalanceReport> page) =>
        page.DataGrid<VendorBalanceRow, VendorBalanceReport>("report-vendor-balance-grid");

    private static DataGridPage<VendorBalanceDetailRow> Detail(IRenderedComponent<VendorBalanceReport> page) =>
        page.DataGrid<VendorBalanceDetailRow, VendorBalanceReport>("report-vendor-balance-grid");

    /// <summary>ACME PARTS (10) in KRW and USD, BOLT WORKS (20) in USD; USD 2 decimals, KRW 0; base USD.</summary>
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
                return Task.FromResult(Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US"), new CurrencyDto("KRW", "Korean Won", 0, "KR")], [], [])));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            var from = TodayDate.AddDays(-120);
            VendorBalanceCurrencyTotalDto[] totals =
                [new("KRW", new(1_350_000m, 0m, 1_350_000m)), new("USD", new(510m, 160m, 350m))];
            var baseTotal = new VendorBalanceAmountsDto(1509m, 160m, 1349m);
            if (path == "/" + VendorBalanceRoutes.Summary)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new VendorBalanceReportDto<VendorBalanceRowDto>(from, TodayDate, "USD",
                    [new(10, "ACME PARTS", "KRW", 1_350_000m), new(10, "ACME PARTS", "USD", 320m), new(20, "BOLT WORKS", "USD", 30m)],
                    totals, baseTotal)));
            }
            if (path == "/" + VendorBalanceRoutes.Detail)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new VendorBalanceReportDto<VendorBalanceDetailRowDto>(from, TodayDate, "USD",
                    [
                        new(1, 10, "ACME PARTS", "INV", TodayDate.AddDays(-30), "VI2611000001", "AP-1", TodayDate, "USD",
                            new(500m, 160m, 340m), 340m),
                        new(4, 10, "ACME PARTS", "DM", TodayDate.AddDays(-20), "VI2611000004", "AP-4", TodayDate.AddDays(-20), "USD",
                            new(-20m, 0m, -20m), 320m),
                    ],
                    [new("USD", new(480m, 160m, 320m))], new(480m, 160m, 320m))));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
