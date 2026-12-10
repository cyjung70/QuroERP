using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroERP.Database;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.Companies;

/// <summary>
/// The system admin and companies in use (TASK-CORE-103, BC-BR-322, BC-BR-323): the install command marks only the first account,
/// a company made on the screen gets an admin who is not a system admin, and a deactivated company cannot be found at login, its
/// users' tokens no longer refresh, and it is found again once activated. The services commit, so this class has a schema of its own.
/// </summary>
public class CompanyActivationTests(AuthSchemaFixture db) : IClassFixture<AuthSchemaFixture>
{
    private const string Main = "MAIN";

    private static readonly CancellationToken None = CancellationToken.None;

    [DatabaseFact, Trait("Id", "CORE-103-IT-01"), Trait("Rule", "BC-BR-322")]
    public async Task InstallCommand_MarksOnlyTheFirstAccount_AndAScreenMadeCompanysAdminIsNotASystemAdmin()
    {
        var root = await RootAsync();
        await AdminAccount.CreateOrResetAsync(db.ConnectionString, "root2", "Init-Pass-1", Main, None);
        await AdminAccount.CreateOrResetAsync(db.ConnectionString, "root", "Init-Pass-2", Main, None);
        var created = await Service().CreateAsync(new NewCompany("ACT-K1", "Activation K1", "KR", null, "admin"), "root", None);

        (await ScalarAsync<bool>("SELECT is_system_admin FROM sys_app_user WHERE id = @Id", root)).Should().BeTrue("a reset keeps the flag");
        (await ScalarAsync<bool>("SELECT is_system_admin FROM sys_app_user WHERE userid = 'root2'", 0)).Should().BeFalse();
        (await ScalarAsync<bool>("SELECT is_system_admin FROM sys_app_user WHERE id = @Id", created.AdminId)).Should().BeFalse();
        (await ScalarAsync<long>("SELECT count(*) FROM sys_app_user WHERE is_system_admin", 0)).Should().Be(1);
    }

    [DatabaseFact, Trait("Id", "CORE-103-IT-02"), Trait("Rule", "BC-BR-323")]
    public async Task Deactivate_HidesTheCompanyAtLogin_AndEndsItsTokens_ActivateFindsItAgain()
    {
        var root = await RootAsync();
        var main = await ScalarAsync<long>("SELECT id FROM bc_company WHERE company_code = 'MAIN'", 0);
        var created = await Service().CreateAsync(new NewCompany("ACT-K2", "Activation K2", "KR", null, "admin"), "root", None);

        await Service().SetActiveAsync("act-k2", false, root, main, "root", None);

        (await FindCompanyAsync("ACT-K2")).Should().BeNull("login answers AUTH-002 as for an unknown company code");
        var user = (await FindUserAsync(created.AdminId, created.CompanyId))!;
        user.CompanyActive.Should().BeFalse("auto-login, refresh and /me refuse the user");
        user.TokenVersion.Should().Be(1);
        (await Service().ListAsync(None)).Single(c => c.CompanyCode == "ACT-K2").Active.Should().BeFalse();
        (await ScalarAsync<long>("SELECT count(*) FROM sys_app_user WHERE company_id = @Id", created.CompanyId)).Should().Be(1, "data stays");

        await Service().SetActiveAsync("ACT-K2", true, root, main, "root", None);

        (await FindCompanyAsync("ACT-K2"))!.Id.Should().Be(created.CompanyId);
        user = (await FindUserAsync(created.AdminId, created.CompanyId))!;
        user.CompanyActive.Should().BeTrue();
        user.TokenVersion.Should().Be(1, "activating does not end sessions");
    }

    [DatabaseFact, Trait("Id", "CORE-103-IT-03"), Trait("Rule", "BC-BR-322"), Trait("Rule", "BC-BR-323")]
    public async Task Deactivate_TheSignedInCompany_Or_ByAnAdminWhoIsNotASystemAdmin_IsRefused()
    {
        var root = await RootAsync();
        var main = await ScalarAsync<long>("SELECT id FROM bc_company WHERE company_code = 'MAIN'", 0);
        var created = await Service().CreateAsync(new NewCompany("ACT-K3", "Activation K3", "KR", null, "admin"), "root", None);

        var own = () => Service().SetActiveAsync(Main, false, root, main, "root", None);
        var notSystemAdmin = () => Service().SetActiveAsync(Main, false, created.AdminId, created.CompanyId, "admin", None);

        (await own.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("BC-E-323");
        (await notSystemAdmin.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("BC-E-322");
        (await FindCompanyAsync(Main)).Should().NotBeNull();
    }

    // The install command's account in the first company; the first one made in this schema is the system admin
    private async Task<long> RootAsync()
    {
        await AdminAccount.CreateOrResetAsync(db.ConnectionString, "root", "Init-Pass-1", Main, None);
        return await ScalarAsync<long>(
            "SELECT u.id FROM sys_app_user u JOIN bc_company c ON c.id = u.company_id AND c.company_code = 'MAIN' WHERE u.userid = 'root'", 0);
    }

    private CompanyBasicDataService Service() => new(
        db.Get<ICompanyBasicDataRepository>(), db.Get<ILocalizationRepository>(), db.Get<IAuthSettingRepository>(), db.Get<IPasswordHashService>(),
        new SystemAdminGuard(db.Get<IAppUserRepository>()), db.Get<IUnitOfWorkFactory>());

    private async Task<LoginCompany?> FindCompanyAsync(string code)
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        return await db.Get<IAppUserRepository>().FindCompanyByCodeAsync(code, uow.Transaction, None);
    }

    private async Task<Domain.Common.Auth.AppUser?> FindUserAsync(long id, long companyId)
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        return await db.Get<IAppUserRepository>().FindByIdAsync(id, companyId, uow.Transaction, None);
    }

    private async Task<T> ScalarAsync<T>(string sql, long id)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.QuerySingleAsync<T>(sql, new { Id = id });
    }
}
