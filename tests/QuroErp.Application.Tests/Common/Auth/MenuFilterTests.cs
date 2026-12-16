using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Application.Tests.Common.Auth;

/// <summary>Menu filters on GET /api/auth/me (BC-BR-020, app-shell.md 5, login.md "상위 에디션 확장 지점", TASK-CORE-125).</summary>
public class MenuFilterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeUnitOfWorkFactory _unitOfWork = new();
    private readonly FakeAppUserRepository _users = new();
    private readonly FakeTimeProvider _clock = new(Now);

    // Module BC with a group BC1 (BC11, BC12) and a group BC2 (BC21), and a popup under BC11
    private static readonly AuthMenu[] Menus =
    [
        new("BC", "Basic", null, "BC", null, null, "M"),
        new("BC1", "Master", null, "BC", "BC", null, "M"),
        new("BC11", "Company", "/bc/company", "BC", "BC1", "Y", "P"),
        new("BC11U", "Company popup", "/bc/company-popup", "BC", "BC11", "Y", "U"),
        new("BC12", "Item", "/bc/item", "BC", "BC1", "N", "P"),
        new("BC2", "Settings", null, "BC", "BC", null, "M"),
        new("BC21", "Localization", "/bc/localization", "BC", "BC2", "Y", "P"),
    ];

    public MenuFilterTests()
    {
        _clock.SetLocalTimeZone(TimeZoneInfo.Utc);
        _users.Users.Add(new AppUser
        {
            CompanyId = 1,
            CompanyCode = "MAIN",
            CompanyName = "Quro Test Co.",
            Id = 7,
            UserId = "kim",
            PasswordHash = "hash:secret",
            RoleCode = "admin",
            ValidFlag = "Y",
        });
        _users.Menus.AddRange(Menus);
    }

    private LoginService Service(ILicenseStateProvider license, params IMenuFilter[] filters) =>
        new(_users, new FakeUserLoginLogRepository(), new FakeAuthSettingRepository(), new FakeAutoLoginTokenRepository(),
            new FakePasswordHistoryRepository(), new FakePasswordHashService(), new FakeAccessTokenIssuer(), _unitOfWork, _clock,
            new BusinessClock(_clock, () => "UTC"), new CommunityEditionInfo(), license, filters);

    private static string[] Codes(MeResponse me) => me.Menus.Select(m => m.MenuCode).ToArray();

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task MeAsync_NoFilters_ReturnsTheRoleAndCountryMenusAsBefore()
    {
        var me = await Service(new NoLicenseStateProvider()).MeAsync(7, 1, CancellationToken.None);

        me.Menus.Should().Equal(Menus);
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task MeAsync_Filter_RemovesItsMenusAndKeepsTheOrder()
    {
        var me = await Service(new NoLicenseStateProvider(), new RemoveFilter("BC12")).MeAsync(7, 1, CancellationToken.None);

        Codes(me).Should().Equal("BC", "BC1", "BC11", "BC11U", "BC2", "BC21");
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task MeAsync_FiltersRemoveEveryProgramOfAGroup_RemovesTheGroupToo()
    {
        // Two filters in order: each removes one program of BC1, leaving the group empty
        var me = await Service(new NoLicenseStateProvider(), new RemoveFilter("BC11"), new RemoveFilter("BC12"))
            .MeAsync(7, 1, CancellationToken.None);

        // The popup under the removed BC11 goes with it; the module keeps BC2
        Codes(me).Should().Equal("BC", "BC2", "BC21");
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task MeAsync_FiltersRemoveEveryProgram_RemovesTheModuleToo()
    {
        var me = await Service(new NoLicenseStateProvider(), new RemoveFilter("BC11", "BC12", "BC21"))
            .MeAsync(7, 1, CancellationToken.None);

        me.Menus.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task MeAsync_FilterReturnsAnUnknownMenu_IgnoresIt()
    {
        var me = await Service(new NoLicenseStateProvider(), new AddingFilter()).MeAsync(7, 1, CancellationToken.None);

        me.Menus.Should().Equal(Menus);
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task MeAsync_Filter_ReadsTheLicenseStateNowOnEveryCall()
    {
        var license = new ChangingLicense { LicenseState = LicenseStates.Valid };
        var filter = new ExpiredLicenseFilter(license);
        var service = Service(license, filter);

        Codes(await service.MeAsync(7, 1, CancellationToken.None)).Should().Contain("BC21");

        license.LicenseState = LicenseStates.Expired;
        var me = await service.MeAsync(7, 1, CancellationToken.None);

        Codes(me).Should().Equal("BC", "BC1", "BC11", "BC11U", "BC12");
        filter.Contexts.Select(c => c.LicenseState).Should().Equal(LicenseStates.Valid, LicenseStates.Expired);
        filter.Contexts[^1].Should().Be(new MenuFilterContext(7, 1, "admin", Editions.Community, LicenseStates.Expired));
    }

    private sealed class RemoveFilter(params string[] codes) : IMenuFilter
    {
        public ValueTask<IReadOnlyList<AuthMenu>> FilterAsync(
            IReadOnlyList<AuthMenu> menus, MenuFilterContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<AuthMenu>>(menus.Where(m => !codes.Contains(m.MenuCode)).ToList());
    }

    private sealed class AddingFilter : IMenuFilter
    {
        public ValueTask<IReadOnlyList<AuthMenu>> FilterAsync(
            IReadOnlyList<AuthMenu> menus, MenuFilterContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<AuthMenu>>([.. menus, new AuthMenu("XX1", "Extra", "/xx/extra", "XX", null, "Y", "P")]);
    }

    // Reads the provider itself; the context carries the same value
    private sealed class ExpiredLicenseFilter(ILicenseStateProvider license) : IMenuFilter
    {
        public List<MenuFilterContext> Contexts { get; } = [];

        public ValueTask<IReadOnlyList<AuthMenu>> FilterAsync(
            IReadOnlyList<AuthMenu> menus, MenuFilterContext context, CancellationToken cancellationToken)
        {
            Contexts.Add(context);
            return ValueTask.FromResult<IReadOnlyList<AuthMenu>>(license.LicenseState == LicenseStates.Expired
                ? menus.Where(m => m.MenuCode != "BC21").ToList()
                : menus);
        }
    }

    private sealed class ChangingLicense : ILicenseStateProvider
    {
        public string LicenseState { get; set; } = LicenseStates.None;
    }
}
