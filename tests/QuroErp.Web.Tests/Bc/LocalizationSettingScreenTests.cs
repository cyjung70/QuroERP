using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Localization setting screen /bc/localization-setting (BC-UC-027, TASK-BC-054) against a fake localization setting API.</summary>
public class LocalizationSettingScreenTests : BunitContext
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset Version = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly FakeSettingApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public LocalizationSettingScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddScoped<CompanyDateFormat>();
        Services.AddSingleton<IQuroConfirm>(new FakeConfirm());
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(http => http.BaseAddress = new Uri("http://api.test"));
        Services.AddHttpClient<LocalizationApiClient>(http => http.BaseAddress = new Uri("http://api.test"))
            .ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "BC-UC-027-WT-01"), Trait("Rule", "BC-BR-439")]
    public void Open_KrCompany_ShowsTheDefaultsTaxAndTheThreeGrids()
    {
        var page = RenderAs("admin");

        page.Field("localization-setting-header-country-code").Value.Should().Be("KR");
        page.Field("localization-setting-header-country-code").IsReadOnly.Should().BeTrue();
        page.Field("localization-setting-header-base-currency-code").Value.Should().Be("KRW");
        page.Field("localization-setting-header-base-currency-code").IsReadOnly.Should().BeTrue();
        page.Field("localization-setting-header-default-lang-code").Selected.Should().BeEquivalentTo("ko");
        page.Field("localization-setting-header-time-zone").Selected.Should().BeEquivalentTo("Asia/Seoul");
        page.Field("localization-setting-header-date-format").Selected.Should().BeEquivalentTo("yyyy-MM-dd");
        page.Field("localization-setting-header-date-format").Options.Select(o => o.Code)
            .Should().BeEquivalentTo(["yyyy-mm-dd", "mm/dd/yyyy", "dd/mm/yyyy"]);
        page.Find("[data-testid=localization-setting-header-tax-calc-mode-document]").HasAttribute("checked").Should().BeTrue();
        // BC-BR-550: the VAT included default is a KR field
        page.FindAll("[data-testid=localization-setting-header-tax-included-default]").Should().ContainSingle();
        page.FindAll("[data-testid=localization-setting-languages] tbody tr").Should().HaveCount(3);
        // BC-BR-401: en is always in use
        page.Find("[data-testid=localization-setting-language-en-use-yn]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=localization-setting-language-sw-use-yn]").HasAttribute("disabled").Should().BeFalse();
        page.FindAll("[data-testid=localization-setting-country-decimals] tbody tr").Should().HaveCount(4);
        page.FindAll("[data-testid=localization-setting-module-decimals] tbody tr").Should().HaveCount(2);
        page.Find("[data-testid=localization-setting-toolbar-save]").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Id", "BC-UC-027-T08"), Trait("Rule", "BC-BR-549")]
    public void Open_UsCompany_HasNoVatIncludedDefault_AndSavesItFalse()
    {
        _api.Setting = _api.Setting with
        {
            CountryCode = "US",
            BaseCurrencyCode = "USD",
            DefaultLangCode = "en",
            TimeZone = "America/New_York",
            DateFormat = "MM/dd/yyyy",
        };
        var page = RenderAs("admin");
        page.Field("localization-setting-header-country-code").Value.Should().Be("US");
        page.FindAll("[data-testid=localization-setting-header-tax-included-default]").Should().BeEmpty();

        page.Find("[data-testid=localization-setting-toolbar-save]").Click();

        page.WaitForAssertion(() => _api.Updates.Should().ContainSingle());
        _api.Updates[0].TaxIncludedDefault.Should().BeFalse();
        _api.Updates[0].DateFormat.Should().Be("MM/dd/yyyy");
    }

    [Theory, Trait("Id", "BC-UC-027-T06"), Trait("Rule", "BC-BR-438"), Trait("Rule", "BC-BR-426")]
    [InlineData("yyyy-MM-dd", "2026-12-07")]
    [InlineData("MM/dd/yyyy", "12/07/2026")]
    [InlineData("dd/MM/yyyy", "07/12/2026")]
    public void Save_DateFormat_IsSent_AndTheScreensUseIt(string dateFormat, string shown)
    {
        var page = RenderAs("admin");
        page.Field("localization-setting-header-date-format").Change(dateFormat);

        page.Find("[data-testid=localization-setting-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=localization-setting-message]").TextContent.Should().Be("저장했습니다."));
        var request = _api.Updates.Should().ContainSingle().Subject;
        request.DateFormat.Should().Be(dateFormat);
        (request.DefaultLangCode, request.TimeZone, request.TaxCalcMode).Should().Be(("ko", "Asia/Seoul", "DOCUMENT"));
        request.UpdatedAt.Should().Be(Version);
        // Every date input and column of this session now uses the saved format
        var format = Services.GetRequiredService<CompanyDateFormat>();
        format.Format.Should().Be(dateFormat);
        DisplayCulture.FormatDate(new DateOnly(2026, 12, 7), format.Culture).Should().Be(shown);
    }

    [Fact, Trait("Id", "BC-UC-027-T07"), Trait("Rule", "BC-BR-550")]
    public void Save_KrVatIncludedDefaultAndGrids_SendsEveryRow()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=localization-setting-header-tax-included-default]").Change(true);
        page.Find("[data-testid=localization-setting-language-sw-use-yn]").Change(true);
        page.Field("localization-setting-country-decimal-us-sd-unit-price-decimals").Change("3");
        page.Field("localization-setting-header-tax-calc-mode-line").Change("LINE");

        page.Find("[data-testid=localization-setting-toolbar-save]").Click();

        page.WaitForAssertion(() => _api.Updates.Should().ContainSingle());
        var request = _api.Updates[0];
        request.TaxIncludedDefault.Should().BeTrue();
        request.TaxCalcMode.Should().Be("LINE");
        request.Languages.Should().Contain(new LanguageSettingDto("sw", true));
        request.CountryDecimals.Should().Contain(new CountryDecimalDto("US", "SD", 3));
        request.DecimalSettings.Should().Equal(new DecimalSettingDto("MM", 2, "HALF_UP"), new DecimalSettingDto("SD", 0, "HALF_UP"));
    }

    [Fact, Trait("Id", "BC-UC-027-T08"), Trait("Rule", "BC-BR-549")]
    public void Save_Rejected_ShowsTheMessage()
    {
        var page = RenderAs("admin");
        _api.UpdateProblem = (HttpStatusCode.BadRequest, """{"status":400,"code":"BC-E-438","args":["yyyy/MM/dd"]}""");

        page.Find("[data-testid=localization-setting-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=localization-setting-message]").TextContent
            .Should().Contain("yyyy/MM/dd"));
        Services.GetRequiredService<CompanyDateFormat>().Format.Should().BeNull();
    }

    [Fact, Trait("Id", "BC-UT-427"), Trait("Rule", "BC-BR-427")]
    public void WithoutWriteAccess_EveryInputIsReadOnly_AndThereIsNoSave()
    {
        var page = RenderAs("user");

        page.Field("localization-setting-header-date-format").IsReadOnly.Should().BeTrue();
        page.Field("localization-setting-header-default-lang-code").IsReadOnly.Should().BeTrue();
        page.Field("localization-setting-header-time-zone").IsReadOnly.Should().BeTrue();
        page.Find("[data-testid=localization-setting-language-sw-use-yn]").HasAttribute("disabled").Should().BeTrue();
        page.Field("localization-setting-country-decimal-us-sd-unit-price-decimals").IsReadOnly.Should().BeTrue();
        page.Find("[data-testid=localization-setting-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        _api.Updates.Should().BeEmpty();
    }

    private IRenderedComponent<LocalizationSetting> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        var principal = WebAuthClaims.CreatePrincipal(sessionId, new LoginResponse(
            "t", DateTimeOffset.UtcNow, "kim", "Kim", role, false, "ko", CompanyCode: "MAIN"));
        _auth.SetClaims([.. principal.Claims.Where(c => c.Type is not (WebAuthClaims.Name or WebAuthClaims.Role))]);
        var page = Render<LocalizationSetting>();
        page.WaitForAssertion(() => page.Field("localization-setting-header-country-code").Value.Should().NotBeNullOrEmpty());
        return page;
    }

    /// <summary>A KR company's setting; PUT answers with the requested values or the set problem.</summary>
    private sealed class FakeSettingApi : HttpMessageHandler
    {
        public LocalizationSettingDto Setting { get; set; } = new(
            "KR", "KRW", "ko", "DOCUMENT",
            [new("en", true), new("ko", true), new("sw", false)],
            [new("KR", "MM", 2), new("KR", "SD", 0), new("US", "MM", 4), new("US", "SD", 2)],
            [new("MM", 2, "HALF_UP"), new("SD", 0, "HALF_UP")],
            Version, "Asia/Seoul", "yyyy-MM-dd", false);

        public List<UpdateLocalizationSettingRequest> Updates { get; } = [];

        public (HttpStatusCode Status, string Body)? UpdateProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath != "/" + LocalizationRoutes.Setting)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            if (request.Method == HttpMethod.Get)
            {
                return Json(Setting);
            }
            var update = (await request.Content!.ReadFromJsonAsync<UpdateLocalizationSettingRequest>(Web, cancellationToken))!;
            Updates.Add(update);
            if (UpdateProblem is { } problem)
            {
                return new HttpResponseMessage(problem.Status)
                {
                    Content = new StringContent(problem.Body, System.Text.Encoding.UTF8, "application/problem+json"),
                };
            }
            Setting = Setting with
            {
                DefaultLangCode = update.DefaultLangCode!,
                TimeZone = update.TimeZone!,
                DateFormat = update.DateFormat!,
                TaxIncludedDefault = update.TaxIncludedDefault ?? false,
                TaxCalcMode = update.TaxCalcMode,
                Languages = update.Languages,
                CountryDecimals = update.CountryDecimals,
                DecimalSettings = update.DecimalSettings,
                UpdatedAt = Setting.UpdatedAt.AddMinutes(1),
            };
            return Json(Setting);
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value, options: Web) };
    }
}
