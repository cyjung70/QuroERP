using System.Data;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.Codes;
using QuroErp.Application.Bc.Menus;
using QuroErp.Application.Bc.Roles;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Bc.Menus;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.Roles;

/// <summary>
/// Two companies in one database: menus, roles, role menus and codes of one company never show in or change the other, and
/// both may use the same codes (TASK-CORE-093, BC-BR-201, BC-BR-214, codes.md, database.md "회사 키"). Every test rolls back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class MenuRoleCodeCompanyIsolationTests(AuthSchemaFixture db)
{
    private const string Path = "/iso/screen";
    private static readonly CancellationToken None = CancellationToken.None;

    [DatabaseFact, Trait("Id", "CORE-093-IT-01"), Trait("Rule", "BC-BR-201")]
    public async Task BothCompanies_UseTheSameMenuRoleAndMajorCodes_AndEachListShowsItsOwn()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (a, b) = await TwoCompaniesAsync(tx);

        var menusA = await db.Get<IMenuRepository>().SearchAsync("ISO", a.Company, tx, None);
        var menusB = await db.Get<IMenuRepository>().SearchAsync("ISO", b.Company, tx, None);
        var rolesB = await db.Get<IRoleRepository>().FindInUseAsync(b.Company, tx, None);
        var majorsB = await db.Get<ICodeMajorRepository>().FindAsync(null, false, b.Company, tx, None);

        menusA.Select(m => m.Id).Should().Equal(a.Menu);
        menusB.Select(m => m.Id).Should().Equal(b.Menu);
        menusB.Single().MenuCode.Should().Be(menusA.Single().MenuCode);
        rolesB.Select(r => (r.Id, r.RoleCode)).Should().Equal((b.Role, "admin"));
        majorsB.Select(m => (m.Id, m.MajorCode)).Should().Equal((b.Major, "VALID_FLAG"));
        (await db.Get<IRoleRepository>().FindIdByCodeAsync("admin", a.Company, tx, None)).Should().Be(a.Role);
        (await db.Get<ICodeMinorRepository>().FindMajorIdAsync("VALID_FLAG", false, b.Company, tx, None)).Should().Be(b.Major);
    }

    [DatabaseFact, Trait("Id", "CORE-093-IT-02"), Trait("Rule", "BC-BR-214")]
    public async Task ARoleMenuChangeInOneCompany_DoesNotChangeTheOthersPermissions()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (a, b) = await TwoCompaniesAsync(tx);
        var roles = db.Get<IRoleRepository>();
        var before = await roles.FindPermissionsAsync("admin", a.Company, tx, None);

        await roles.InsertMenuAsync(b.Role, b.Menu, true, "lee", b.Company, tx, None);

        (await roles.FindPermissionsAsync("admin", a.Company, tx, None)).Should().BeEquivalentTo(before);
        (await roles.FindPermissionsAsync("admin", b.Company, tx, None)).Should().Equal(new RoleMenuGrant(Path, true));
        (await roles.FindFullAccessRoleIdsAsync(b.Menu, a.Company, tx, None)).Should().BeEmpty();
        (await roles.FindMenusAsync(b.Role, b.Company, tx, None)).Select(m => m.MenuId).Should().Equal(b.Menu);
        (await roles.FindUnassignedMenusAsync(a.Role, "ISO", a.Company, tx, None)).Select(m => m.MenuId).Should().Equal(a.Menu);
    }

    [DatabaseFact, Trait("Id", "CORE-093-IT-03")]
    public async Task OneCompany_CannotReadChangeOrDeleteTheOthersRows()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (a, b) = await TwoCompaniesAsync(tx);
        var menus = db.Get<IMenuRepository>();
        var roles = db.Get<IRoleRepository>();
        var majors = db.Get<ICodeMajorRepository>();
        var minors = db.Get<ICodeMinorRepository>();
        var menu = (await menus.LockAllAsync(a.Company, tx, None)).Single(m => m.Id == a.Menu);
        var major = (await majors.FindAsync("VALID_FLAG", false, a.Company, tx, None)).Single();
        var minor = (await minors.FindByMajorAsync(major.Id, a.Company, tx, None))[0];

        (await menus.LockAllAsync(b.Company, tx, None)).Should().NotContain(m => m.Id == a.Menu);
        (await menus.UpdateAsync(a.Menu, new MenuFields("x", "P", Path, "bc", null, "Y"), null, menu.UpdatedAt, "lee", b.Company, tx, None))
            .Should().BeFalse();
        await menus.DeleteAsync([a.Menu], b.Company, tx, None);
        (await roles.FindInUseByIdAsync(a.Role, b.Company, tx, None)).Should().BeNull();
        (await roles.FindExistingMenuIdsAsync([a.Menu], b.Company, tx, None)).Should().BeEmpty();
        (await majors.UpdateAsync(major.Id, false, major.UpdatedAt, "lee", b.Company, tx, None)).Should().BeFalse();
        await majors.DeleteAsync([a.Major], b.Company, tx, None);
        (await minors.FindByMajorAsync(major.Id, b.Company, tx, None)).Should().BeEmpty();
        await minors.DeleteAsync([minor.Id], b.Company, tx, None);

        (await menus.SearchAsync("ISO", a.Company, tx, None)).Select(m => m.Name).Should().Equal("Isolation");
        (await majors.FindAsync("VALID_FLAG", false, a.Company, tx, None)).Single().UseYn.Should().BeTrue();
        (await minors.FindByMajorAsync(major.Id, a.Company, tx, None)).Should().Contain(m => m.Id == minor.Id);
    }

    [DatabaseFact, Trait("Id", "CORE-093-IT-04"), Trait("Rule", "BC-BR-201")]
    public async Task ACodeTwiceInOneCompany_IsStillRefused()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (_, b) = await TwoCompaniesAsync(tx);

        var act = () => tx.Connection!.ExecuteAsync(
            "INSERT INTO sys_role (company_id, role_code, created_by, updated_by) VALUES (@Company, 'admin', 't', 't')", new { b.Company }, tx);

        (await act.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("uq_sys_role_company_id_role_code");
    }

    /// <summary>
    /// Company A is the first company with the seed roles and codes; company B is new. Each gets a menu ISO1 on the same path, and
    /// B gets a role 'admin' and a Major VALID_FLAG of its own, the codes A has too.
    /// </summary>
    private async Task<(Side A, Side B)> TwoCompaniesAsync(IDbTransaction tx)
    {
        var connection = tx.Connection!;
        var a = db.Company.CompanyId;
        var b = await connection.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES ('ISO-B', 'Isolation B', 'US', 'USD', 'en', 'UTC', 't', 't') RETURNING id
            """, transaction: tx);
        var aRole = await connection.QuerySingleAsync<long>(
            "SELECT id FROM sys_role WHERE company_id = @a AND role_code = 'admin'", new { a }, tx);
        var bRole = await connection.QuerySingleAsync<long>(
            "INSERT INTO sys_role (company_id, role_code, created_by, updated_by) VALUES (@b, 'admin', 't', 't') RETURNING id", new { b }, tx);
        var aMajor = await connection.QuerySingleAsync<long>(
            "SELECT id FROM sys_code_major WHERE company_id = @a AND major_code = 'VALID_FLAG'", new { a }, tx);
        var bMajor = await connection.QuerySingleAsync<long>(
            "INSERT INTO sys_code_major (company_id, major_code, created_by, updated_by) VALUES (@b, 'VALID_FLAG', 't', 't') RETURNING id",
            new { b }, tx);
        return (
            new(a, await InsertMenuAsync(tx, a), aRole, aMajor),
            new(b, await InsertMenuAsync(tx, b), bRole, bMajor));
    }

    private static Task<long> InsertMenuAsync(IDbTransaction tx, long company) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sys_menu (company_id, menu_code, name, type, program_id, module, valid_flag, created_by, updated_by)
            VALUES (@company, 'ISO1', 'Isolation', 'P', @Path, 'bc', 'Y', 't', 't') RETURNING id
            """, new { company, Path }, tx);

    private sealed record Side(long Company, long Menu, long Role, long Major);
}
