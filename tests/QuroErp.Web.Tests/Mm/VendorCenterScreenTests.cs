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

/// <summary>Vendor center screen /mm/report-vendor-center (MM-UC-026, TASK-MM-038) against a fake API.</summary>
public class VendorCenterScreenTests : BunitContext
{
    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public VendorCenterScreenTests()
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
        Services.AddHttpClient<VendorCenterApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "MM-UT-977"), Trait("Id", "MM-UC-026-T02"), Trait("Rule", "MM-BR-977")]
    public void Search_SendsUsedByDefault_AndShowsEachVendorsAmountDue()
    {
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));
        _api.Queries.Should().Equal("/api/mm/reports/vendor-center?validFlag=Y");
        Grid(page).Column("vName").Should().Equal("ALPHA SUPPLY", "ALPHA SUPPLY", "BETA PARTS");
        Grid(page).Column("currencyCode").Should().Equal("KRW", "USD", "USD");
        Grid(page).Text(1, "amtDue").Should().Be("460.00");
        Grid(page).Text(2, "amtDue").Should().Be("0.00");
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("공급자", "통화", "미지급 잔액", "열기");
    }

    [Fact, Trait("Id", "MM-UC-026-T03"), Trait("Rule", "MM-BR-977")]
    public void TheNameStart_AndAllVendors_AreSent()
    {
        var page = RenderAs("admin");
        page.Field("report-vendor-center-search-v-name").Change("alp");
        page.Find("[data-testid=report-vendor-center-search-valid-flag-y]").HasAttribute("checked").Should().BeTrue();
        page.Find("[data-testid=report-vendor-center-search-valid-flag-all]").Change("ALL");

        Search(page);

        page.WaitForAssertion(() => _api.Queries.Should().Equal("/api/mm/reports/vendor-center?vendorName=ALP&validFlag=ALL"));
    }

    [Fact, Trait("Id", "MM-UT-977"), Trait("Rule", "MM-BR-977")]
    public void OpeningAVendor_OpensItsVendorMaster()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));

        Grid(page).Click(2, QuroMultiGrid<VendorCenterRow>.OpenField);

        page.WaitForAssertion(() => Services.GetRequiredService<NavigationManager>().Uri.Should().Be("http://localhost/mm/vendor/2"));
    }

    [Fact, Trait("Id", "MM-UT-977")]
    public void Print_SendsTheConditionsOfTheShownRows_ForThePdf()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=report-vendor-center-toolbar-print]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=report-vendor-center-message-print]").TextContent.Should().Be("먼저 조회하세요."));

        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));
        page.Find("[data-testid=report-vendor-center-toolbar-print]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal("/api/mm/reports/vendor-center.pdf?validFlag=Y"));
        page.FindAll("[data-testid=report-vendor-center-message-print]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Search(page);

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));
        Grid(page).Headers.Select(h => h.Title).Should().Contain(["Vendor Name", "Currency", "Amt Due", "Open"]);
        page.Markup.Should().Contain("Vendor Center").And.Contain("Active");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Search(page);
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^report-vendor-center(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Search(IRenderedComponent<VendorCenterReport> page) =>
        page.Find("[data-testid=report-vendor-center-toolbar-search]").Click();

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<VendorCenterReport> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<VendorCenterReport>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=report-vendor-center-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<VendorCenterRow> Grid(IRenderedComponent<VendorCenterReport> page) =>
        page.DataGrid<VendorCenterRow, VendorCenterReport>("report-vendor-center-grid");

    /// <summary>ALPHA SUPPLY (1) due in KRW and USD, BETA PARTS (2) with nothing due; USD 2 decimals, KRW 0.</summary>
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
                    "DISPLAY_OPTIONS" => new CodeItemDto[] { new("Y", "사용"), new("N", "미사용"), new("ALL", "전체") },
                    _ => [],
                }));
            }
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Task.FromResult(Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US"), new CurrencyDto("KRW", "Korean Won", 0, "KR")], [], [])));
            }
            if (path == "/" + VendorCenterRoutes.Base + VendorCenterRoutes.PdfSuffix)
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (path == "/" + VendorCenterRoutes.Base)
            {
                Queries.Add(uri.PathAndQuery);
                return Task.FromResult(Json(new VendorCenterRowDto[]
                {
                    new(1, "ALPHA SUPPLY", "KRW", 1_350_000m), new(1, "ALPHA SUPPLY", "USD", 460m), new(2, "BETA PARTS", "USD", 0m),
                }));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
