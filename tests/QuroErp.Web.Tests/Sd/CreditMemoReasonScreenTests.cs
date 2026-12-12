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

/// <summary>Credit Memo reason screen /sd/report-credit-memo-reason (SD-UC-010, TASK-SD-015) against a fake API.</summary>
public class CreditMemoReasonScreenTests : BunitContext
{
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string Today = TodayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly string From = TodayDate.AddDays(-60).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public CreditMemoReasonScreenTests()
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
        Services.AddHttpClient<CreditMemoReasonApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UC-010-T02"), Trait("Rule", "SD-BR-964")]
    public void Search_SendsTheLast60DaysAndTheNameInUpperCase_AndShowsOneRowPerCustomer()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-credit-memo-reason-search-from-dt]").GetAttribute("value").Should().Be(From);
        page.Find("[data-testid=report-credit-memo-reason-search-to-dt]").GetAttribute("value").Should().Be(Today);

        page.Field("report-credit-memo-reason-search-c-name").Change("al");
        page.Find("[data-testid=report-credit-memo-reason-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Queries.Should().Equal($"/api/sd/reports/credit-memo-reason?fromDt={From}&toDt={Today}&cName=AL");
        Grid(page).Column("cName").Should().Equal("ALPHA TRADING", "BETA STORES");
        Grid(page).Text(0, "cmReason01").Should().Be("2");
        Grid(page).Text(1, "cmReason08").Should().Be("1");
        Grid(page).Text(0, "cmAmt").Should().Be("150.00");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder(
            "고객", "파손", "가격 조정", "불량 상품", "주문 착오", "출하 착오", "디자인 불만", "가격 불만", "교환", "금액");
    }

    [Fact, Trait("Id", "SD-UT-964"), Trait("Rule", "SD-BR-964")]
    public void ADate_IsRequired()
    {
        var page = RenderAs("admin");
        page.Field("report-credit-memo-reason-search-to-dt").Change("");

        page.Find("[data-testid=report-credit-memo-reason-toolbar-search]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=report-credit-memo-reason-message]").TextContent.Should().Contain("Credit Memo 일자 끝"));
        _api.Queries.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-969")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-credit-memo-reason-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-credit-memo-reason-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        page.Find("[data-testid=report-credit-memo-reason-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        page.Field("report-credit-memo-reason-search-c-name").Change("be");
        page.Find("[data-testid=report-credit-memo-reason-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal($"/api/sd/reports/credit-memo-reason.pdf?fromDt={From}&toDt={Today}"));
        page.FindAll("[data-testid=report-credit-memo-reason-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        page.Find("[data-testid=report-credit-memo-reason-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(["Customer", "Broken", "Exchange", "Amount"]);
        page.Markup.Should().Contain("Credit Memo Reasons").And.Contain("CM Date From");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-credit-memo-reason-toolbar-search]").Click();
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-credit-memo-reason(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<CreditMemoReasonReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<CreditMemoReasonReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-credit-memo-reason-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<CreditMemoReasonRow> Grid(IRenderedComponent<CreditMemoReasonReport> page) =>
        page.DataGrid<CreditMemoReasonRow, CreditMemoReasonReport>("report-credit-memo-reason-grid");

    /// <summary>ALPHA TRADING (10) and BETA STORES (20); USD 2 decimals.</summary>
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
                    [new CurrencyDto("USD", "US Dollar", 2, "US")], [new CountryDecimalDto("US", "SD", 4)],
                    [new DecimalSettingDto("SD", 3, "HALF_UP")])));
            }
            if (path.EndsWith(".pdf", StringComparison.Ordinal) || path.EndsWith(".xlsx", StringComparison.Ordinal))
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + CreditMemoReasonRoutes.Base)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new List<CreditMemoReasonRowDto>
                {
                    new(10, "ALPHA TRADING", 2, 0, 0, 1, 0, 0, 0, 0, 150m),
                    new(20, "BETA STORES", 0, 0, 0, 0, 0, 0, 0, 1, 30m),
                }));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
