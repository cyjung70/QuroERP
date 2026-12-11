using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Pages.Bc.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Exchange rate screen /bc/exchange-rate (BC-UC-024, TASK-BC-048) against a fake localization and exchange rate API.</summary>
public class ExchangeRateScreenTests : BunitContext
{
    private static readonly DateTimeOffset Read = new(2026, 11, 5, 0, 0, 0, TimeSpan.Zero);

    // 2026-12-07 03:00 UTC is still 2026-12-06 in New York, the company time zone
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 3, 0, 0, TimeSpan.Zero);

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public ExchangeRateScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddSingleton<IQuroConfirm>(new FakeConfirm());
        Services.AddSingleton<TimeProvider>(new FixedClock());
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(Configure);
        Services.AddHttpClient<ExchangeRateApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        // Screens ask IScreenAccess, which reads the role from this test authorization (security.md "화면 쓰기 권한")
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "SD-UT-908"), Trait("Id", "BC-UC-024-T07")]
    public void Open_ListsTheLastYear_InTheCompanyTimeZone_WithTheSpecColumns()
    {
        var page = RenderAs("admin");

        page.WaitForAssertion(() => Grid(page).Column("currencyCode").Should().Equal("IDR", "KRW", "KRW"));
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("일자", "통화", "환율 (기준 통화)");
        // Small rates keep their decimals (SD-BR-907, up to 10)
        Grid(page).Column("rate").Should().Equal("0.0000632", "0.00074", "0.000738");
        _api.Reads.Should().Equal("from=2025-12-06&to=2026-12-06");
    }

    [Fact, Trait("Id", "SD-UT-907")]
    public void CurrencySearch_OffersTheCurrenciesInUse_ButNotTheBaseCurrency()
    {
        var page = RenderAs("admin");

        var options = page.FindAll("[data-testid=exchange-rate-search-currency] option").Select(o => o.GetAttribute("value"));

        options.Should().Equal("", "IDR", "KRW");
    }

    [Fact, Trait("Id", "SD-UT-908")]
    public void Search_ByPeriodAndCurrency_SendsThem()
    {
        var page = RenderAs("admin");
        page.WaitForAssertion(() => _api.Reads.Should().HaveCount(1));
        page.Find("[data-testid=exchange-rate-search-from]").Change("2026-11-01");
        page.Find("[data-testid=exchange-rate-search-to]").Change("2026-11-30");
        page.Find("[data-testid=exchange-rate-search-currency]").Change("KRW");

        page.Find("[data-testid=exchange-rate-toolbar-search]").Click();

        page.WaitForAssertion(() => _api.Reads.Should().HaveCount(2));
        _api.Reads[1].Should().Be("from=2026-11-01&to=2026-11-30&currencyCode=KRW");
    }

    [Fact, Trait("Id", "BC-UC-024-T03"), Trait("Id", "BC-UC-024-T06"), Trait("Id", "SD-UT-908")]
    public void AddChangeAndDelete_AreSavedTogether()
    {
        var page = Opened(RenderAs("admin"));

        Grid(page).Edit(0, "rate", "0.0000651").Should().BeTrue();
        Grid(page).Select(2);
        page.Find("[data-testid=exchange-rate-toolbar-mark-delete]").Click();
        page.Find("[data-testid=exchange-rate-toolbar-add-row]").Click();
        Grid(page).Edit(3, "currencyCode", "krw").Should().BeTrue();
        Grid(page).Edit(3, "rate", "0.000731").Should().BeTrue();

        page.Find("[data-testid=exchange-rate-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=exchange-rate-message]").TextContent.Should().Be("저장했습니다."));
        var (query, request) = _api.Saved.Should().ContainSingle().Subject;
        query.Should().Be("from=2025-12-06&to=2026-12-06");
        // A new row is for the company's today
        request.Added.Should().Equal(new ExchangeRateSaveRow(null, new DateOnly(2026, 12, 6), "KRW", 0.000731m, null));
        request.Updated.Should().Equal(new ExchangeRateSaveRow(1, new DateOnly(2026, 12, 1), "IDR", 0.0000651m, Read));
        request.Deleted.Should().Equal(new ExchangeRateKey(3, Read));
    }

    [Theory, Trait("Id", "BC-UC-024-T01"), Trait("Id", "BC-UC-024-T05"), Trait("Id", "SD-UT-906"), Trait("Id", "SD-UT-907")]
    [InlineData("""{"status":422,"code":"SD-E-906","args":["2026-12-01","KRW"]}""", "2026-12-01 KRW 환율이 이미 있습니다.")]
    [InlineData("""{"status":422,"code":"SD-E-907","args":["2026-12-01","KRW"]}""", "2026-12-01 KRW 환율을 저장할 수 없습니다.")]
    public void RejectedRow_IsNamedInTheMessage_AndSelected_AndTheGridKeepsTheChanges(string problem, string message)
    {
        _api.SaveProblem = (HttpStatusCode.UnprocessableEntity, problem);
        var page = Opened(RenderAs("admin"));
        Grid(page).Edit(2, "rateDt", "2026-12-01").Should().BeTrue();
        Grid(page).Select(0);

        page.Find("[data-testid=exchange-rate-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=exchange-rate-message]").TextContent.Should().StartWith(message));
        var data = page.FindComponent<QuroMultiGrid<ExchangeRateRow>>().Instance.Data;
        data.GetItem(data.CurrentRowKey!.Value).Id.Should().Be(3);
    }

    [Fact]
    public void StaleRow_Shows409Message()
    {
        _api.SaveProblem = (HttpStatusCode.Conflict, """{"status":409,"code":"Common-E-004"}""");
        var page = Opened(RenderAs("admin"));
        Grid(page).Edit(0, "rate", "0.00007");

        page.Find("[data-testid=exchange-rate-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=exchange-rate-message]").TextContent
            .Should().Be("다른 사용자가 먼저 수정했습니다. 다시 조회한 뒤 저장하세요."));
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public void UserWithoutFullAccess_CanOnlyRead()
    {
        var page = Opened(RenderAs("user"));
        Grid(page).Select(0);

        page.Find("[data-testid=exchange-rate-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=exchange-rate-toolbar-add-row]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=exchange-rate-toolbar-mark-delete]").HasAttribute("disabled").Should().BeTrue();
        Grid(page).Edit(0, "rate", "9").Should().BeFalse();
        _api.Saved.Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheEnglishTitleAndColumns()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = Opened(RenderAs("admin"));

        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("Date", "Currency", "Rate (base currency)");
        page.Markup.Should().Contain("Exchange Rates");
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<ExchangeRate> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<ExchangeRate>();
        page.WaitForElement("[data-testid=exchange-rate-search-from]");
        return page;
    }

    private static IRenderedComponent<ExchangeRate> Opened(IRenderedComponent<ExchangeRate> page)
    {
        page.WaitForAssertion(() => Grid(page).Column("currencyCode").Should().HaveCount(3));
        return page;
    }

    private static DataGridPage<ExchangeRateRow> Grid(IRenderedComponent<ExchangeRate> page) =>
        page.DataGrid<ExchangeRateRow, ExchangeRate>("exchange-rate-grid");

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Base currency USD with IDR and KRW in use; three rates on 2026-12-01 and 2026-11-30.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly List<ExchangeRateDto> Rates =
        [
            new(1, new DateOnly(2026, 12, 1), "IDR", 0.0000632m, Read),
            new(2, new DateOnly(2026, 12, 1), "KRW", 0.00074m, Read),
            new(3, new DateOnly(2026, 11, 30), "KRW", 0.000738m, Read),
        ];

        public List<string> Reads { get; } = [];

        public List<(string Query, BatchRequest<ExchangeRateSaveRow, ExchangeRateKey> Request)> Saved { get; } = [];

        public (HttpStatusCode Status, string Body)? SaveProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = request.RequestUri.Query.TrimStart('?');
            if (path == "/" + LocalizationRoutes.Base)
            {
                return Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "DOCUMENT", [new("en", 1)],
                    [new("IDR", "Rupiah", 2, "ID"), new("KRW", "Won", 0, "KR"), new("USD", "US Dollar", 2, "US")], [], []));
            }
            if (path == "/" + ExchangeRateRoutes.Batch)
            {
                if (SaveProblem is { } problem)
                {
                    return new HttpResponseMessage(problem.Status) { Content = new StringContent(problem.Body, null, "application/problem+json") };
                }
                var body = await request.Content!.ReadFromJsonAsync<BatchRequest<ExchangeRateSaveRow, ExchangeRateKey>>(cancellationToken);
                Saved.Add((query, body!));
                return Json(Rates);
            }
            if (path != "/" + ExchangeRateRoutes.Base)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            Reads.Add(query);
            return Json(Rates);
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
