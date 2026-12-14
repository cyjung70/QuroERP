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
using QuroErp.Contracts.Common.Codes;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Pages.Sd.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.Reports;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>Sales analysis screen /sd/report-sales-by-customer (SD-UC-011 to SD-UC-018, SD-UC-022, TASK-SD-016) against a fake API.</summary>
public class SalesAnalysisScreenTests : BunitContext
{
    private const string Grid = "report-sales-by-customer-grid";
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string Today = D(TodayDate);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public SalesAnalysisScreenTests()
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
        Services.AddHttpClient<SalesAnalysisApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UC-011-T02"), Trait("Id", "SD-UT-952"), Trait("Rule", "SD-BR-952")]
    public void Customer_SendsTodayAndTheNameInUpperCase_AndShowsEachCustomerAndType()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-sales-by-customer-search-from-dt]").GetAttribute("value").Should().Be(Today);
        page.Find("[data-testid=report-sales-by-customer-search-to-dt]").GetAttribute("value").Should().Be(Today);

        page.Field("report-sales-by-customer-search-c-name").Change("al");
        Search(page);

        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/api/sd/reports/sales-by-customer?fromDt={Today}&toDt={Today}&cName=AL");
        Rows(page).Column("type").Should().Equal("송장", "Credit Memo");
        Rows(page).Text(1, "amount").Should().Be("-20.00");
        Rows(page).Headers.Select(h => h.Title).Should().ContainInOrder("고객", "금액", "유형", "담당자", "열기");
    }

    [Fact, Trait("Id", "SD-UT-953"), Trait("Rule", "SD-BR-953")]
    public void OpeningACustomerRow_ShowsItsDocuments_WithARunningTotal()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(2));

        Rows(page).Click(0, QuroMultiGrid<SalesAnalysisRow>.OpenField);

        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(2));
        _api.Queries.Last().Should().Be($"/api/sd/reports/sales-by-customer-detail?fromDt={Today}&toDt={Today}&customerIds=10");
        page.Field("report-sales-by-customer-search-customer").Value.Should().Be("ALPHA TRADING");
        Rows(page).Column("runningAmt").Should().Equal("100.00", "80.00");
    }

    [Fact, Trait("Id", "SD-UT-956"), Trait("Id", "SD-UT-957"), Trait("Id", "SD-UT-959"), Trait("Id", "SD-UC-013-T02")]
    public void Item_SendsTheItemConditions_AndAClassRowOpensItem2_AndAnItemRowItsLines()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-sales-by-customer-search-view]").Change("Item");
        page.Find("[data-testid=report-sales-by-customer-search-from-dt]").GetAttribute("value").Should().Be(D(TodayDate.AddDays(-7)));

        Search(page);

        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(1));
        var week = $"fromDt={D(TodayDate.AddDays(-7))}&toDt={Today}";
        _api.Queries.Should().Equal($"/api/sd/reports/sales-by-item?{week}&validFlag=Y");
        Rows(page).Text(0, "diffAmt").Should().Be("40.00");

        Rows(page).Click(0, QuroMultiGrid<SalesAnalysisRow>.OpenField);

        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(2));
        _api.Queries.Last().Should().Be($"/api/sd/reports/sales-by-item-2?{week}&itemClass=HW&validFlag=Y");
        Rows(page).Column("inactive").Should().Equal("", "*");

        Rows(page).Click(1, QuroMultiGrid<SalesAnalysisRow>.OpenField);

        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(1));
        _api.Queries.Last().Should().Be($"/api/sd/reports/sales-by-item-detail?{week}&itemId=200");
        page.Field("report-sales-by-customer-search-item").Value.Should().Be("NUT");
        Rows(page).Text(0, "price").Should().Be("30.0000");
    }

    [Fact, Trait("Id", "SD-UT-957"), Trait("Rule", "SD-BR-957")]
    public void Item2_NeedsAnItemClass()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-sales-by-customer-search-view]").Change("Item2");

        Search(page);

        page.WaitForAssertion(() => page.Find("[data-testid=report-sales-by-customer-message]").TextContent.Should().Contain("품목군"));
        _api.Queries.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-958"), Trait("Rule", "SD-BR-958")]
    public void ItemCustomer_HasNoDetail_AndShowsEachSalesLine()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-sales-by-customer-search-view]").Change("ItemCustomer");

        page.FindAll("[data-testid=report-sales-by-customer-search-detail]").Should().BeEmpty();
        Search(page);

        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(1));
        Rows(page).Headers.Select(h => h.Title).Should().ContainInOrder("품목군", "품목 코드", "품목 이름", "수량", "금액", "고객", "송장일", "송장 번호");
    }

    [Fact, Trait("Id", "SD-UT-954"), Trait("Id", "SD-UT-955"), Trait("Id", "SD-UC-018-T02")]
    public void Rep_ShowsNoRepByName_AndShowDetailGivesTheDocumentsWithSubtotals()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-sales-by-customer-search-view]").Change("Rep");
        Search(page);
        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(2));
        Rows(page).Column("rep").Should().Equal("KIM", "담당자 없음");

        page.Find("[data-testid=report-sales-by-customer-search-detail]").Change(true);

        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(2));
        _api.Queries.Last().Should().Be($"/api/sd/reports/sales-by-rep-detail?fromDt={D(TodayDate.AddDays(-120))}&toDt={Today}");
        Rows(page).Column("cName").Should().Equal("ALPHA TRADING", "소계");
    }

    [Fact, Trait("Id", "SD-UT-965"), Trait("Id", "SD-UC-022-T02")]
    public void Class_SendsTheYear_AndShowsTheMonths()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-sales-by-customer-search-view]").Change("Class");
        page.FindAll("[data-testid=report-sales-by-customer-search-from-dt]").Should().BeEmpty();

        Search(page);

        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(1));
        _api.Queries.Should().Equal($"/api/sd/reports/sales-by-class?year={TodayDate.Year}");
        Rows(page).Text(0, "month12Sales").Should().Be("130.00");
        Rows(page).Text(0, "totalActual").Should().Be("110.00");
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-969")]
    public void Print_SendsTheViewAndConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-sales-by-customer-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-sales-by-customer-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(2));
        page.Field("report-sales-by-customer-search-c-name").Change("be");
        page.Find("[data-testid=report-sales-by-customer-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/sales-by-customer.pdf?fromDt={Today}&toDt={Today}"));
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(2));
        Rows(page).Headers.Select(h => h.Title).Should().Contain(["Customer", "Amount", "Type", "Sales Rep", "Open"]);
        Rows(page).Column("type").Should().Equal("Invoice", "Credit Memo");
        page.Markup.Should().Contain("Sales Analysis").And.Contain("Group By").And.Contain("Show Detail");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Rows(page).Rows.Should().HaveCount(2));
        Rows(page).Click(0, QuroMultiGrid<SalesAnalysisRow>.OpenField);
        page.WaitForAssertion(() => _api.Queries.Should().HaveCount(2));
        page.Find("[data-testid=report-sales-by-customer-search-view]").Change("Item2");

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-sales-by-customer(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private static void Search(IRenderedComponent<SalesByCustomerReport> page) =>
        page.Find("[data-testid=report-sales-by-customer-toolbar-search]").Click();

    private IRenderedComponent<SalesByCustomerReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<SalesByCustomerReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-sales-by-customer-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<SalesAnalysisRow> Rows(IRenderedComponent<SalesByCustomerReport> page) =>
        page.DataGrid<SalesAnalysisRow, SalesByCustomerReport>(Grid);

    /// <summary>One row set per view; SD qty 3 decimals, SD price 4, USD 2.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public List<string> Queries { get; } = [];

        public List<string> Files { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            if (path.StartsWith("/api/codes/", StringComparison.Ordinal))
            {
                return Task.FromResult(Json(path["/api/codes/".Length..] switch
                {
                    "ITEM_CLASS" => new CodeItemDto[] { new("FR", "과일"), new("HW", "철물") },
                    "ITEM_TYPE" => [new("INVENTORY", "재고")],
                    "DISPLAY_OPTIONS" => [new("Y", "사용"), new("N", "미사용")],
                    _ => [],
                }));
            }
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Task.FromResult(Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US")], [new CountryDecimalDto("US", "SD", 4)],
                    [new DecimalSettingDto("SD", 3, "HALF_UP")])));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal) || path.EndsWith(".xlsx", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            var day = TodayDate;
            object? rows = path.TrimStart('/') switch
            {
                SalesAnalysisRoutes.Customer => new List<SalesByCustomerRowDto> { new(10, "ALPHA TRADING", "IV", 100m, "KIM"), new(10, "ALPHA TRADING", "CM", -20m, "KIM") },
                SalesAnalysisRoutes.CustomerDetail => new List<SalesByCustomerDetailRowDto>
                {
                    new(1, 10, "ALPHA TRADING", day, "IV0000001", "IV", 100m, 100m), new(2, 10, "ALPHA TRADING", day, "CM0000001", "CM", -20m, 80m),
                },
                SalesAnalysisRoutes.Item => new List<SalesByItemRowDto> { new("HW", 12m, 150m, 9m, 110m, 3m, 40m) },
                SalesAnalysisRoutes.Item2 => new List<SalesByItem2RowDto>
                {
                    new(100, "HW", false, "BOLT", "Hex Bolt", 5m, 8m, 80m), new(200, "HW", true, "NUT", "Nut", 0m, 1m, 30m),
                },
                SalesAnalysisRoutes.ItemCustomer => new List<SalesByItemCustomerRowDto> { new(11, "HW", "BOLT", "Hex Bolt", 10m, 100m, "ALPHA TRADING", day, "IV0000001") },
                SalesAnalysisRoutes.ItemDetail => new List<SalesByItemDetailRowDto> { new(31, "HW", "NUT", day, "IV0000002", "BETA STORES", 1m, 30m, "USD", 30m) },
                SalesAnalysisRoutes.Rep => new List<SalesByRepRowDto> { new("KIM", 80m), new(null, 30m) },
                SalesAnalysisRoutes.RepDetail => new List<SalesByRepDetailRowDto>
                {
                    new("KIM", "ALPHA TRADING", 1, "IV0000001", day, 80m, false), new("KIM", null, null, null, null, 80m, true),
                },
                SalesAnalysisRoutes.Class => new List<SalesByClassRowDto>
                {
                    new("HW", 130m, 20m, 110m, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 130m], [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 20m]),
                },
                _ => null,
            };
            if (rows is null)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            Queries.Add(uri.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(rows, rows.GetType()) });
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
