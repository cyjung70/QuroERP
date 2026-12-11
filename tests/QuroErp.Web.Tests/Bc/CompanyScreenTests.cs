using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.BusinessPlaces;
using QuroErp.Contracts.Bc.Companies;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Mm.Inventory;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Companies;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Pages.Bc.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Inventory;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Company screen /bc/company (BC-UC-007, TASK-BC-014) against a fake company, settings and localization API.</summary>
public class CompanyScreenTests : BunitContext
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly FakeCompanyApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public CompanyScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddSingleton<IQuroConfirm>(_confirm);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(http => http.BaseAddress = new Uri("http://api.test"));
        Services.AddHttpClient<CompanyApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<BusinessPlaceApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<AuthSettingApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<InventorySettingApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        // Screens ask IScreenAccess, which reads the role from this test authorization (security.md "화면 쓰기 권한")
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "BC-UT-301")]
    public void Open_LoadsTheCompany_WithNoNewOrDeleteButton()
    {
        var page = RenderAs("admin");

        Value(page, "company-header-name").Should().Be("Quro");
        Selected(page, "company-header-country-code").Should().BeEquivalentTo("US");
        Selected(page, "company-header-base-currency-code").Should().BeEquivalentTo("USD");
        // BC-BR-316: three default billing flows, labelled with Common.BillingFlow.*
        page.Find("[data-testid=company-header-default-billing-flow-ship_and_bill]").HasAttribute("checked").Should().BeTrue();
        page.FindAll("[data-testid=company-header-default-billing-flow] label").Select(l => l.TextContent.Trim())
            .Should().Equal("출하와 같이 청구", "출하 뒤 따로 청구", "청구 뒤 출하");
        page.FindAll("[role=toolbar] button").Select(b => b.GetAttribute("data-testid"))
            .Should().Equal("company-toolbar-search", "company-toolbar-save");
    }

    [Fact, Trait("Id", "CORE-050-WT-03")]
    public void Open_ShowsTheFourAuditValuesOfTheCompany()
    {
        var page = RenderAs("admin");

        page.WaitForAssertion(() => page.FindAll("[data-testid=company-audit] dd").Select(d => d.TextContent)
            .Should().Equal(AuditTimes.Shown("setup", "kim")));
    }

    [Fact, Trait("Id", "BC-UC-007-T01")]
    public void Save_PutsTheChangesWithUpdatedAt_AndKeepsTheNameEditable()
    {
        var page = RenderAs("admin");
        page.Field("company-header-name").Change("Quro Inc");
        page.Field("company-header-represent").Change("김");
        page.Field("company-header-default-billing-flow-bill_then_ship").Change("BILL_THEN_SHIP");

        page.Find("[data-testid=company-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-message]").TextContent.Should().Be("저장했습니다."));
        var request = _api.CompanyUpdates.Should().ContainSingle().Subject;
        request.Should().BeEquivalentTo(new
        {
            Name = "Quro Inc",
            Represent = "김",
            DefaultBillingFlow = "BILL_THEN_SHIP",
            CountryCode = "US",
            UpdatedAt = AuditTimes.Updated,
        });
        // BC-BR-302: the name is not a key
        page.Field("company-header-name").IsReadOnly.Should().BeFalse();
    }

    [Fact, Trait("Id", "BC-UT-439"), Trait("Rule", "BC-BR-439")]
    public void DefaultLanguageAndTimeZone_AreReadOnly_WithALinkToTheLocalizationSetting_AndAreNotSaved()
    {
        var page = RenderAs("admin");
        Selected(page, "company-header-time-zone").Should().BeEquivalentTo("America/New_York");
        Selected(page, "company-header-default-lang-code").Should().BeEquivalentTo("en");
        page.Field("company-header-time-zone").IsReadOnly.Should().BeTrue();
        page.Field("company-header-default-lang-code").IsReadOnly.Should().BeTrue();
        page.Find("[data-testid=company-localization-setting-link]").GetAttribute("href").Should().Be("/bc/localization-setting");

        page.Find("[data-testid=company-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-message]").TextContent.Should().Be("저장했습니다."));
        var request = _api.CompanyUpdates.Should().ContainSingle().Subject;
        (request.TimeZone, request.DefaultLangCode).Should().Be(((string?)null, (string?)null));
    }
    [Fact, Trait("Id", "BC-UC-007-T02")]
    public void SaveWithoutName_ShowsRequiredMessage_AndDoesNotPut()
    {
        var page = RenderAs("admin");
        page.Field("company-header-name").Change("");

        page.Find("[data-testid=company-toolbar-save]").Click();

        page.Find("[data-testid=company-message]").TextContent.Should().Be("회사 이름을(를) 입력하세요.");
        _api.CompanyUpdates.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-007-T03")]
    public void SaveAfterSomeoneElseSaved_Shows409Message()
    {
        var page = RenderAs("admin");
        _api.UpdateProblem = (HttpStatusCode.Conflict, """{"status":409,"code":"Common-E-004"}""");

        page.Find("[data-testid=company-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-message]").TextContent
            .Should().Be("다른 사용자가 먼저 수정했습니다. 다시 조회한 뒤 저장하세요."));
    }

    [Fact, Trait("Id", "BC-UC-007-T04")]
    public void SaveWithAnUnknownCurrency_Shows422Message()
    {
        var page = RenderAs("admin");
        _api.UpdateProblem = (HttpStatusCode.UnprocessableEntity, """{"status":422,"code":"BC-E-312","args":["XYZ"]}""");

        page.Find("[data-testid=company-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-message]").TextContent.Should().Contain("XYZ"));
    }

    [Fact, Trait("Id", "BC-UT-303")]
    public void FieldError_ShowsTheFieldLabel()
    {
        var page = RenderAs("admin");
        _api.UpdateProblem = (HttpStatusCode.UnprocessableEntity, """{"status":422,"code":"BC-E-303","args":["Email"]}""");

        page.Find("[data-testid=company-toolbar-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-message]").TextContent
            .Should().Be("이메일 값이 너무 길거나 형식이 올바르지 않습니다."));
    }

    [Fact, Trait("Id", "BC-UT-315"), Trait("Rule", "BC-BR-315")]
    public void CompanyForm_HasNoSupplierFields_TheBusinessPlaceAreaHasThem()
    {
        var page = RenderAs("admin");

        page.FindAll("[data-testid^=company-header-register-no], [data-testid^=company-header-business-]").Should().BeEmpty();
        Value(page, "company-business-place-business-place-code").Should().Be("MAIN");
        page.Field("company-business-place-business-place-code").IsReadOnly.Should().BeTrue();
        Value(page, "company-business-place-business-reg-no").Should().Be("1234567890");
    }

    [Fact, Trait("Id", "CORE-046-WT-01"), Trait("Rule", "BC-BR-320")]
    public void BusinessPlace_SavesOnItsOwn_WithUpdatedAt()
    {
        var page = RenderAs("admin");
        page.Field("company-business-place-ceo-name").Change("김대표");
        page.Field("company-business-place-business-item").Change("소프트웨어");

        page.Find("[data-testid=company-business-place-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-settings-message]").TextContent.Should().Be("저장했습니다."));
        _api.PlaceUpdates.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            BusinessPlaceName = "Quro",
            CeoName = "김대표",
            BusinessItem = "소프트웨어",
            UseYn = true,
            UpdatedAt = DateTimeOffset.UnixEpoch,
        });
        _api.CompanyUpdates.Should().BeEmpty("the toolbar save is the company's only");
        Form(page).IsDirty.Should().BeFalse();
    }

    [Fact, Trait("Id", "CORE-046-WT-02"), Trait("Rule", "BC-BR-320")]
    public void KrBusinessPlace_NeedsTheRegistrationNumber()
    {
        _api.CountryCode = "KR";
        var page = RenderAs("admin");
        page.Field("company-business-place-business-reg-no").Change("");

        page.Find("[data-testid=company-business-place-save]").Click();

        page.Find("[data-testid=company-settings-message]").TextContent.Should().Be("사업자등록번호을(를) 입력하세요.");
        _api.PlaceUpdates.Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-046-WT-03"), Trait("Rule", "BC-BR-320")]
    public void BusinessPlaceFieldError_ShowsTheFieldLabel()
    {
        var page = RenderAs("admin");
        _api.UpdateProblem = (HttpStatusCode.UnprocessableEntity, """{"status":422,"code":"BC-E-320","args":["SubBusinessNo"]}""");

        page.Find("[data-testid=company-business-place-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-settings-message]").TextContent.Should().StartWith("종사업장번호 값을 확인하세요."));
    }

    [Fact, Trait("Id", "BC-UT-317")]
    public void UnsavedBusinessPlaceChanges_GuardLeavingTheScreen()
    {
        var page = RenderAs("admin");

        page.Field("company-business-place-tel-no").Change("02-111-1111");

        Form(page).IsDirty.Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-305")]
    public void UserWithoutFullAccess_CanOnlyRead()
    {
        _api.HasLogo = true;
        var page = RenderAs("user");

        // Blocked buttons stay on the bar, disabled (screen-templates.md 0)
        page.FindAll("[role=toolbar] button:not([disabled])").Select(b => b.GetAttribute("data-testid")).Should().Equal("company-toolbar-search");
        page.Find("[data-testid=company-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        page.Field("company-header-name").IsReadOnly.Should().BeTrue();
        page.Field("company-header-country-code").IsReadOnly.Should().BeTrue();
        page.Find("[data-testid=company-security-lockout-minutes]").HasAttribute("readonly").Should().BeTrue();
        page.Find("[data-testid=company-security-auto-login-enabled]").HasAttribute("disabled").Should().BeTrue();
        page.FindAll("[data-testid=company-logo-delete], [data-testid=company-logo-upload], [data-testid=company-security-save], [data-testid=company-inventory-save], [data-testid=company-business-place-save]")
            .Should().BeEmpty();
        page.Field("company-business-place-business-place-name").IsReadOnly.Should().BeTrue();
        page.FindAll("[data-testid^=company-inventory-mode-], [data-testid^=company-inventory-over-receipt-]").Should().BeEmpty();
        page.Find("[data-testid=company-inventory-allow-cost-adjustment-edit]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[aria-labelledby=inventory-setting-title]").TextContent.Should().Contain("초과 입고").And.Contain("허용 안 함");
    }

    [Fact, Trait("Id", "MM-UT-102"), Trait("Id", "MM-UT-420")]
    public void InventorySettings_SaveAnyChangedValue_AndOnlyWhenChanged()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=company-inventory-save]").HasAttribute("disabled").Should().BeTrue();

        page.Find("[data-testid=company-inventory-mode-allow_in_month]").Change(NegativeStockModes.AllowInMonth);
        page.Find("[data-testid=company-inventory-save]").HasAttribute("disabled").Should().BeFalse();
        page.Find("[data-testid=company-inventory-mode-deny]").Change(NegativeStockModes.Deny);
        page.Find("[data-testid=company-inventory-save]").HasAttribute("disabled").Should().BeTrue();

        page.Find("[data-testid=company-inventory-over-receipt-warn]").Change(OverReceiptModes.Warn);
        Form(page).IsDirty.Should().BeTrue();
        page.Find("[data-testid=company-inventory-allow-cost-adjustment-edit]").Change(true);
        page.Find("[data-testid=company-inventory-save]").Click();

        page.WaitForAssertion(() => _api.SettingUpdates.Should().ContainSingle().Which.Should().Be(
            new UpdateInventorySettingRequest(NegativeStockModes.Deny, OverReceiptModes.Warn, true, DateTimeOffset.UnixEpoch)));
        page.WaitForAssertion(() => page.Find("[data-testid=company-inventory-save]").HasAttribute("disabled").Should().BeTrue());
        Form(page).IsDirty.Should().BeFalse();
    }

    [Fact, Trait("Id", "BC-UT-306")]
    public void DeleteLogo_AfterConfirming_DeletesIt()
    {
        _api.HasLogo = true;
        var page = RenderAs("admin");
        page.WaitForElement("img.company-logo");

        page.Find("[data-testid=company-logo-delete]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-settings-message]").TextContent.Should().Be("삭제했습니다."));
        _confirm.Questions.Should().ContainSingle();
        _api.Requests.Should().Contain(r => r.Method == HttpMethod.Delete && r.RequestUri!.AbsolutePath == "/" + CompanyRoutes.Logo);
        page.FindAll("img.company-logo").Should().BeEmpty();
        page.Find("[data-testid=company-logo-delete]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-309")]
    public void SecuritySave_PutsTheValuesWithUpdatedAt()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=company-security-lockout-minutes]").Change("15");
        page.Find("[data-testid=company-security-password-reset-mode-email]").Change("EMAIL");

        page.Find("[data-testid=company-security-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-settings-message]").TextContent.Should().Be("저장했습니다."));
        _api.SecurityUpdates.Should().ContainSingle().Which.Should().Be(
            Security with { LockoutMinutes = 15, PasswordResetMode = "EMAIL" });
        _confirm.Questions.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-309")]
    public void SecurityValueOutOfRange_ShowsTheFieldLabel()
    {
        var page = RenderAs("admin");
        _api.UpdateProblem = (HttpStatusCode.UnprocessableEntity, """{"status":422,"code":"BC-E-309","args":["LockoutMinutes"]}""");

        page.Find("[data-testid=company-security-save]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-settings-message]").TextContent
            .Should().Be("잠금 시간 (분, 1~1440) 값이 허용 범위를 벗어났습니다."));
    }

    [Fact, Trait("Id", "BC-UT-309")]
    public void SecurityWithAnEmptyNumber_ShowsRequiredMessage_AndDoesNotPut()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=company-security-password-min-length]").Change("");

        page.Find("[data-testid=company-security-save]").Click();

        page.Find("[data-testid=company-settings-message]").TextContent.Should().Be("비밀번호 최소 길이 (8~128)을(를) 입력하세요.");
        _api.SecurityUpdates.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-310")]
    public void TurningAutoLoginOff_AsksFirst()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=company-security-auto-login-enabled]").Change(false);
        _confirm.Answer = false;

        page.Find("[data-testid=company-security-save]").Click();

        _confirm.Questions.Should().ContainSingle().Which.Should().Contain("자동 로그인");
        _api.SecurityUpdates.Should().BeEmpty();

        _confirm.Answer = true;
        page.Find("[data-testid=company-security-save]").Click();

        page.WaitForAssertion(() => _api.SecurityUpdates.Should().ContainSingle().Which.AutoLoginEnabled.Should().BeFalse());
    }

    [Fact, Trait("Id", "BC-UT-317")]
    public void ToolbarSave_WithAnUnsavedSection_AsksFirst_AndSavesTheCompanyOnly()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=company-security-lockout-minutes]").Change("15");
        _confirm.Answer = false;

        page.Find("[data-testid=company-toolbar-save]").Click();

        _confirm.Questions.Should().ContainSingle().Which.Should().Contain("다른 영역");
        _api.CompanyUpdates.Should().BeEmpty();

        _confirm.Answer = true;
        page.Find("[data-testid=company-toolbar-save]").Click();

        page.WaitForAssertion(() => _api.CompanyUpdates.Should().ContainSingle());
        _api.SecurityUpdates.Should().BeEmpty();
        Value(page, "company-security-lockout-minutes").Should().Be("15");
        Form(page).IsDirty.Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-317")]
    public void Search_WithAnUnsavedSection_AsksFirst_AndReadsTheSectionsAgain()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=company-inventory-mode-allow_in_month]").Change(NegativeStockModes.AllowInMonth);
        _confirm.Answer = false;

        page.Find("[data-testid=company-toolbar-search]").Click();

        _confirm.Questions.Should().ContainSingle().Which.Should().StartWith("저장하지 않은 변경 내용이 있습니다.");
        page.Find("[data-testid=company-inventory-mode-allow_in_month]").HasAttribute("checked").Should().BeTrue();

        _confirm.Answer = true;
        page.Find("[data-testid=company-toolbar-search]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-inventory-mode-deny]").HasAttribute("checked").Should().BeTrue());
        Form(page).IsDirty.Should().BeFalse();
    }

    [Fact, Trait("Id", "BC-UT-317")]
    public void UnsavedSectionChanges_GuardLeavingTheScreen_UntilSaved()
    {
        var page = RenderAs("admin");
        Form(page).IsDirty.Should().BeFalse();

        page.Find("[data-testid=company-security-allow-concurrent-login]").Change(false);

        Form(page).IsDirty.Should().BeTrue();

        page.Find("[data-testid=company-security-save]").Click();

        page.WaitForAssertion(() => Form(page).IsDirty.Should().BeFalse());
    }

    [Fact, Trait("Id", "CORE-101-WT-01"), Trait("Rule", "BC-BR-305")]
    public void CompanyManagement_IsShownWithFullAccessOnly()
    {
        var admin = RenderAs("admin");
        admin.WaitForAssertion(() => admin.FindAll("[data-testid^=company-management-row-]").Select(r => r.TextContent.Trim())
            .Should().ContainSingle().Which.Should().StartWith("MAIN"));

        var user = RenderAs("user");
        user.FindAll("[data-testid=company-management]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-101-WT-02"), Trait("Rule", "BC-BR-301")]
    public void CreateCompany_WithoutRequiredValues_ShowsTheMessage_AndDoesNotPost()
    {
        var page = RenderAs("admin");
        page.Field("company-management-company-code").Change("KRCO");

        page.Find("[data-testid=company-management-create]").Click();

        page.Find("[data-testid=company-management-message]").TextContent.Should().Be("회사 이름을(를) 입력하세요.");
        _api.CompanyCreates.Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-101-WT-03"), Trait("Rule", "BC-BR-301")]
    public void CreateCompany_PostsTheValues_ShowsTheTemporaryPasswordOnce_AndReloadsTheList()
    {
        var page = RenderAs("admin");
        page.Field("company-management-company-code").Change("krco");
        page.Field("company-management-name").Change("Quro Korea");
        page.Field("company-management-country-code").Change("KR");
        page.Field("company-management-admin-user-id").Change("admin");

        page.Find("[data-testid=company-management-create]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-management-temp-password]").TextContent.Should().Be("Temp-Pass-1234"));
        page.Find("[data-testid=company-management-created]").TextContent.Should().Contain("KRCO");
        _api.CompanyCreates.Should().ContainSingle().Which.Should().Be(
            new CreateCompanyRequest("krco", "Quro Korea", "KR", null, null, null, "admin"));
        page.FindAll("[data-testid^=company-management-row-]").Should().HaveCount(2);
        page.Field("company-management-company-code").Value.Should().BeNullOrEmpty();

        // The password is not shown again: the next attempt hides it
        page.Find("[data-testid=company-management-create]").Click();
        page.FindAll("[data-testid=company-management-temp-password]").Should().BeEmpty();
    }

    [Theory, Trait("Id", "CORE-101-WT-04"), Trait("Rule", "BC-BR-301")]
    [InlineData(HttpStatusCode.Conflict, "BC-E-301", "MAIN",
        "회사 코드 MAIN은(는) 쓸 수 없습니다. 대문자·숫자·-·_ 10자 이내로, 다른 회사와 겹치지 않게 입력하세요.")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "BC-E-301", "CompanyCode",
        "회사 코드 MAIN은(는) 쓸 수 없습니다. 대문자·숫자·-·_ 10자 이내로, 다른 회사와 겹치지 않게 입력하세요.")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "BC-E-122", "UserId",
        "첫 관리자 ID 값이 올바르지 않습니다. 입력 규칙(필수·길이·형식·사용 중인 역할)을 확인하세요.")]
    public void CreateCompany_Refused_ShowsTheMessageWithTheCodeOrFieldLabel(HttpStatusCode status, string code, string arg, string expected)
    {
        var page = RenderAs("admin");
        _api.CreateProblem = (status, JsonSerializer.Serialize(new { status = (int)status, code, args = new[] { arg } }));
        page.Field("company-management-company-code").Change("main");
        page.Field("company-management-name").Change("Again");
        page.Field("company-management-country-code").Change("US");
        page.Field("company-management-admin-user-id").Change("admin");

        page.Find("[data-testid=company-management-create]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-management-message]").TextContent.Should().Be(expected));
        page.FindAll("[data-testid=company-management-temp-password]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-103-WT-01"), Trait("Rule", "BC-BR-309"), Trait("Rule", "BC-BR-322")]
    public void AdminWhoIsNotASystemAdmin_SeesTheSecuritySettingsReadOnly_AndNoActivationButtons()
    {
        _api.Companies.Add(new(2, "KRCO", "Quro Korea", "KR", false));
        var page = RenderAs("admin", systemAdmin: false);

        page.Find("[data-testid=company-security-lockout-minutes]").HasAttribute("readonly").Should().BeTrue();
        page.Find("[data-testid=company-security-auto-login-enabled]").HasAttribute("disabled").Should().BeTrue();
        page.FindAll("[data-testid=company-security-save]").Should().BeEmpty();
        page.Find("[data-testid=company-security-system-admin-only]").TextContent.Should().Be(
            "보안 설정은 모든 회사에 공통이라 시스템 관리자만 바꿀 수 있습니다.");
        page.WaitForAssertion(() => page.Find("[data-testid=company-management-active-krco]").TextContent.Trim().Should().Be("비활성"));
        page.FindAll("[data-testid^=company-management-deactivate-], [data-testid^=company-management-activate-]").Should().BeEmpty();
        // Saving the company itself is still Full Access (BC-BR-305)
        page.Field("company-header-name").IsReadOnly.Should().BeFalse();
    }

    [Fact, Trait("Id", "CORE-103-WT-02"), Trait("Rule", "BC-BR-323")]
    public void SystemAdmin_DeactivatesAfterConfirming_AndActivatesAgain_ButNotTheSignedInCompany()
    {
        _api.Companies.Add(new(2, "KRCO", "Quro Korea", "KR"));
        var page = RenderAs("admin");
        page.WaitForAssertion(() => page.Find("[data-testid=company-management-active-krco]").TextContent.Trim().Should().Be("사용"));
        page.FindAll("[data-testid=company-management-deactivate-main], [data-testid=company-management-activate-main]").Should().BeEmpty();
        page.FindAll("[data-testid=company-security-save]").Should().ContainSingle();

        page.Find("[data-testid=company-management-deactivate-krco]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-management-active-krco]").TextContent.Trim().Should().Be("비활성"));
        _confirm.Questions.Should().ContainSingle().Which.Should().StartWith("회사 KRCO를 비활성으로 바꿉니다.");
        page.Find("[data-testid=company-management-activate-krco]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-management-active-krco]").TextContent.Trim().Should().Be("사용"));
        _api.ActiveChanges.Should().Equal(("KRCO", false), ("KRCO", true));
        _confirm.Questions.Should().ContainSingle("activating asks nothing");
    }

    [Fact, Trait("Id", "CORE-103-WT-03"), Trait("Rule", "BC-BR-323")]
    public void Deactivate_NotConfirmed_SendsNothing_AndARefusalShowsTheMessage()
    {
        _api.Companies.Add(new(2, "KRCO", "Quro Korea", "KR"));
        var page = RenderAs("admin");
        page.WaitForElement("[data-testid=company-management-deactivate-krco]");
        _confirm.Answer = false;

        page.Find("[data-testid=company-management-deactivate-krco]").Click();

        _api.ActiveChanges.Should().BeEmpty();
        _confirm.Answer = true;
        _api.ActiveProblem = (HttpStatusCode.BadRequest, """{"status":400,"code":"BC-E-323","args":["KRCO"]}""");
        page.Find("[data-testid=company-management-deactivate-krco]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=company-management-message]").TextContent.Should().Be(
            "회사 KRCO은(는) 비활성으로 바꿀 수 없습니다. 로그인한 회사이거나, 시스템 관리자가 있는 마지막 활성 회사입니다."));
    }

    private static readonly AuthSettingDto Security = new(5, 30, true, true, 30, 60, true, 8, 2, 0, 0, "ADMIN_ONLY", DateTimeOffset.UnixEpoch);

    // The admin is the system admin of MAIN unless told otherwise (BC-BR-322)
    private IRenderedComponent<Company> RenderAs(string role, bool systemAdmin = true)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        var principal = WebAuthClaims.CreatePrincipal(sessionId, new LoginResponse(
            "t", DateTimeOffset.UtcNow, "kim", "Kim", role, false, "ko", CompanyCode: "MAIN", IsSystemAdmin: role == "admin" && systemAdmin));
        _auth.SetClaims([.. principal.Claims.Where(c => c.Type is not (WebAuthClaims.Name or WebAuthClaims.Role))]);
        var page = Render<Company>();
        page.WaitForAssertion(() => Value(page, "company-header-name").Should().Be("Quro"));
        page.WaitForElement("[data-testid=company-security-lockout-minutes]");
        return page;
    }

    private static QuroSingleForm<CompanyModel> Form(IRenderedComponent<Company> page) =>
        page.FindComponent<QuroSingleForm<CompanyModel>>().Instance;

    private static string? Value(IRenderedComponent<Company> page, string testId) => page.Field(testId).Value;

    private static string? Selected(IRenderedComponent<Company> page, string testId) => page.Field(testId).Selected;

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>A US company "Quro" with its settings; every update answers with the stored record or the set problem.</summary>
    private sealed class FakeCompanyApi : HttpMessageHandler
    {
        private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        public List<HttpRequestMessage> Requests { get; } = [];

        public List<UpdateCompanyRequest> CompanyUpdates { get; } = [];

        public List<AuthSettingDto> SecurityUpdates { get; } = [];

        public List<UpdateBusinessPlaceRequest> PlaceUpdates { get; } = [];

        public List<UpdateInventorySettingRequest> SettingUpdates { get; } = [];

        public string CountryCode { get; set; } = "US";

        public (HttpStatusCode Status, string Body)? UpdateProblem { get; set; }

        public bool HasLogo { get; set; }

        public List<CompanySummaryDto> Companies { get; } = [new(1, "MAIN", "Quro", "US")];

        public List<CreateCompanyRequest> CompanyCreates { get; } = [];

        public (HttpStatusCode Status, string Body)? CreateProblem { get; set; }

        /// <summary>Deactivations and activations asked for: (code, active).</summary>
        public List<(string Code, bool Active)> ActiveChanges { get; } = [];

        public (HttpStatusCode Status, string Body)? ActiveProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Put && UpdateProblem is { } problem)
            {
                return new HttpResponseMessage(problem.Status) { Content = new StringContent(problem.Body, null, "application/problem+json") };
            }
            // POST api/bc/companies/{code}/deactivate or /activate
            if (request.Method == HttpMethod.Post && path.StartsWith("/" + CompanyRoutes.List + "/", StringComparison.Ordinal))
            {
                if (ActiveProblem is { } activeProblem)
                {
                    return new HttpResponseMessage(activeProblem.Status)
                    {
                        Content = new StringContent(activeProblem.Body, null, "application/problem+json"),
                    };
                }
                var parts = path.Split('/');
                var code = Uri.UnescapeDataString(parts[^2]);
                var active = parts[^1] == "activate";
                ActiveChanges.Add((code, active));
                var index = Companies.FindIndex(c => c.CompanyCode == code);
                Companies[index] = Companies[index] with { Active = active };
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            switch (path)
            {
                case "/" + CompanyRoutes.List when request.Method == HttpMethod.Post && CreateProblem is { } refused:
                    return new HttpResponseMessage(refused.Status) { Content = new StringContent(refused.Body, null, "application/problem+json") };
                case "/" + CompanyRoutes.List when request.Method == HttpMethod.Post:
                    var create = (await request.Content!.ReadFromJsonAsync<CreateCompanyRequest>(Web, cancellationToken))!;
                    CompanyCreates.Add(create);
                    Companies.Add(new(Companies.Count + 1, create.CompanyCode!.Trim().ToUpperInvariant(), create.Name!, create.CountryCode!));
                    return new HttpResponseMessage(HttpStatusCode.Created)
                    {
                        Content = JsonContent.Create(new CompanyCreatedDto(Companies.Count, "Temp-Pass-1234")),
                    };
                case "/" + CompanyRoutes.List:
                    return Json(Companies.OrderBy(c => c.CompanyCode, StringComparer.Ordinal).ToList());
                case "/" + LocalizationRoutes.Base:
                    return Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "DOCUMENT",
                        [new LanguageDto("ko", 1), new LanguageDto("en", 2)],
                        [new CurrencyDto("USD", "미국 달러", 2, "US"), new CurrencyDto("KRW", "원", 0, "KR")], [], []));
                case "/" + CompanyRoutes.Base when request.Method == HttpMethod.Put:
                    var update = (await request.Content!.ReadFromJsonAsync<UpdateCompanyRequest>(Web, cancellationToken))!;
                    CompanyUpdates.Add(update);
                    return Json(Company(update.Name!) with { DefaultBillingFlow = update.DefaultBillingFlow!, UpdatedAt = DateTimeOffset.UnixEpoch.AddDays(1) });
                case "/" + CompanyRoutes.Base:
                    return Json(Company("Quro"));
                case "/" + CompanyRoutes.Logo when request.Method == HttpMethod.Delete:
                    HasLogo = false;
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                case "/" + CompanyRoutes.Logo when HasLogo:
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(Png) { Headers = { ContentType = new("image/png") } },
                    };
                case "/" + CompanyRoutes.Logo:
                    return new HttpResponseMessage(HttpStatusCode.NotFound)
                    {
                        Content = new StringContent("""{"status":404,"code":"BC-E-007"}""", null, "application/problem+json"),
                    };
                case "/" + BusinessPlaceRoutes.Base:
                    return Json(new[] { Place });
                case "/" + BusinessPlaceRoutes.Base + "/1" when request.Method == HttpMethod.Put:
                    var place = (await request.Content!.ReadFromJsonAsync<UpdateBusinessPlaceRequest>(Web, cancellationToken))!;
                    PlaceUpdates.Add(place);
                    return Json(Place with { CeoName = place.CeoName, UpdatedAt = DateTimeOffset.UnixEpoch.AddDays(1) });
                case "/" + InventorySettingRoutes.Base when request.Method == HttpMethod.Put:
                    var setting = (await request.Content!.ReadFromJsonAsync<UpdateInventorySettingRequest>(Web, cancellationToken))!;
                    SettingUpdates.Add(setting);
                    return Json(new InventorySettingDto(
                        setting.NegativeStockMode, setting.OverReceiptMode, setting.AllowCostAdjustmentEdit, DateTimeOffset.UnixEpoch.AddDays(1), "kim"));
                case "/" + InventorySettingRoutes.Base:
                    return Json(new InventorySettingDto(NegativeStockModes.Deny, OverReceiptModes.Deny, false, DateTimeOffset.UnixEpoch, "system"));
                case "/" + AuthSettingRoutes.Base when request.Method == HttpMethod.Put:
                    var security = (await request.Content!.ReadFromJsonAsync<AuthSettingDto>(Web, cancellationToken))!;
                    SecurityUpdates.Add(security);
                    return Json(security with { UpdatedAt = DateTimeOffset.UnixEpoch.AddDays(1) });
                case "/" + AuthSettingRoutes.Base:
                    return Json(Security);
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private CompanyDto Company(string name) =>
            new(name, null, null, null, null, null, null, null, CountryCode, "USD", "en", "America/New_York", "SHIP_AND_BILL", HasLogo,
                AuditTimes.Created, "setup", AuditTimes.Updated, "kim");

        private static readonly BusinessPlaceDto Place = new(
            1, "MAIN", "Quro", true, "1234567890", null, null, null, null, null, null, null, null, null, null, true,
            DateTimeOffset.UnixEpoch, "system", DateTimeOffset.UnixEpoch, "system");

        private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body, options: Web) };
    }
}
