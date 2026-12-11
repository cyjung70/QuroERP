using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Bc.Tax;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Bc.Tax;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Pages.Bc.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Tax code screen /bc/tax-code (BC-UC-028, TASK-BC-056) against a fake tax code API, for a KR and a US company.</summary>
public class TaxCodeScreenTests : BunitContext
{
    private static readonly DateTimeOffset Read = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly FakeTaxApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public TaxCodeScreenTests()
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
        Services.AddHttpClient<TaxCodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<TaxAreaApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        // Screens ask IScreenAccess, which reads the role from this test authorization (security.md "화면 쓰기 권한")
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "BC-UT-501")]
    public void Open_KrCompany_ListsEveryCode_WithTheRate_AndNoTaxArea()
    {
        var grid = Grid(RenderAs("admin"));

        grid.Headers.Select(h => h.Title).Should()
            .ContainInOrder("세금 코드", "이름 (English)", "이름 (한국어)", "세금 종류", "세율 (%)", "사용");
        grid.Headers.Select(h => h.Field).Should().NotContain(["taxAreaCode", "taxAreaName"]);
        grid.Column("taxCode").Should().Equal("NONE", "VAT10");
        grid.Column("nameKo").Should().Equal("세금 없음", "과세 10%");
        grid.Column("taxKind").Should().Equal("세금 없음", "부가세 과세");
        grid.Column("rate").Should().Equal("0", "10");
        _api.TaxAreaSearches.Should().Be(0);
    }

    [Fact, Trait("Id", "BC-UT-503")]
    public void Open_UsCompany_ShowsTheTaxArea_AndNoRate()
    {
        _api.Country = "US";

        var grid = Grid(RenderAs("admin"));

        grid.Headers.Select(h => h.Field).Should().ContainInOrder("taxCode", "nameEn", "taxKind", "taxAreaCode", "taxAreaName", "useYn")
            .And.NotContain("rate");
        grid.Column("taxCode").Should().Equal("NONE", "NY");
        grid.Column("taxAreaCode").Should().Equal("", "NYC");
        grid.Column("taxAreaName").Should().Equal("", "New York City");
    }

    [Fact, Trait("Id", "BC-UC-028-T01"), Trait("Id", "BC-UT-502")]
    public void TaxKind_OffersOnlyTheKindsOfTheCompanyCountry()
    {
        var page = RenderAs("admin");
        var grid = Grid(page);
        page.Find("[data-testid=tax-code-toolbar-add-row]").Click();

        grid.Edit(2, "taxKind", "SALES_TAX").Should().BeFalse();
        grid.Edit(2, "taxKind", "VAT_ZERO").Should().BeTrue();

        grid.Text(2, "taxKind").Should().Be("부가세 영세율");
    }

    [Fact, Trait("Id", "BC-UT-503")]
    public void VatStandard_GetsTheDefaultRate_AndAnotherKindHasNone()
    {
        var page = RenderAs("admin");
        var grid = Grid(page);
        page.Find("[data-testid=tax-code-toolbar-add-row]").Click();

        grid.Edit(2, "taxKind", "VAT_STANDARD");
        grid.Text(2, "rate").Should().Be("10");
        grid.Edit(2, "taxKind", "VAT_EXEMPT");
        grid.Text(2, "rate").Should().Be("0");
    }

    [Fact, Trait("Id", "BC-UT-501"), Trait("Id", "BC-UT-504")]
    public void AddChangeAndDelete_KrCompany_AreSavedTogether_WithoutPriceIncluded()
    {
        var page = RenderAs("admin");
        var grid = Grid(page);

        grid.Edit(1, "rate", "12.5").Should().BeTrue();
        grid.Toggle(1, "useYn").Should().BeTrue();
        grid.Select(0);
        page.Find("[data-testid=tax-code-toolbar-mark-delete]").Click();
        grid.Select(1);
        page.Find("[data-testid=tax-code-toolbar-add-row]").Click();
        grid.Edit(2, "taxCode", "vat0").Should().BeTrue();
        grid.Edit(2, "nameEn", "Zero rated").Should().BeTrue();
        grid.Edit(2, "taxKind", "VAT_ZERO").Should().BeTrue();

        page.Find("[data-testid=tax-code-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=tax-code-message]").TextContent.Should().Be("저장했습니다."));
        var saved = _api.Saved.Should().ContainSingle().Subject;
        saved.Added.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Id = (long?)null,
            TaxCode = "VAT0",
            TaxKind = "VAT_ZERO",
            Rate = (decimal?)null,
            TaxAreaId = (long?)null,
            PriceIncluded = (bool?)null,
            UseYn = true,
            UpdatedAt = (DateTimeOffset?)null,
            Names = new Dictionary<string, string?> { ["en"] = "Zero rated", ["ko"] = null },
        });
        saved.Updated.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Id = 2L,
            TaxCode = "VAT10",
            TaxKind = "VAT_STANDARD",
            Rate = 12.5m,
            TaxAreaId = (long?)null,
            PriceIncluded = (bool?)null,
            UseYn = false,
            UpdatedAt = Read,
            Names = new Dictionary<string, string?> { ["en"] = "VAT 10%", ["ko"] = "과세 10%" },
        });
        saved.Deleted.Should().Equal(new TaxCodeKey(1, Read));
    }

    [Fact, Trait("Id", "BC-UC-028-T02"), Trait("Id", "BC-UT-503")]
    public void SalesTax_TypedTaxArea_FillsTheName_AndIsSentAsItsId()
    {
        _api.Country = "US";
        var page = RenderAs("admin");
        var grid = Grid(page);
        grid.Select(1);
        page.Find("[data-testid=tax-code-toolbar-add-row]").Click();
        grid.Edit(2, "taxCode", "LA");
        grid.Edit(2, "nameEn", "Los Angeles");
        grid.Edit(2, "taxKind", "SALES_TAX");

        grid.Edit(2, "taxAreaCode", "la").Should().BeTrue();
        grid.Text(2, "taxAreaName").Should().Be("Los Angeles County");
        page.Find("[data-testid=tax-code-toolbar-save]").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        _api.Saved[0].Added.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            TaxCode = "LA",
            TaxKind = "SALES_TAX",
            Rate = (decimal?)null,
            TaxAreaId = 8L,
        });
    }

    [Fact]
    public void UnknownTaxArea_IsNotTaken()
    {
        _api.Country = "US";
        var page = RenderAs("admin");

        Grid(page).Edit(1, "taxAreaCode", "XX").Should().BeFalse();

        Grid(page).Text(1, "taxAreaCode").Should().Be("NYC");
    }

    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity, "BC-E-502", "세금 코드 'VAT10'의 세금 종류는 회사 국가에서 쓸 수 없습니다.")]
    [InlineData(HttpStatusCode.Conflict, "BC-E-506",
        "세금 코드 'VAT10'은(는) 문서나 거래처가 쓰고 있어 삭제하거나 세율·종류를 바꿀 수 없습니다. 사용 안 함으로 바꾸거나 새 코드를 만드세요.")]
    [InlineData(HttpStatusCode.Conflict, "BC-E-505", "세금 코드 'VAT10'은(는) 지우거나 사용 안 함으로 바꾸거나 코드·종류를 바꿀 수 없습니다.")]
    [Trait("Id", "BC-UC-028-T03"), Trait("Id", "BC-UC-028-T04"), Trait("Id", "BC-UT-505"), Trait("Id", "BC-UT-506")]
    public void RejectedSave_ShowsTheApiMessage_SelectsTheRow_AndKeepsTheChanges(HttpStatusCode status, string code, string message)
    {
        _api.SaveProblem = (status, $$"""{"status":{{(int)status}},"code":"{{code}}","args":["VAT10"]}""");
        var page = RenderAs("admin");
        var grid = Grid(page);
        grid.Edit(1, "rate", "8");
        grid.Select(0);

        page.Find("[data-testid=tax-code-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=tax-code-message]").TextContent.Should().Be(message));
        grid.Text(1, "rate").Should().Be("8");
        page.FindComponent<QuroMultiGrid<TaxCodeRow>>().Instance.Data.CurrentRowKey.Should().Be(grid.KeyOf(1));
    }

    [Fact, Trait("Id", "BC-UT-507"), Trait("Id", "BC-UT-214")]
    public void UserWithoutFullAccess_CanOnlyRead_NewAndSaveAreDisabledNotHidden()
    {
        var page = RenderAs("user");
        var grid = Grid(page);

        page.Find("[data-testid=tax-code-toolbar-new]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=tax-code-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=tax-code-toolbar-search]").HasAttribute("disabled").Should().BeFalse();
        grid.IsReadOnly(1, "rate").Should().BeTrue();

        grid.Edit(1, "rate", "5").Should().BeFalse();
        page.Find("[data-testid=tax-code-toolbar-save]").Click();
        _api.Saved.Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheEnglishTitleColumnsAndKinds()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = RenderAs("admin");
        var grid = Grid(page);

        page.Markup.Should().Contain("Tax Codes");
        grid.Headers.Select(h => h.Title).Should().ContainInOrder("Tax Code", "Name (English)", "Tax Kind", "Rate (%)", "In Use");
        grid.Column("taxKind").Should().Equal("No Tax", "VAT Standard");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null && System.Text.RegularExpressions.Regex.IsMatch(id, "^tax-code(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<TaxCode> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<TaxCode>();
        page.WaitForAssertion(() => Grid(page).Rows.Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<TaxCodeRow> Grid(IRenderedComponent<TaxCode> page) => page.DataGrid<TaxCodeRow, TaxCode>("tax-code-grid");

    /// <summary>
    /// A KR company (NONE, VAT10 used by documents) or a US company (NONE, NY in the NYC area); languages ko then en. US tax
    /// areas NYC (7) and LA (8).
    /// </summary>
    private sealed class FakeTaxApi : HttpMessageHandler
    {
        public string Country { get; set; } = "KR";

        public int TaxAreaSearches { get; private set; }

        public List<BatchRequest<TaxCodeSaveRow, TaxCodeKey>> Saved { get; } = [];

        public (HttpStatusCode Status, string Body)? SaveProblem { get; set; }

        private IReadOnlyList<TaxCodeDto> Codes => Country == "US"
            ?
            [
                new(1, "NONE", "No tax", new Dictionary<string, string> { ["en"] = "No tax" }, "NONE", 0, null, null, false, true, false, Read),
                new(3, "NY", "New York", new Dictionary<string, string> { ["en"] = "New York" }, "SALES_TAX", 0, 7, "NYC", false, true, true, Read),
            ]
            :
            [
                new(1, "NONE", "세금 없음", new Dictionary<string, string> { ["en"] = "No tax", ["ko"] = "세금 없음" }, "NONE", 0, null, null, false, true, false, Read),
                new(2, "VAT10", "과세 10%", new Dictionary<string, string> { ["en"] = "VAT 10%", ["ko"] = "과세 10%" }, "VAT_STANDARD", 10, null, null, false, true, true, Read),
            ];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/" + LocalizationRoutes.Base)
            {
                var method = Country == "US" ? "SALES_TAX" : "VAT";
                return Json(new LocalizationDto(Country, "USD", "en", "UTC", method, "yyyy-MM-dd", "DOCUMENT", [new("ko", 1), new("en", 2)], [], [], []));
            }
            if (path == "/" + TaxAreaRoutes.Base)
            {
                TaxAreaSearches++;
                return Json<IReadOnlyList<TaxAreaSummaryDto>>(
                [
                    new(8, "LA", "Los Angeles County", "CA", new DateOnly(2026, 1, 1), 9.5m),
                    new(7, "NYC", "New York City", "NY", new DateOnly(2026, 1, 1), 8.875m),
                ]);
            }
            if (path == "/" + TaxCodeRoutes.Batch && request.Method == HttpMethod.Post)
            {
                if (SaveProblem is { } problem)
                {
                    return new HttpResponseMessage(problem.Status) { Content = new StringContent(problem.Body, null, "application/problem+json") };
                }
                Saved.Add((await request.Content!.ReadFromJsonAsync<BatchRequest<TaxCodeSaveRow, TaxCodeKey>>(cancellationToken))!);
                return Json(Codes);
            }
            return path == "/" + TaxCodeRoutes.Base ? Json(Codes) : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
